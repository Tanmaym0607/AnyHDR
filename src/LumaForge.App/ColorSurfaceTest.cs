using System.IO;
using LumaForge.Core;
using LumaForge.Engine;
using LumaForge.Platform;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
namespace LumaForge.App;

public partial class MainWindow {
    // Opt-in live test. Uses a synthetic SDR window and isolated preferences on an already-HDR display.
    internal async Task<string> CheckColorSurface(){
        if(!smokeMode||CrashRecovery.Pending)throw new IOException("Resolve display ownership first.");
        display=new MonitorManager().EnumerateMonitors().Single(m=>m.IsHdrActive);
        if(!NativeGammaRamp.TryRead(display.DeviceName,out var r,out var g,out var b))throw new IOException("Baseline unavailable");
        gammaHdrState=true;lastHdrObserved=true;
        void Require(bool ok,string what){if(!ok)throw new IOException(what+" · "+DesktopState.Text+" · "+Status.Text);}
        void Baseline()=>Require(!desktop.OwnsRestoration&&NativeGammaRamp.TryRead(display.DeviceName,out var rr,out var gg,out var bb)
            &&rr.SequenceEqual(r)&&gg.SequenceEqual(g)&&bb.SequenceEqual(b),"Original ramp mismatch");
        var log=new List<string>();
        using var source=new Forms.Form{FormBorderStyle=Forms.FormBorderStyle.None,ClientSize=new(640,480),StartPosition=Forms.FormStartPosition.Manual,
            Location=new(display.MonitorBounds.Left+90,display.MonitorBounds.Top+90),Text="AnyHDR controlled SDR test"};
        int frame=0;
        source.Paint+=(_,e)=>{
            for(int i=0;i<32;i++){
                int code=i<6?16:i<15?20+(i-6)*4:160;
                using var brush=new Drawing.SolidBrush(Drawing.Color.FromArgb(code,code,code));
                e.Graphics.FillRectangle(brush,0,i*15,640,15);
            }
            e.Graphics.FillRectangle(Drawing.Brushes.White,(frame++%50)*10,450,10,10);
        };
        try{
            foreach(double value in new double[]{-1,0,2,2.2,2.3,2.4,2.6,2.8,1.8,2.35,3}){
                SelectDesktop(value);
                if(value>0)Require(desktop.Active&&desktop.ReadbackMatches,"Ramp "+value);
                else Baseline();
            }
            foreach(double value in new[]{1d,3.05,4,5,6}){
                SelectDesktop(value);
                log.Add($"Gamma {value} · {desktop.Status}");
                desktop.Restore();
                Baseline();
            }
            SelectDesktop(2.2);
            var signal=new BrowserSignal("fixture","youtube.com",1,"brave",true,false,true,false,"unknown");
            void Playback(BrowserSignal? message){
                feeds.Clear();
                if(message!=null)feeds["fixture"]=(message,DateTimeOffset.UtcNow);
                UpdateVideos(new(true,false,100,true));ApplyDesktop();
            }
            foreach(string hint in new[]{"pq","hlg","unknown"}){
                Playback(signal with{Transfer=hint});Baseline();Playback(null);Require(desktop.ReadbackMatches,"Playback resume "+hint);
            }
            Preferences.ProtectUnknownVideo=false;Playback(signal);Require(desktop.Active,"Unknown opt-out");
            Preferences.RtxConfigured=true;Preferences.GlobalVideo=BrowserMode.Smart;
            Playback(signal with{Transfer="sdr"});Baseline();
            Preferences.ProtectUnknownVideo=true;Preferences.RtxConfigured=false;Playback(null);
            nativeGame=true;ApplyDesktop();Baseline();nativeGame=false;ApplyDesktop();Require(desktop.ReadbackMatches,"Game resume");
            log.Add("All fixed ramp readbacks, identity and simulated PQ/HLG/unknown/RTX/game suspension and release passed.");
            source.Show();source.Refresh();
            var profile=new GameProfile{Executable="Fixture.exe",Name="Fixture",Source=SourceStatus.ConfirmedSdr,Mode=ConversionMode.GammaOnly};
            var app=new RunningApp(source.Handle,profile.Executable,"Fixture",profile.Name);
            await Start(app,profile,followDisplay:true);
            var gpu=engine??throw new IOException("WGC failed "+Status.Text);
            ApplyDesktop();Baseline();
            ChangeColor(ColorMethod.Match);
            Require(gpu.Correction.Method==ColorMethod.Match,"Match not routed");
            log.Add(Reference.Description);
            ChangeColor(ColorMethod.Adaptive);
            log.Add(Reference.Description+" · "+Reference.Colors);
            Require(gpu.Correction.Method==ColorMethod.Adaptive,"Adaptive not routed");
            for(int i=0;i<90&&gpu.Shadows.Weight<.08;i++){
                source.Refresh();await Task.Delay(60);
                FastTick(null,EventArgs.Empty);
                if(engine==null)throw new IOException("Test capture lost "+Status.Text);
            }
            ApplyDesktop();
            log.Add($"{gpu.Adapter} · {GameColorState.Text} · {GameDetails.Text}");
            Require(gpu.Shadows.Samples>=3&&gpu.Shadows.Weight>0,"No raised-plateau response "+gpu.Metrics);
            BlackSlider.Value=0;
            Require(gpu.Correction.Strength==0&&gpu.Shadows.Weight==0,"Zero strength");
            BlackSlider.Value=30;
            SetTone(CurrentTone() with{Gamma=2.2});ApplyDesktop();Require(gpu.Correction==default,"Double gamma");
            SetTone(CurrentTone() with{Gamma=0});ApplyDesktop();
            Require(gpu.Correction.Method==ColorMethod.Adaptive,"Neutral gamma resume");
            Playback(signal with{Transfer="pq"});Require(gpu.Correction==default,"Native stream protection");Playback(null);
            Require(gpu.Correction.Method==ColorMethod.Adaptive,"Surface resume");
            profile.Source=SourceStatus.WindowsAutoHdr;ApplyDesktop();Require(gpu.Correction==default,"Auto HDR protection");
            profile.Source=SourceStatus.ConfirmedSdr;profile.Mode=ConversionMode.ForceSdrToHdr;
            SetTone(CurrentTone() with{Comparison=Comparison.FullHdr});ApplyDesktop();Require(gpu.Correction==default,"Double HDR");
            FailSafe();Baseline();Require(engine==null&&paused,"Emergency release");
            log.Add("WGC routing, zero strength, manual gamma isolation, simulated video, Auto HDR, full HDR and emergency bypass passed.");
        }finally{Stop();desktop.Restore();Baseline();}
        return "PASS · "+string.Join(Environment.NewLine,log);
    }
}
