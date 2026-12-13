using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using LumaForge.Core;
using LumaForge.Platform;
using Path=System.IO.Path;

namespace LumaForge.App;

public partial class MainWindow
{
    string? edgeId;
    DateTime edgeDeadline;
    bool PreparingHdr=>DateTimeOffset.UtcNow<overrideUntil;
    const string PlayerTitle="AnyHDR local playback";

    bool videoHeld;
    DateTimeOffset? videoIdleAt;
    void HoldCurrentVideo(){
        videoHeld=localOpen&&localPlaying||lastPlaying.Count>0||feeds.Values.Any(x=>x.Signal.Expand().Any(v=>v.Playing));
        videoIdleAt=null;
        videoCandidates.Clear();probe=null;requests.Set("youtube-probe",false,DateTimeOffset.UtcNow);
        foreach(var key in new[]{"native-video","rtx-eligible","local-video","local-rtx"})
            requests.Set(key,false,DateTimeOffset.UtcNow);
    }
    void ObservePlayback(bool playing,DateTimeOffset now,bool eligible){
        if(videoIdleAt is {} idle&&now-idle>=TimeSpan.FromSeconds(2))videoHeld=false;
        if(!playing){
            videoIdleAt??=now;
        }else videoIdleAt=null;
        if(!eligible||!manualSuppressed||paused||videoHeld||!playing||!Preferences.AutomaticManagement||
           suppressedGames.Any(id=>libraryApps.Any(a=>a.Session==id)))return;
        // New playback can follow a manual SDR switch made while idle.
        // An existing video stays suppressed through a power change or short buffering gap.
        if(!CrashRecovery.Interrupted&&display!=null&&!HdrDisplay.Active(display))manualSuppressed=false;
    }
    void SyncVideoState(){
        if(VideoState==null)return;
        ShowBrowserStatus();
        bool off=!Preferences.AutomaticManagement;
        VideoResume.Content=off?"Enable automatic HDR for games and video":"Resume automation";
        VideoResume.Visibility=off||paused||manualSuppressed||videoHeld?Visibility.Visible:Visibility.Collapsed;
        VideoState.Text=paused?"Emergency pause · choose Resume automation to restart.":
            off?"Automatic HDR is off. The saved playback modes are inactive.":
            videoHeld?"Manual SDR override · waiting for playback to end or Resume automation.":
            manualSuppressed?"Manual SDR override · waiting for new playback or Resume automation.":
            mediaUnavailable?"Windows video detection unavailable. Companion and file opening still work.":VideoGuidance();
    }
    void ResumeVideo(object sender,RoutedEventArgs e){
        if(!Preferences.AutomaticManagement){
            AutomationEnabled.IsChecked=true;OptionsChanged(AutomationEnabled,new());
            if(!Preferences.AutomaticManagement||paused){SyncVideoState();return;}
        }else Resume(sender,e);
        SyncVideoState();if(!smokeMode)_=Tick();
    }
    string VideoGuidance(){
        if(!Preferences.AutomaticManagement)return "Automatic HDR management is off in Settings.";
        if(manualSuppressed)return "Automatic HDR is paused. Choose Resume automation when ready.";
        if(batteryDisplayBlocked)return "Windows turned HDR off on battery. Waiting for AC power.";
        string companion="";
        if(probe!=null)return companion+" Checking for hidden HDR formats for up to 10 seconds.";
        if(Preferences.GlobalVideo==BrowserMode.HdrOnly&&feeds.Values.Any(f=>f.Signal.Expand().Any(v=>v.Playing))&&!BrowserHdrRequested())
            return companion+" Native HDR Only needs a confirmed HDR format. If YouTube hides HDR, enable Windows HDR and reload once.";
        if(Preferences.GlobalVideo==BrowserMode.Smart||Preferences.LocalVideo==BrowserMode.Smart){
            if(!Preferences.RtxConfigured)return companion+" Confirm RTX Video HDR below for Smart SDR playback.";
            if(!rtxAvailable)return companion+" No NVIDIA RTX adapter detected.";
            var p=ReadVideoPower();
            if(p.OnAc!=true)return companion+" Connect AC power for RTX Video HDR requests.";
            if(p.Saver)return companion+" Energy Saver pauses RTX Video HDR requests.";
        }
        return "Automatic HDR management enabled.";
    }

    void CopyVideoScript(object sender,RoutedEventArgs e){
        try{
            System.Windows.Clipboard.SetText(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"AnyHDR.user.js")));
            VideoMarkers.IsChecked=Preferences.VideoMarkers=true;
            Save();
            SetupSteps.Text="Script copied. Paste it into your userscript manager, save and reload the video.";
        }catch(Exception ex){SetupSteps.Text=ex.Message;}
    }
    void OpenCompanion(object sender,RoutedEventArgs e){
        try{
            var dir=CompanionFolder;
            if(!Directory.Exists(dir))throw new DirectoryNotFoundException("Use the browser-extension folder in the published AnyHDR package.");
            using var folder=Process.Start(new ProcessStartInfo(dir){UseShellExecute=true});
            Status.Text="Select Install extension to register the host and copy the installation path.";
        }catch(Exception ex){Report(ex);}
    }

    Process? LaunchEdgeVideo(string path,string id){
        var edge=new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.LocalApplicationData}
            .Select(folder=>Path.Combine(Environment.GetFolderPath(folder),@"Microsoft\Edge\Application\msedge.exe"))
            .FirstOrDefault(File.Exists)??throw new FileNotFoundException("Microsoft Edge was not found. Use the default player.");
        var file=new Uri(Path.GetFullPath(path));
        if(file.IsUnc)throw new IOException("Play in Edge requires a local file.");
        var page=new Uri(Path.Combine(AppContext.BaseDirectory,"VideoPlayer.html"));
        var start=new ProcessStartInfo(edge){UseShellExecute=false};
        if(smokeMode){
            start.ArgumentList.Add("--user-data-dir="+Path.Combine(Path.GetTempPath(),"AnyHDR-Edge-"+id));
            start.ArgumentList.Add("--no-first-run");
        }
        start.ArgumentList.Add($"--app={page.AbsoluteUri}#id={id}&file={Uri.EscapeDataString(file.AbsoluteUri)}");
        return Process.Start(start);
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern nint FindWindow(string? className,string title);

    // Edge may reuse an existing process. Follow only the random, per-launch window title.
    void RefreshEdgeVideo(){
        var prefix=$"AnyHDR {edgeId} ";
        bool Has(string state)=>FindWindow("Chrome_WidgetWin_1",prefix+state)!=0;
        if(Has("Playing")){localPlaying=localHasVideo=true;edgeDeadline=default;}
        else if(Has("Paused")||Has("Audio")){localPlaying=false;edgeDeadline=default;}
        else if(Has("Ended")||Has("Unsupported")||DateTime.UtcNow>=edgeDeadline)EndLocalVideo(this,new());
    }
}
