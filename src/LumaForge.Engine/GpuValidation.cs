using System.Diagnostics;
using System.Numerics;
using LumaForge.Core;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace LumaForge.Engine;

public sealed partial class GpuPipeline
{
    sealed class Probe:ILinearFrameSink {
        public int Frames;
        public bool Fail;
        public void Submit(in LinearFrame frame){
            if(frame.Texture.Description.Format!=Format.R16G16B16A16_Float||frame.Width==0||frame.AdapterLuid==0)
                throw new InvalidDataException("Invalid master frame");
            if(Fail)throw new IOException("Simulated sink failure");
            Frames++;
        }
    }

    public static string ValidateHdr(){
        using var g=new GpuPipeline(0,64,1,offscreen:true);
        var ramp=Enumerable.Range(0,257).Select(i=>new Vector3(i/256f)).Concat([
            new(-.25f,1.5f,.125f),new(2,1,.5f),new(.1f,.6f,2.4f),new(2.5f),new(12.5f),new(125),
            new(0,.00001f,0),new(.5f,.25f,.125f),new(6,0,2),new(1,1.5f,0),new(.56f,.32f,.2f)]).ToArray();
        int count=0;double worst=0;
        void Require(bool ok,string name){if(!ok)throw new InvalidDataException(name);}
        // The 32x32 analysis grid samples the same row 32 times on a 1D fixture.
        var avg=Enumerable.Range(0,32).Average(x=>{
            var c=ramp[(x*2+1)*ramp.Length/64];
            return Math.Clamp(Vector3.Dot(new((float)(Half)c.X,(float)(Half)c.Y,(float)(Half)c.Z),HdrColor.Y)/2.5,0,1);
        });
        double u=Math.Clamp((avg-.15)/.6,0,1);
        double rampGain=1-.65*u*u*(3-2*u);
        foreach(var route in new[]{ProcessingPath.ReconstructSdr,ProcessingPath.CorrectHdr}){
            foreach(var preset in TonePresets.Choices.Values)
            foreach(var tone in new[]{preset,preset with{Correction=true,Strength=.6,FloorNits=.18,GamutExpansion=.4,Intensity=.65},
                preset with{Correction=true,HighlightDesaturation=.5,HdrReference=160,Contrast=1.2,Shadow=.7}}){
                var output=g.TestPixels(ramp,tone,true,route);
                for(int i=0;i<ramp.Length;i++){
                    var c=ramp[i];var q=new Vector3((float)(Half)c.X,(float)(Half)c.Y,(float)(Half)c.Z);
                    var expected=ToneMapping.Map(q,tone,true,200,route==ProcessingPath.CorrectHdr,rampGain);
                    var delta=Vector3.Abs(expected-output[i])*80;
                    double d=Math.Max(delta.X,Math.Max(delta.Y,delta.Z));
                    Require(double.IsFinite(d)&&d<=Math.Max(2,expected.Length()*.08),$"{route} pixel {i}: {output[i]} expected {expected}");
                    if(route==ProcessingPath.CorrectHdr&&!tone.Correction)Require(output[i]==q,"HDR bypass failed");
                    worst=Math.Max(worst,d);count++;
                }
            }
        }
        var shadows=Enumerable.Range(0,257).Select(i=>new Vector3(i/512f)).ToArray();
        var neutral=new ToneSettings{Comparison=Comparison.GammaOnly};
        var match=new ColorRequest(ColorMethod.Match);
        var before=g.TestPixels(shadows,neutral,true);
        g.Update(neutral,200,evidence:SourceStatus.ConfirmedSdr,color:match);
        var corrected=g.ReadTestPixels();
        Require(corrected[0]==Vector3.Zero&&corrected[3].X>0&&corrected[3].X<before[3].X,"Match shadows");
        for(int i=1;i<shadows.Length;i++){
            Require(corrected[i].X>corrected[i-1].X,"Match reversal");
            Require(Math.Abs(corrected[i].X-match.Map(before[i].X/2.5)*2.5)<.0005,"Match GPU disagreement");
        }
        foreach(var evidence in Enum.GetValues<SourceStatus>().Where(s=>s!=SourceStatus.ConfirmedSdr)){
            g.Update(neutral,200,evidence:evidence,color:match);
            Require(g.Correction==default&&g.ReadTestPixels().SequenceEqual(before),"Unsafe shadow correction");
        }
        string colorTests=g.ValidateColor();
        g.ValidateReference();
        var adaptive=new ToneSettings{Adaptive=true};
        var bright=Enumerable.Repeat(new Vector3(2.5f),256).ToArray();
        var result=g.TestPixels(bright,adaptive,true);
        Require(Math.Abs(result[0].X*80-233.5)<.5,"Bright field adaptive reduction");
        var dark=bright.Select((v,i)=>i==0?v:Vector3.Zero).ToArray();
        var cut=g.TestPixels(dark,adaptive,true);
        Require(Math.Abs(cut[0].X*80-370)<.5&&cut[^1]==Vector3.Zero,"Dark field isolated highlight");
        var mixed=bright.Select((v,i)=>i<105?v:Vector3.Zero).ToArray();
        var eased=g.TestPixels(mixed,adaptive,true);
        Require(eased[0].X<=cut[0].X&&eased[0].X*80>320,"Gradual scene change was not damped");
        g.Update(adaptive with{Expansion=.5},200);
        Require(g.ReadTestPixels()[0].X>cut[0].X,"Adaptive redraw");
        var probe=new Probe();
        g.SetSink(probe);
        var trimmed=g.TestPixels(bright,new(),true,limit:250);
        Require(probe.Frames==1&&trimmed[0].X*80<250,"Display trim or frame callback");
        var snapshot=g.Snapshot();
        Require(snapshot.Converted[0]==(Half)(370f/80)&&snapshot.Display[0]==(Half)trimmed[0].X,"Display trim and master export disagree");
        g.Update(new(),200,limit:250,gamut:new DisplayGamut(Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ),fullFrame:150);
        Require(g.ReadTestPixels()[0].X<trimmed[0].X,"Full-frame limit not applied");
        g.hdr10=true;g.parametersDirty=true;
        var pq=g.TestPixels([new(1.25f),new(12.5f),new(125)],new(),true,ProcessingPath.CorrectHdr);
        Require(Math.Abs(pq[0].X-HdrColor.Pq(100))<.001&&Math.Abs(pq[1].X-HdrColor.Pq(1000))<.001&&pq[2].X==1,"PQ signal mismatch");
        Require(probe.Frames==2,"Sink resize failed");
        probe.Fail=true;
        g.TestPixels(ramp,new(),true);
        Require(g.SinkError=="Simulated sink failure"&&g.sink==null,"Sink failure not isolated");
        return $"PASS {count} HDR pixel checks, largest absolute difference {worst:F4} nits. Adaptive fields, sink resize and failure isolation, PQ math, display trim and linear export passed. "+colorTests;
    }

