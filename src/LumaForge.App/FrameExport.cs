using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LumaForge.Core;
using LumaForge.Engine;
namespace LumaForge.App;
public partial class MainWindow {
    bool exporting;
    async void ExportFrame(object sender,RoutedEventArgs e){
        if(engine==null||patternMode||exporting){Status.Text="Start a game conversion session to export its latest source frame.";return;}
        var dialog=new Microsoft.Win32.OpenFolderDialog{Title="Choose a folder for the HDR comparison"};
        if(dialog.ShowDialog()!=true)return;
        var session=engine;
        if(session==null)return;
        exporting=true;
        try{
            string folder=Path.Combine(dialog.FolderName,"LumaForge-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6]);
            await Task.Run(()=>FrameExport.Write(folder,session.Snapshot()));
            Status.Text="Saved HDR frames and SDR comparison to "+folder;
        }catch(Exception ex){Report(ex);}finally{exporting=false;}
    }
}
internal static class FrameExport {
    // OpenEXR v2, uncompressed scanlines, HALF channels in alphabetical order.
    static void Exr(string file,int width,int height,Half[] rgba){
        using var stream=File.Create(file);using var w=new BinaryWriter(stream);
        void Z(BinaryWriter writer,string v){writer.Write(Encoding.ASCII.GetBytes(v));writer.Write((byte)0);}
        void Attr(string name,string type,Action<BinaryWriter> write){
            using var buf=new MemoryStream();using var b=new BinaryWriter(buf);write(b);
            Z(w,name);Z(w,type);w.Write((int)buf.Length);w.Write(buf.ToArray());
        }
        w.Write(20000630);w.Write(2);
        Attr("channels","chlist",b=>{foreach(var c in new[]{"B","G","R"}){Z(b,c);b.Write(1);b.Write(0);b.Write(1);b.Write(1);}b.Write((byte)0);});
        Attr("compression","compression",b=>b.Write((byte)0));
        foreach(var n in new[]{"dataWindow","displayWindow"})Attr(n,"box2i",b=>{b.Write(0);b.Write(0);b.Write(width-1);b.Write(height-1);});
        Attr("lineOrder","lineOrder",b=>b.Write((byte)0));Attr("pixelAspectRatio","float",b=>b.Write(1f));
        Attr("screenWindowCenter","v2f",b=>{b.Write(0f);b.Write(0f);});Attr("screenWindowWidth","float",b=>b.Write(1f));
        Attr("chromaticities","chromaticities",b=>{foreach(float x in new[]{.64f,.33f,.30f,.60f,.15f,.06f,.3127f,.3290f})b.Write(x);});
        Attr("whiteLuminance","float",b=>b.Write(80f));
        w.Write((byte)0);long first=stream.Position+8L*height;int rowBytes=checked(width*6);
        for(int y=0;y<height;y++)w.Write(first+(rowBytes+8L)*y);
        var row=new ushort[rowBytes/2];
        for(int y=0;y<height;y++){
            for(int channel=0;channel<3;channel++)for(int x=0;x<width;x++)
                row[channel*width+x]=BitConverter.HalfToUInt16Bits(rgba[(y*width+x)*4+2-channel]);
            w.Write(y);w.Write(rowBytes);w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(row.AsSpan()));
        }
    }
    public static void Write(string folder,CapturedPair frame){
        Directory.CreateDirectory(folder);
        int w=frame.Width,h=frame.Height;Exr(Path.Combine(folder,"source.exr"),w,h,frame.Source);Exr(Path.Combine(folder,"processed.exr"),w,h,frame.Converted);
        Exr(Path.Combine(folder,"display.exr"),w,h,frame.Display);
        var bytes=new byte[checked(w*h*6)];long[] histogram=new long[9];double[] edges=[1,10,80,160,250,400,600,1000];double max=0,sum=0;long hits=0,invalid=0,negative=0;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int i=(y*w+x)*4;
            for(int side=0;side<2;side++){
                var p=side==0?frame.Source:frame.Converted;
                double r=(double)p[i],g=(double)p[i+1],b=(double)p[i+2];
                if(!double.IsFinite(r+g+b)){if(side==1)invalid++;r=g=b=0;}
                double l=Math.Max(0,.2126*r+.7152*g+.0722*b)*80;
                if(side==1){
                    int bin=0;while(bin<edges.Length&&l>=edges[bin])bin++;histogram[bin]++;sum+=l;max=Math.Max(max,l);
                    if(Math.Max(r,Math.Max(g,b))*80>=frame.Tone.PeakNits-.5)hits++;
                    if(Math.Min(r,Math.Min(g,b))<0)negative++;
                }
                // Shared luminance shoulder, identity to 75% of source SDR white, smooth approach to SDR white.
                double relative=l/frame.SourceWhite;
                double mapped=relative<=.75?relative:1-.25*Math.Exp(-4*(relative-.75));
                double scale=l>0?80*mapped/l:0;
                double R=r*scale,G=g*scale,B=b*scale;
                double hi=Math.Max(R,Math.Max(G,B)),lo=Math.Min(R,Math.Min(G,B)),chroma=1;
                if(hi>1)chroma=Math.Min(chroma,(1-mapped)/(hi-mapped));
                if(lo<0)chroma=Math.Min(chroma,mapped/(mapped-lo));
                byte Code(double v)=>(byte)Math.Round(255*ToneMapping.Encode(Math.Clamp(mapped+(v-mapped)*chroma,0,1)));
                int o=(y*w*2+side*w+x)*3;bytes[o]=Code(R);bytes[o+1]=Code(G);bytes[o+2]=Code(B);
            }
        }
        var bitmap=BitmapSource.Create(w*2,h,96,96,PixelFormats.Rgb24,null,bytes,w*6);bitmap.Freeze();
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var f=File.Create(Path.Combine(folder,"comparison-sdr.png")))png.Save(f);
        File.WriteAllText(Path.Combine(folder,"metadata.json"),JsonSerializer.Serialize(new{frame.Width,frame.Height,frame.SourceWhite,frame.Tone,frame.Adapter,frame.AgeMs,frame.DisplayLimit,DisplayStage="Linear after display trim and before PQ encoding or OS composition",Path=frame.Route.ToString(),Evidence=frame.Evidence.ToString(),ColorSpace="Linear scRGB, Rec.709/D65, 1.0 = 80 nits",Preview="Source left, processed right; same SDR luminance shoulder and sRGB transfer",HistogramEdgesNits=edges,HistogramCounts=histogram,MaximumLuminanceNits=max,MeanLuminanceNits=sum/(w*h),AtConfiguredChannelCeiling=hits,NegativePixels=negative,InvalidPixels=invalid},SettingsStore.Json));
    }
}
