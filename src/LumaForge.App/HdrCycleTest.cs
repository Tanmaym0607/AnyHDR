using System.IO;
using LumaForge.Core;
using LumaForge.Engine;
using LumaForge.Platform;
namespace LumaForge.App;
public partial class MainWindow{
    // A fresh browser profile inherits the diagnostic pipe ID. Ignore personal browser sessions.
    internal async Task<string> CheckBrowser(string path,string pipeId,bool smart){
        if(!smokeMode||CrashRecovery.Pending||!Guid.TryParseExact(pipeId,"N",out _))throw new IOException("Use a private diagnostic pipe and a clean display session");
        display=new MonitorManager().EnumerateMonitors().Single(m=>m.IsHdrCapable);
        rtxAvailable=GpuPipeline.HasRtxAdapter();
        bool original=HdrDisplay.Active(display);
        if(!NativeGammaRamp.TryRead(display.DeviceName,out var r,out var g,out var b))throw new IOException("No ramp baseline");
        var prior=new Gdi32.GammaRamp{Red=r,Green=g,Blue=b};
        Preferences.YouTubeCompanion=Preferences.ProbeYouTube=Preferences.RtxConfigured=true;
        Preferences.GlobalVideo=smart?BrowserMode.Smart:BrowserMode.HdrOnly;
        Preferences.DeactivationSeconds=Environment.GetCommandLineArgs().Contains("--return-10s")?10:0;
        var lines=new List<string>();
        void Note(string text){
            if(lines.LastOrDefault()==text)return;
            lines.Add(text);File.WriteAllLines(path,lines);
        }
        CrashRecovery.SaveHdr(DisplayKey,original);
        try{
            if(original){HdrDisplay.Set(display,false);await Task.Delay(1000);}
            if(HdrDisplay.Active(display))throw new IOException("Cannot start in SDR");
            lastHdrObserved=false;
            Note("SDR · "+Preferences.GlobalVideo);
            using var lab=new BrowserBridge(signal=>Dispatcher.InvokeAsync(async ()=>{
                var reply=await OnBrowserSignal(signal);
                Note(string.Join(",",signal.Expand().Select(t=>$"{t.Browser} playing={t.Playing} transfer={t.Transfer} formats={t.NativeHdrAvailable}"))+
                    $" Windows HDR={reply.HdrActive} {string.Join(",",requests.Owners)} {reply.Message}");
                return reply;
            }).Task.Unwrap(),"LumaForge.Test."+pipeId);
            for(int i=0;i<90;i++){
                await Task.Delay(500);
                UpdateVideos(ReadVideoPower());
                if(!requests.WantsHdr(DateTimeOffset.UtcNow,0,Preferences.DeactivationSeconds)&&hdrOwned){
                    RestoreOwnedHdr();Note("Released · HDR="+HdrDisplay.Active(display));
                }
                if(hdrOwned&&lastHdrObserved==true&&!HdrDisplay.Active(display))break;
            }
        }finally{
            closing=true;generation++;desktop.Restore();
            if(HdrDisplay.Active(display)!=original){HdrDisplay.Set(display,original);await Task.Delay(900);}
            if(HdrDisplay.Active(display)!=original)throw new IOException("Restore display before continuing");
            CrashRecovery.RestoreRamp(DisplayKey,prior);CrashRecovery.ClearHdr();
        }
        return string.Join(Environment.NewLine,lines)+"\nOriginal display state restored.";
    }

