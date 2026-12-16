using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using LumaForge.Core;
using LumaForge.Engine;
using LumaForge.Platform;

namespace LumaForge.App;
public partial class MainWindow
{
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(nint window,out uint processId);
    [DllImport("user32.dll")]static extern nint GetWindow(nint hwnd,uint command);
    [DllImport("kernel32.dll")]static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool QueryFullProcessImageName(Microsoft.Win32.SafeHandles.SafeProcessHandle process,uint flags,System.Text.StringBuilder buffer,ref int length);
    static string ImagePath(Process process,string name){
        // Full module enumeration can fail even for queryable game processes.
        using var handle=OpenProcess(0x1000,false,process.Id); // PROCESS_QUERY_LIMITED_INFORMATION
        if(!handle.IsInvalid){
            int length=1024;
            var path=new System.Text.StringBuilder(length);
            if(QueryFullProcessImageName(handle,0,path,ref length))return path.ToString();
        }
        try{return process.MainModule?.FileName??name+".exe";}catch{return name+".exe";}
    }
    static List<RunningApp> EnumerateApps(){
        var list=new List<RunningApp>();
        var foreground=PresentationWindow.GetForegroundWindow();
        GetWindowThreadProcessId(foreground,out uint foregroundPid);
        foreach(var p in Process.GetProcesses())using(p){
            try{
                if(p.Id==Environment.ProcessId)continue;
                nint handle=p.MainWindowHandle;
                if(p.Id==foregroundPid&&foreground!=0&&GetWindow(foreground,4)==0)handle=foreground;
                if(handle==0)continue;
                string name=p.ProcessName,title=p.MainWindowTitle;
                if(ProfilePolicy.SystemUtility(name)||RecordingCompatibility.IsRecorder(name)||
                    title.Equals("Realtek Audio Console",StringComparison.OrdinalIgnoreCase))continue;
                string path=ImagePath(p,name);
                if(ProfilePolicy.IsWallpaper(path))continue;
                list.Add(new(handle,path,name,title,p.Id));
            }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        }
        return list.OrderBy(x=>x.ProcessName).ToList();
    }
    GameProfile? ProfileFor(RunningApp app)=>ProfilePolicy.Select(Preferences.Profiles,app.Path,app.ProcessName);
    bool OnDisplay(RunningApp app)=>display!=null&&PresentationWindow.MonitorFromWindow(app.Handle,2)==display.HMonitor;
    // A manual Windows off applies to the current games, including HWND replacements.
    // A subsequent game launch is a fresh request. Emergency pause is separate.
    readonly HashSet<long> suppressedGames=[];
    void SuppressCurrentGames(IEnumerable<RunningApp> apps){
        manualSuppressed=true;HoldCurrentVideo();SyncVideoState();
        suppressedGames.Clear();
        foreach(var app in apps)if(ProfileFor(app)!=null)suppressedGames.Add(app.Session);
        requests.Set("game-launch",false,DateTimeOffset.UtcNow);
        handoffUntil=default;
        requests.Set("launcher-handoff",false,DateTimeOffset.UtcNow);
    }
    void UpdateLaunchRequest(List<RunningApp> apps,bool active){
        var now=DateTimeOffset.UtcNow;
        bool launch=false,newLaunch=false;
        foreach(var app in apps){
            if(!ProfilePolicy.RequestsWindowsHdr(ProfileFor(app),Preferences.SyncWindows)||!OnDisplay(app))continue;
            launch=true;
            if(!suppressedGames.Contains(app.Session))newLaunch=true;
        }
        if(manualSuppressed&&(active||Preferences.AutomaticManagement&&newLaunch)){
            manualSuppressed=false;suppressedGames.Clear();
        }
        if(launch)handoffUntil=default;
        TrackHandoff(apps);
        requests.Set("game-launch",Preferences.AutomaticManagement&&!manualSuppressed&&launch,now);
    }
    readonly HashSet<long> stoppedSessions=[];
    long targetSession;
    void BlockSession(){
        if(targetSession!=0)stoppedSessions.Add(targetSession);
    }
    RunningApp? ChooseConversion(List<RunningApp> apps,RunningApp? foreground,bool active){
        stoppedSessions.RemoveWhere(session=>!apps.Any(a=>a.Session==session));
        if(cameraActive||!active||manualSuppressed||paused||patternMode||CrashRecovery.Interrupted||
            !Preferences.AutomaticManagement||!Preferences.CustomConversionEnabled)return null;
        bool Eligible(RunningApp a)=>!stoppedSessions.Contains(a.Session)&&OnDisplay(a)&&
            !PresentationWindow.IsIconic(a.Handle)&&!ProfilePolicy.IsMediaProcess(a.ProcessName)&&
            ProfileFor(a) is {AutoActivate:true,ConversionAllowed:true} profile&&inspector.Check(a.Path).Capture(profile)!=ProcessingPath.Bypass;
        var candidate=foreground!=null&&Eligible(foreground)?foreground:null;
        if(candidate==null&&engine==null){
            // Arm a single unambiguous game while focus is elsewhere. FastTick gates actual rendering.
            var possible=apps.Where(Eligible).Take(2).ToArray();
            if(possible.Length==1)candidate=possible[0];
        }
        if(candidateWindow!=(candidate?.Handle??0)){candidateWindow=candidate?.Handle??0;candidateSince=DateTime.UtcNow;}
        if(candidate==null||candidate.Handle==targetWindow||DateTime.UtcNow<gammaStableAt||DateTime.UtcNow<retryAfter||
            DateTime.UtcNow-candidateSince<TimeSpan.FromSeconds(Preferences.ActivationSeconds))return null;
        if(engine!=null){Stop();RefreshRunning(apps);}
        RunningApps.SelectedItem=RunningApps.Items.Cast<RunningApp>().FirstOrDefault(a=>a.Handle==candidate.Handle);
        return candidate;
    }
    void ProfileAutoChanged(object sender,RoutedEventArgs e){
        if(initializing||SelectedProfile is not GameProfile p)return;
        try{
            // Materialize the inherited launch choice before editing conversion independently.
            p.WindowsHdrOnLaunch??=ProfilePolicy.RequestsWindowsHdr(p,Preferences.SyncWindows);
            p.AutoActivate=ProfileAuto.IsChecked==true;
            ProfileWindowsHdr.IsChecked=ProfilePolicy.RequestsWindowsHdr(p,Preferences.SyncWindows);
            Save();if(!smokeMode)_=Tick();
        }catch(Exception ex){Report(ex);}
    }
    void SelectForegroundGame(){
        var apps=EnumerateApps();
        RefreshRunning(apps);
        var foreground=apps.FirstOrDefault(a=>a.Handle==PresentationWindow.GetForegroundWindow());
        if(foreground==null||ProfileFor(foreground)==null)return;
        RunningApps.SelectedItem=RunningApps.Items.Cast<RunningApp>().FirstOrDefault(a=>a.Handle==foreground.Handle);
    }
    async void ProcessingModeChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e){
        if(initializing||SelectedProfile is not {} p||ProfileMode.SelectedItem is not ConversionMode mode||mode==p.Mode)return;
        try{
            bool live=ReferenceEquals(activeProfile,p);
            var app=live?libraryApps.FirstOrDefault(a=>a.Handle==targetWindow):null;
            p.Mode=mode;
            p.Tone=ModeTone(mode,p.Tone);
            var path=ProfileEvidence(p).Capture(p);RefreshEngineCard();
            bool restart=live&&(advancedSession.Pid!=0?!ProfileEvidence(p).Requested(p):path!=sessionPath);
            if(restart)Stop();
            if(live||engine==null&&advancedSession.Pid==0){SetTone(p.Tone);SendTone(p.Tone);}
            ProfileWindowsHdr.IsChecked=ProfilePolicy.RequestsWindowsHdr(p,Preferences.SyncWindows);
            Save();
            Status.Text=mode==ConversionMode.NativeHdrCorrection&&!ProfilePolicy.ConfirmedHdr(p.Source)?
                "Mode saved. Confirm an HDR source in Profiles and save the profile.":"Processing mode saved.";
            if(!smokeMode){
                if(restart&&path!=ProcessingPath.Bypass&&app!=null&&!paused&&!busy)await Start(app,p,followDisplay:true);
                else await Tick();
            }
        }catch(Exception ex){Report(ex);}
    }
    static ToneSettings ModeTone(ConversionMode mode,ToneSettings tone)=>mode switch{
        ConversionMode.GammaOnly=>tone with{Comparison=Comparison.GammaOnly},
        ConversionMode.NativeHdrCorrection=>tone with{Comparison=Comparison.FullHdr,Correction=true,Strength=tone.Strength>0?tone.Strength:1},
        _=>tone with{Comparison=Comparison.FullHdr}
    };
}