    void ValidateReference(){
        const int size=64;
        Resize(size,size);
        var data=new Half[size*size*4];
        void Pixel(int x,int y,float l){
            int i=(y*size+x)*4;
            data[i]=data[i+1]=data[i+2]=(Half)(l*2.5f);data[i+3]=(Half)1;
        }
        for(int y=0;y<size;y++)for(int x=0;x<20;x++)Pixel(x,y,1);
        Pixel(32,32,1);
        Pixel(48,32,1);Pixel(50,32,1);
        for(int y=0;y<17;y++)Pixel(60,y,(float)ToneMapping.Decode(y/255d));
        hasSource=false;Update(TonePresets.Reference with{Adaptive=false},200);
        context.UpdateSubresource(data,copy!,0,size*8);
        hasSource=cachedLinear=true;Draw(0,true);
        var chart=ReadTestPixels();
        void Assert(int x,int y,double expected){
            if(Math.Abs(chart[y*size+x].X*80-expected)>.3)throw new InvalidDataException($"Reference HDR at {x},{y}");
        }
        Assert(0,0,160);Assert(19,25,160);Assert(20,25,0);Assert(32,32,450);
        Assert(48,32,160+290*ToneMapping.HighlightWeight(1,1,0));
        for(int y=1;y<=16;y++)if(chart[y*size+60].X<=chart[(y-1)*size+60].X)
            throw new InvalidDataException("Reference HDR crushed a near-black step");
        Update(TonePresets.Reference with{Adaptive=false,SpatialHighlights=false},200);
        if(ReadTestPixels()[0].X*80<449)throw new InvalidDataException("Spatial toggle did not redraw");
    }
    string ValidateColor(){
        static void Check(bool ok,string name){if(!ok)throw new InvalidDataException(name);}
        var neutral=new ToneSettings{Comparison=Comparison.GammaOnly};
        ColorRequest adaptive=new(ColorMethod.Adaptive);
        const int size=32;
        Resize(size,size);
        var data=new Half[size*size*4];
        void Fixture(Func<int,float> sample){
            hasSource=false;
            for(int i=0;i<size*size;i++){
                data[4*i]=data[4*i+1]=data[4*i+2]=(Half)(2.5f*sample(i));data[4*i+3]=(Half)1;
            }
            context.UpdateSubresource(data,copy!,0,size*8);
            Update(neutral,200,evidence:SourceStatus.ConfirmedSdr,color:adaptive);
            hasSource=cachedLinear=true;Draw(0,true);
            ResetRange();
            CheckRange(true);
            // Force GPU completion only inside this diagnostic.
            context.Flush();var wait=Stopwatch.StartNew();
            while(probePending&&wait.ElapsedMilliseconds<3000){CheckRange();if(probePending)Thread.Sleep(1);}
            Check(!probePending,"Shadow summary readback timeout");
        }
        foreach(float field in new[]{0f,.005f,.075f,.9f}){
            Fixture(_=>field);Check(Shadows.Confidence==0,"Uniform field");
        }
        Fixture(i=>.004f+.025f*i/1024);Check(Shadows.Confidence==0,"Fog gradient");
        float Raised(int i)=>i<192?.0052f:i<448?.007f+.031f*(i-192)/256:.35f;
        Fixture(i=>i==1023?1.4f:Raised(i));Check(Shadows.Confidence==0,"Mixed highlights");
        Fixture(Raised);
        var sample=Shadows;
        Check(sample.Confidence>.9&&sample.Floor is >.0048 and <.0058&&sample.Weight==0,"Elevated plateau");
        var chart=Enumerable.Range(0,513).Select(i=>new Vector3(i/512f*2.5f)).Concat([
            new(.008f,.012f,.017f),new(.25f,0,0),new(2.5f,0,0),new(0,2.5f,0),new(0,0,2.5f),
            new(3.5f),new(-.001f,.01f,.01f)]).ToArray();
        var basis=TestPixels(chart,neutral,true);
        double max=0;
        foreach(var request in new[]{new ColorRequest(ColorMethod.Match),adaptive,adaptive with{Strength=100},adaptive with{Strength=0}}){
            Update(neutral,200,evidence:SourceStatus.ConfirmedSdr,color:request);
            if(Tracking){
                for(int i=0;i<25;i++)tracker.Observe(sample.Floor,sample.Confidence,.2,.25);
                parametersDirty=true;Draw(0,true,true);
            }
            var actual=ReadTestPixels();
            for(int i=0;i<actual.Length;i++){
                var v=basis[i];double y=Vector3.Dot(v,new(.2126f,.7152f,.0722f))/2.5;
                var expected=y==0||v.X<0?v:v*(float)(request.Map(y,Shadows)/y);
                var diff=Vector3.Abs(expected-actual[i])*80;
                max=Math.Max(max,Math.Max(diff.X,Math.Max(diff.Y,diff.Z)));
                if(i>0&&i<=512)Check(actual[i].X>actual[i-1].X,"Gray reversal");
                if(y>=.25||i==0||request.Strength==0)Check(actual[i]==basis[i],"Identity failed");
            }
            if(request.Strength>0)Check(actual[2].X>0&&actual[2].X<basis[2].X,"No shadow effect");
            Check(Snapshot().Converted[8]==(Half)basis[2].X,"Master contamination");
        }
        Resize(32,32);
        Array.Clear(data);
        void Point(int x,int y,float r,float g,float b){
            int p=(32*y+x)*4;data[p]=(Half)r;data[p+1]=(Half)g;data[p+2]=(Half)b;data[p+3]=(Half)1;
        }
        for(int y=0;y<10;y++)for(int x=0;x<32;x++)Point(x,y,2.5f,2.5f,2.5f);
        Point(16,16,2.5f,2.5f,2.5f);Point(22,22,1,0,0);
        context.UpdateSubresource(data,copy!,0,32*8);hasSource=cachedLinear=true;
        Update(neutral,200,evidence:SourceStatus.ConfirmedSdr,color:adaptive with{Colors=SdrGamut.P3,BrightLimit=300});
        var p3=ReadTestPixels();
        Check(p3[16*32+16].X==3.75f&&p3[32*5+5].X==2.5f&&p3[31*32+1]==Vector3.Zero,$"Isolated highlight {p3[16*32+16]}, diffuse white {p3[32*5+5]} and black {p3[31*32+1]}");
        double expectedRed=1.22494*adaptive.Map(.2126/2.5,Shadows)/(.2126/2.5);
        Check(Math.Abs(p3[22*32+22].X-expectedRed)<.002&&p3[22*32+22].Y<0,"P3 to scRGB");
        var partial=adaptive with{Colors=SdrGamut.P3,BrightLimit=300,Strength=15};
        Update(neutral,200,evidence:SourceStatus.ConfirmedSdr,color:partial);
        var middle=ReadTestPixels();
        double partialRed=1.11247*partial.Map(.2126/2.5,Shadows)/(.2126/2.5);
        Check(Math.Abs(middle[22*32+22].X-partialRed)<.002&&middle[16*32+16].X==3.125f,"Partial P3 and highlight strength");
        Update(neutral,200,evidence:SourceStatus.ConfirmedSdr,color:adaptive with{Colors=SdrGamut.P3,BrightLimit=300,Strength=0});
        var bypass=ReadTestPixels();
        Check(bypass[16*32+16].X==2.5f&&bypass[22*32+22]==Vector3.UnitX,"P3 0% bypass");
        Check(max<.1,"Color shader mismatch "+max);
        return $"Color: {chart.Length*4} comparisons, max error {max:F5} nits. 32x32 elevated fixture floor {sample.Floor:P3}, confidence {sample.Confidence:P0}. Uniform, fog and mixed rejected.";
    }