    internal async Task<string> CheckVideo(string fixture){
        if(!smokeMode||CrashRecovery.Pending||!File.Exists(fixture))throw new IOException("Need a clean session and a short local video fixture.");
        display=new MonitorManager().EnumerateMonitors().Single(m=>m.IsHdrCapable);
        rtxAvailable=GpuPipeline.HasRtxAdapter();
        if(ReadVideoPower().OnAc!=true||!rtxAvailable)throw new IOException("Start on AC with RTX available.");
        bool original=HdrDisplay.Active(display);
        if(!NativeGammaRamp.TryRead(display.DeviceName,out var r,out var g,out var b))throw new IOException("No ramp baseline");
        var prior=new Gdi32.GammaRamp{Red=r,Green=g,Blue=b};
        Preferences.GameReturnSeconds=Preferences.DeactivationSeconds=0;
        Preferences.YouTubeCompanion=Preferences.RtxConfigured=true;
        Preferences.GlobalVideo=BrowserMode.HdrOnly;
        Preferences.LocalVideo=BrowserMode.Smart;
        CrashRecovery.SaveHdr(DisplayKey,original);
        try{
            if(original){HdrDisplay.Set(display,false);await Task.Delay(1200);}
            if(HdrDisplay.Active(display))throw new IOException("Could not prepare SDR");
            lastHdrObserved=false;
            SuppressCurrentGames([]);
            var film=new BrowserSignal(Guid.NewGuid().ToString("N"),"youtube.com",1,"brave",true,false,true,false,"sdr",42);
            if((await OnBrowserSignal(film)).HdrActive)throw new IOException("Native only activated on SDR.");
            if(!manualSuppressed)throw new IOException("Ineligible SDR cleared an override");
            var native=await OnBrowserSignal(film with{NativeHdrAvailable=true});
            if(!native.HdrActive||native.RefreshTabs?.Contains(42)!=true)throw new IOException("No HDR or refresh. "+native.Message);
            HdrOff(this,new());
            await Task.Delay(900);
            Preferences.GlobalVideo=BrowserMode.Smart;
            if((await OnBrowserSignal(film)).HdrActive||!videoHeld)throw new IOException("Manual off was not respected");
            await OnBrowserSignal(film with{Playing=false,Paused=true});
            await Task.Delay(2100);
            var next=await OnBrowserSignal(film);
            if(!next.HdrActive)throw new IOException($"New Smart playback blocked. {next.Message} {Status.Text}");
            if(!requests.Owners.Contains("rtx-eligible"))throw new IOException("No Smart browser request.");
            feeds.Clear();
            await Tick([]);
            if(hdrOwned||HdrDisplay.Active(display))throw new IOException("Browser release failed. "+Status.Text);
            Preferences.ProbeYouTube=true;
            Preferences.GlobalVideo=BrowserMode.HdrOnly;
            var unknown=film with{ProbeId=Guid.NewGuid().ToString("N")};
            var retry=await OnBrowserSignal(unknown);
            if(!retry.HdrActive||retry.ProbeTokens?.Single()!=unknown.ProbeId||
                (await OnBrowserSignal(unknown)).ProbeTokens!=null)throw new IOException("Probe refresh count");
            await Task.Delay(10100);
            await Tick([]);
            if(hdrOwned||HdrDisplay.Active(display)||(await OnBrowserSignal(unknown)).HdrActive)
                throw new IOException("Probe did not expire or repeated");
            feeds.Clear();
            Preferences.GlobalVideo=BrowserMode.Manual;
            await StartLocalPlayback(fixture,true);
            if(!hdrOwned||!HdrDisplay.Active(display))throw new IOException("Local preparation failed. "+Status.Text);
            bool played=false;
            for(int i=0;i<45&&localOpen;i++){
                await Task.Delay(500);
                await Tick([]);
                if(edgeDeadline==default&&localPlaying&&localOpen&&HdrDisplay.Active(display))played=true;
            }
            if(!played||localOpen||hdrOwned||HdrDisplay.Active(display))throw new IOException($"Edge played={played}, open={localOpen}, owned={hdrOwned}. {Status.Text}");
            return $"PASS: simulated Brave native-only rejects SDR, native availability activates Windows HDR and requests refresh, Smart accepts SDR, one hidden-format probe expires and restores SDR. Real Edge {localTransfer} video prepared HDR, played and released to SDR.";
        }finally{
            desktop.Restore();
            if(HdrDisplay.Active(display)!=original){HdrDisplay.Set(display,original);await Task.Delay(900);}
            if(HdrDisplay.Active(display)!=original)throw new IOException("Restore display before continuing");
            CrashRecovery.RestoreRamp(DisplayKey,prior);
            CrashRecovery.ClearHdr();
        }
    }
    internal async Task<string> CheckHdrCycles(){
        if(!smokeMode||CrashRecovery.Pending)throw new IOException("Resolve existing display ownership first.");
        display=new MonitorManager().EnumerateMonitors().Single(m=>m.IsHdrActive);
        string id=DisplayKey;
        if(!NativeGammaRamp.TryRead(display.DeviceName,out var r,out var g,out var b))throw new IOException("Cannot preserve original gamma");
        var previous=new Gdi32.GammaRamp{Red=r,Green=g,Blue=b};
        async Task Switch(bool enabled){
            display=new MonitorManager().EnumerateMonitors().Single(m=>m.MonitorDevicePath==id);
            if(HdrDisplay.Active(display)!=enabled)HdrDisplay.Set(display,enabled);
            for(int i=0;i<40;i++){
                await Task.Delay(150);
                if(HdrDisplay.Active(display)==enabled)return;
            }
            throw new IOException("Timed out waiting for Windows HDR");
        }
        var results=new List<string>();lastHdrObserved=true;
        CrashRecovery.SaveHdr(id,true);
        try{
            SelectDesktop(2.6);
            for(int i=0;i<2;i++){
                await Switch(false);await Tick();
                if(!manualSuppressed||HdrDisplay.Active(display)||desktop.Active)throw new IOException("Off transition failed");
                await Switch(true);await Tick();await Task.Delay(850);await Tick();
                if(!desktop.Active||SelectedDesktop!=2.6||!desktop.Status.Contains("readback matches"))throw new IOException("Failed to restore 2.6: "+DesktopState.Text);
                results.Add($"Cycle {i+1}: gamma 2.6 restored with matching driver readback. SDR white {SourceWhite():0.#}.");
                SelectDesktop(2.2);
                if(!desktop.Active||!desktop.Status.Contains("readback matches"))throw new IOException("Post-transition preset failed");
                SelectDesktop(2.6);
            }
            desktop.Restore();
            await Switch(false);
            await Tick([]);
            if(!manualSuppressed)throw new IOException("Expected manual off before a new game launch");
            Preferences.GameReturnSeconds=Preferences.DeactivationSeconds=0;
            var profile=new GameProfile{Name="HDR fixture",Executable="HdrFixture.exe",Source=SourceStatus.ConfirmedSdr,WindowsHdrOnLaunch=true,AutoActivate=false};
            Preferences.Profiles.Add(profile);
            using var source=new System.Windows.Forms.Form{Width=480,Height=320,Text="AnyHDR SDR launch fixture"};
            source.Show();
            var game=new RunningApp(source.Handle,profile.Executable,"HdrFixture",profile.Name);
            await Tick([game]);
            if(!hdrOwned||!requests.Owners.Contains("game-launch"))throw new IOException("Missing game launch request");
            if(engine!=null)throw new IOException("Conversion opt-out ignored");
            await Switch(false);await Tick([game]);await Tick([game]);
            if(HdrDisplay.Active(display)||!manualSuppressed)throw new IOException("Manual off was overridden");
            profile.AutoActivate=true;
            await Switch(true);
            for(int i=0;i<10&&engine==null;i++){
                await Task.Delay(350);
                PresentationWindow.SetForegroundWindow(source.Handle);
                await Tick([game]);
            }
            if(engine==null||!HdrDisplay.Active(display))throw new IOException("Game auto conversion failed: "+Status.Text);
            if(hdrOwned)throw new IOException("Manual on was incorrectly claimed");
            StartConversion(this,new());
            await Tick([game]);
            if(engine!=null||!HdrDisplay.Active(display))throw new IOException("Stop did not persist independently of launch HDR");
            StartConversion(this,new());
            for(int i=0;i<15&&engine==null;i++)await Task.Delay(100);
            if(engine==null)throw new IOException("UI restart failed "+Status.Text);
            Stop();source.Hide();await Tick([]);
            if(!HdrDisplay.Active(display))throw new IOException("Manual-on ownership was lost");
            await Switch(false);await Tick([]);
            source.Show();
            await Tick([game]);
            for(int i=0;i<12&&engine==null;i++){await Task.Delay(300);await Tick([game]);}
            if(engine==null||!hdrOwned)throw new IOException("Fresh launch failed after prior manual override. "+Status.Text);
            Preferences.YouTubeCompanion=true;
            Preferences.GlobalVideo=BrowserMode.HdrOnly;
            var film=new BrowserSignal(Guid.NewGuid().ToString("N"),"youtube.com",1,"brave",true,false,true,false,"pq");
            feeds[film.Session]=(film,DateTimeOffset.UtcNow);
            await Tick([game]);
            var retiring=engine;
            source.Close();
            FastTick(null,EventArgs.Empty);
            await retiring.CaptureClosed.WaitAsync(TimeSpan.FromSeconds(5));
            await Tick([]);
            if(engine!=null||!HdrDisplay.Active(display)||!requests.Owners.Contains("native-video"))
                throw new IOException("Game exit failed to hand off HDR to video");
            feeds.Clear();
            await Tick([]);
            if(HdrDisplay.Active(display)||hdrOwned)throw new IOException("Game release failed: "+Status.Text);
            results.Add("Synthetic launch, manual off/on, automatic conversion, button stop/restart, new launch, game/video handoff and SDR restoration passed.");
        }finally{
            Stop();
            await Switch(true);
            try{desktop.Restore();}finally{CrashRecovery.RestoreRamp(id,previous);}
            CrashRecovery.ClearHdr();
        }
        return string.Join(Environment.NewLine,results)+" Original Windows HDR and RGB ramps restored.";
    }
}
