using System.Diagnostics;
using System.IO;
using System.Drawing;
using LumaForge.Engine;
using LumaForge.Platform;
using LumaForge.Core;
using Forms=System.Windows.Forms;
namespace LumaForge.App;

internal static class RecordingTest
{
    // Present the synthetic chart atomically. A separate WM_ERASEBKGND clear
    // can otherwise be captured between source repaint and chart blit.
    sealed class ChartWindow(Bitmap chart):Forms.Form {
        protected override void OnPaintBackground(Forms.PaintEventArgs e)=>e.Graphics.DrawImageUnscaled(chart,0,0);
    }
    // No desktop capture, file recorder or changes to Windows HDR. Only our generated windows.
    public static void Run(string path,bool pq){
        var display=new MonitorManager().EnumerateMonitors().First(m=>m.IsHdrActive);
        long luid=((long)display.AdapterLuid.HighPart<<32)|display.AdapterLuid.LowPart;
        const int w=768,h=384;
        using var chart=new Bitmap(w,h);
        int[] steps=[0,4,10,16,32,64,128,180,210,235,245,255];
        for(int x=0;x<w;x++){
            int v=steps[x*12/w],g=x*255/(w-1);
            for(int y=0;y<h;y++)chart.SetPixel(x,y,y<h/3?Color.FromArgb(v,v,v):y<2*h/3?Color.FromArgb(g,g,g):
                x<w/3?Color.Red:x<2*w/3?Color.Lime:Color.Blue);
        }
        using var source=new ChartWindow(chart){FormBorderStyle=Forms.FormBorderStyle.None,Width=w,Height=h,
            StartPosition=Forms.FormStartPosition.Manual,Location=new(display.MonitorBounds.Left+60,display.MonitorBounds.Top+120)};
        using var output=new PresentationWindow{Width=w,Height=h};
        source.Show();output.ConfigureRecording(false);
        using var gpu=new GpuPipeline(output.Handle,w,h,luid,preferHdr10:pq);
        try{gpu.Capture(output.Handle);throw new InvalidDataException("Self capture accepted");}catch(InvalidOperationException){}
        gpu.Update(new(){PeakNits=800,PaperWhite=200,Expansion=.85},display.SdrWhiteLevel);
        gpu.CaptureFixture(source);
        using var process=Process.GetCurrentProcess();
        var log=new List<string>{gpu.Adapter+" · "+gpu.OutputDescription};
        void Phase(string label){
            var start=gpu.FrameCounts;
            var cpu=process.TotalProcessorTime;
            var time=Stopwatch.StartNew();
            var draws=new List<double>();
            while(time.ElapsedMilliseconds<1800){
                source.Refresh();output.Place(source.Handle,gpu.HasProcessedFrame);
                Forms.Application.DoEvents();Thread.Sleep(12);
                if(gpu.Error!=null)throw new IOException(gpu.Error);
                if(gpu.ShaderMilliseconds is {} ms)draws.Add(ms);
            }
            if(!gpu.HasFreshFrame||!output.Visible)throw new IOException("Producer stalled "+gpu.Metrics);
            draws.Sort();var end=gpu.FrameCounts;
            log.Add($"{label} · {(end.Presented-start.Presented)/time.Elapsed.TotalSeconds:F1} fps · {end.Dropped-start.Dropped} drops · sampled draw {draws.ElementAtOrDefault(draws.Count/2):F4} ms · CPU {(process.TotalProcessorTime-cpu).TotalMilliseconds:F0} ms");
        }
        Phase("off");
        if(output.CaptureAffinity!=17||output.ListedForCapture)throw new IOException("Exclusion missing");
        output.KeepGameVisible=true;
        var focus=PresentationWindow.GetForegroundWindow();
        Phase("partial coverage");
        if(output.Region==null||output.Region.IsVisible(w-2,h-2)||!output.Region.IsVisible(w-3,h-2)||
            focus!=PresentationWindow.GetForegroundWindow()||output.CaptureAffinity!=17)
            throw new IOException("Overlay compatibility geometry, focus or affinity mismatch");
        output.KeepGameVisible=false;
        output.Place(source.Handle,true);
        if(output.Region!=null)throw new IOException("Full coverage did not resume");
        output.ConfigureRecording(true);
        Phase("on");
        if(output.CaptureAffinity!=0||!output.ListedForCapture)throw new IOException("Window unavailable");
        using(var reader=new GpuPipeline(0,w,h,luid,offscreen:true)){
            reader.CaptureFixture(output);
            foreach(int peak in new[]{800,450}){
                if(peak==450)gpu.Update(new(){PeakNits=450,PaperWhite=140,Expansion=.55},display.SdrWhiteLevel);
                Phase("WGC reader "+peak);
                if(!reader.HasProcessedFrame)throw new IOException("No WGC frame "+reader.Metrics);
                var pair=gpu.Snapshot();var observed=reader.Snapshot();
                if(pair.Width!=w||pair.Height!=h||observed.Width!=w||observed.Height!=h)throw new IOException("Unexpected chart size");
                double max=0,difference=0;
                foreach(int y in new[]{64,192,320})
                for(int x=8;x<w-8;x++){
                    if(x%64<5||x%64>58)continue;
                    for(int c=0;c<3;c++){
                        int i=4*(y*w+x)+c;
                        double n=80*(double)observed.Source[i];
                        max=Math.Max(max,Math.Abs(n-80*(double)pair.Converted[i]));
                        difference=Math.Max(difference,Math.Abs(n-80*(double)pair.Source[i]));
                    }
                }
                var patches=Enumerable.Range(0,12).Select(k=>80*(double)observed.Source[4*(w*64+k*64+32)]).ToArray();
                log.Add($"Worst channel error {max:F3} nits · separation from SDR {difference:F2} nits · patches "+string.Join(", ",patches.Select(n=>n.ToString("F2"))));
                if(!double.IsFinite(max)||max>(pq?10:2)||difference<20||patches[0]>.05||patches[11]<=patches[10])
                    throw new InvalidDataException(string.Join("\n",log));
                if(peak==800){
                    using var file=new BinaryWriter(File.Create(path+".rgb48"));
                    for(int i=0;i<observed.Source.Length;i+=4){
                        var p=HdrColor.To2020(new((float)observed.Source[i],(float)observed.Source[i+1],(float)observed.Source[i+2]))*80;
                        file.Write((ushort)Math.Round(65535*HdrColor.Pq(p.X)));file.Write((ushort)Math.Round(65535*HdrColor.Pq(p.Y)));file.Write((ushort)Math.Round(65535*HdrColor.Pq(p.Z)));
                    }
                }
            }
        }
        output.ConfigureRecording(true,true);
        if(output.ListedForCapture||output.CaptureAffinity!=0)throw new IOException("Desktop preference failed");
        output.ConfigureRecording(false);
        if(output.CaptureAffinity!=17)throw new IOException("Exclusion failed");
        File.WriteAllLines(path,log.Append("PASS WGC output readback and exclusion transitions"));
    }
}