    // Diagnostic only. GPU timestamps bracket batches of identical offscreen workload.
    public static string Benchmark(string? baselineFile){
        bool colorBench=baselineFile==null;
        using var g=new GpuPipeline(0,64,64,offscreen:true);
        var context=g.context;
        using var baseline=baselineFile==null?null:g.device.CreatePixelShader(Compiler.Compile(File.ReadAllText(baselineFile),"PS","Baseline.hlsl","ps_5_0").Span);
        using var sampler=g.device.CreateSamplerState(SamplerDescription.LinearClamp);
        using var duration=g.device.CreateQuery(new QueryDescription(QueryType.TimestampDisjoint));
        using var first=g.device.CreateQuery(new QueryDescription(QueryType.Timestamp));
        using var last=g.device.CreateQuery(new QueryDescription(QueryType.Timestamp));
        var current=g.naturalPs;
        var lines=new List<string>{g.Adapter+" | offscreen GPU ms per frame, median of 5 batches × 16 draws | "+(colorBench?"SDR neutral, Match Windows SDR, Adaptive steady, Adaptive + forced probe every draw":"baseline, Natural, adaptive + correction, native correction, Reference HDR")};
        T Wait<T>(ID3D11Query query) where T:unmanaged{
            var timer=Stopwatch.StartNew();
            while(timer.ElapsedMilliseconds<5000){
                if(context.GetData(query,AsyncGetDataFlags.DoNotFlush,out T data))return data;
                Thread.Sleep(1);
            }
            throw new TimeoutException("GPU timestamps unavailable");
        }
        foreach(var (w,h) in new[]{(1920,1080),(2560,1440),(2560,1600),(3840,2160)}){
            if(colorBench&&h!=1600)continue;
            g.Resize((uint)w,(uint)h);
            var data=new Half[w*h*4];
            for(int i=0;i<w*h;i++){
                data[4*i]=(Half)(2.5f*(i%w)/w);data[4*i+1]=(Half)(2.5f*(i/w)/h);
                data[4*i+2]=(Half)(2.5f*(i%127)/127);data[4*i+3]=(Half)1;
            }
            context.UpdateSubresource(data,g.copy!,0,(uint)(w*8));
            int modes=colorBench?4:5;
            var samples=Enumerable.Range(0,modes).Select(_=>new List<double>()).ToArray();
            for(int run=-1;run<5;run++)for(int j=0;j<modes;j++){
                int mode=(j+run+1)%modes;
                try{
                    if(colorBench){
                        g.Update(new(){Comparison=Comparison.GammaOnly},200,evidence:SourceStatus.ConfirmedSdr,
                            color:mode switch{0=>default,1=>new(ColorMethod.Match),_=>new(ColorMethod.Adaptive,Colors:SdrGamut.P3,BrightLimit:450)});
                        for(int i=0;i<30;i++)g.tracker.Observe(.005,.9,.2,.25);
                        g.parametersDirty=true;
                    }else{
                        g.naturalPs=mode==0?baseline!:current;
                        context.PSSetSampler(0,mode==0?sampler:null!);
                        g.Update(mode==4?TonePresets.Reference:new(){Adaptive=mode==2,Correction=mode>=2},200,mode==3?ProcessingPath.CorrectHdr:ProcessingPath.ReconstructSdr);
                    }
                    g.Draw(0,true);
                    void Dispatch(){
                        g.probePending=false; // Diagnostic GPU-only cost. No synchronous reads.
                        g.CheckRange(true);
                    }
                    if(colorBench&&mode==3)Dispatch();
                    context.Begin(duration);context.End(first);
                    for(int i=0;i<16;i++){if(colorBench&&mode==3)Dispatch();g.Draw(0,true);}
                    context.End(last);context.End(duration);context.Flush();
                    var interval=Wait<QueryDataTimestampDisjoint>(duration);
                    if(run>=0&&!interval.Disjoint&&interval.Frequency!=0)
                        samples[mode].Add((Wait<ulong>(last)-Wait<ulong>(first))*1000.0/interval.Frequency/16);
                }finally{g.naturalPs=current;}
            }
            lines.Add($"{w}x{h}  "+string.Join("  ",samples.Select(s=>s.Count==5?s.Order().ElementAt(2).ToString("F4"):"disjoint")));
        }
        return string.Join(Environment.NewLine,lines);
    }
}
