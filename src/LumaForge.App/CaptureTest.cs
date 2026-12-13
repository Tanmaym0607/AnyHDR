using System.Diagnostics;
using System.IO;
using System.Drawing;
using LumaForge.Engine;
using LumaForge.Platform;
using LumaForge.Core;
using Forms=System.Windows.Forms;
namespace LumaForge.App;
internal static class CaptureTest
{
    // Explicitly generated source window, never the capture-excluded presentation HWND.
    public static string HdrSource(bool pq){
        var display=new MonitorManager().EnumerateMonitors().First(m=>m.IsHdrActive);
        long luid=((long)display.AdapterLuid.HighPart<<32)|display.AdapterLuid.LowPart;
        using var source=new Forms.Form{FormBorderStyle=Forms.FormBorderStyle.None,Width=480,Height=160,
            StartPosition=Forms.FormStartPosition.Manual,Location=new(display.MonitorBounds.Left+60,display.MonitorBounds.Top+120)};
        using var output=new PresentationWindow{Width=480,Height=160};
        source.Show();output.ExcludeCapture();
        using var producer=new GpuPipeline(source.Handle,480,160,luid);
        producer.DrawPattern(2);
        using var receiver=new GpuPipeline(output.Handle,480,160,luid,preferHdr10:pq);
        var tone=new ToneSettings{Correction=true,HdrReference=200,PaperWhite=200,PeakNits=800};
        receiver.Update(tone,display.SdrWhiteLevel,ProcessingPath.CorrectHdr,evidence:SourceStatus.ConfirmedNativeHdr);
        receiver.CaptureFixture(source);
        var clock=Stopwatch.StartNew();
        while(clock.ElapsedMilliseconds<3400){
            producer.DrawPattern(2);output.Place(source.Handle,receiver.HasProcessedFrame);
            Forms.Application.DoEvents();Thread.Sleep(20);
            if(receiver.Error!=null)throw new InvalidOperationException(receiver.Error);
        }
        if(!receiver.HasFreshFrame)throw new InvalidOperationException("No HDR presentation");
        if(!receiver.ExtendedRangeDetected)throw new InvalidDataException("Extended-range sample guard failed");
        var pair=receiver.Snapshot();
        var values=new List<string>();
        double[] patches=[0,1,10,80,100,200,400,600,800,1000,1400,2000];
        for(int k=0;k<patches.Length;k++){
            int i=4*(pair.Width*(pair.Height/2)+(2*k+1)*pair.Width/24);
            float raw=(float)pair.Source[i],processed=(float)pair.Converted[i];
            var expected=HdrColor.Native(new(raw),tone).X;
            values.Add($"{raw*80:0.##} → {processed*80:0.##}");
            if(!float.IsFinite(processed)||Math.Abs(raw*80-patches[k])>2||Math.Abs((processed-expected)*80)>2)
                throw new InvalidDataException("Unexpected captured or processed patch "+string.Join(", ",values));
        }
        return $"PASS synthetic WGC FP16 source → corrected linear master (nits) {string.Join(", ",values)}\n"+receiver.Metrics;
    }
    // A fast synthetic source tests starvation without altering the production timer.
    [System.Runtime.InteropServices.DllImport("winmm.dll")]static extern uint timeBeginPeriod(uint ms);
    [System.Runtime.InteropServices.DllImport("winmm.dll")]static extern uint timeEndPeriod(uint ms);
    public static string FastSource(bool single){
        if(timeBeginPeriod(1)!=0)throw new IOException("Cannot request a fast source timer");
        try{return Run(true,false,single,true);}finally{timeEndPeriod(1);}
    }
    // Synthetic window capture smoke check; does not alter Windows HDR or run a game.
    public static string Run(bool native=false,bool waitable=false,bool single=false,bool gpuSource=false){
        var display=new MonitorManager().EnumerateMonitors().FirstOrDefault(m=>m.IsHdrActive)??throw new InvalidOperationException("Enable HDR manually before the capture/presentation check");
        using var source=new Forms.Form{Text="LumaForge synthetic SDR capture test",Width=480,Height=320,StartPosition=Forms.FormStartPosition.Manual,Location=new(display.MonitorBounds.Left+80,display.MonitorBounds.Top+80),BackColor=Color.FromArgb(128,128,128)};
        using var output=new PresentationWindow{Width=480,Height=320,Location=new(display.MonitorBounds.Left+600,display.MonitorBounds.Top+80)};
        if(native){source.FormBorderStyle=Forms.FormBorderStyle.None;source.Bounds=new(display.MonitorBounds.Left,display.MonitorBounds.Top,2560,1600);}
        using var process=Process.GetCurrentProcess();var cpu=process.TotalProcessorTime;
        source.Show();output.ExcludeCapture();
        long luid=((long)display.AdapterLuid.HighPart<<32)|display.AdapterLuid.LowPart;
        using var engine=new GpuPipeline(output.Handle,480,320,luid,probeWaitable:waitable);engine.Update(new(),DisplayConfig.TryGetSdrWhiteLevelNits(display.DeviceName)??display.SdrWhiteLevel);engine.CaptureFixture(source,single);
        using var producer=gpuSource?new GpuPipeline(source.Handle,2560,1600,luid):null;
        var watch=Stopwatch.StartNew();int frames=0;bool sawFrames=false,resized=false,resumed=false,suspended=false;
        while(watch.Elapsed.TotalSeconds<4){
            double elapsed=watch.Elapsed.TotalSeconds;
            if(!native&&elapsed>1&&!resized){source.Width=620;source.Height=380;resized=true;}
            bool paused=!native&&elapsed>2&&elapsed<2.5;engine.SetEnabled(!paused);
            if(paused&&!suspended){engine.SuspendCapture();suspended=true;}
            output.Place(source.Handle,!paused&&engine.HasProcessedFrame);
            if(producer!=null)producer.DrawPattern(3);
            else{source.BackColor=Color.FromArgb(100+(int)(18*Math.Sin(elapsed*3)),90+frames%2,120);source.Refresh();}
            Forms.Application.DoEvents();Thread.Sleep(native?1:20);frames++;
            if(engine.Error!=null)throw new InvalidOperationException(engine.Error);sawFrames|=engine.HasFreshFrame;if(elapsed>3&&engine.HasFreshFrame)resumed=true;
        }
        if(!sawFrames)throw new InvalidOperationException("No successful captured HDR presentations within 4 seconds");
        if(!resumed)throw new InvalidOperationException("Capture did not resume after pause/resize");
        engine.SetEnabled(false);output.Hide();Forms.Application.DoEvents();Thread.Sleep(50);
        var activeMemory=engine.LocalMemoryMiB();
        engine.SuspendCapture();Thread.Sleep(180);
        string result=native?$"Synthetic 2560×1600 · waitable probe {waitable} · local memory {activeMemory:F1} → suspended {engine.LocalMemoryMiB():F1} MiB · CPU time incl. synthetic producer {(process.TotalProcessorTime-cpu).TotalMilliseconds:F0} ms over {watch.Elapsed.TotalSeconds:F2} seconds\n"+engine.Metrics:"PASS: synthetic SDR capture and scRGB Present; initially hidden surface appeared after processing; resize and pool release/resume passed. Windows HDR was already active. No game compatibility or physical brightness verified.\n"+engine.Metrics;
        engine.Dispose();source.Close();output.Hide();return result;
    }
}
