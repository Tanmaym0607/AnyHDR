using System.IO.MemoryMappedFiles;
using LumaForge.Core;
using LumaForge.Platform;

namespace LumaForge.App;

// The game-local add-on polls a small control block on Present. No frame data,
// pointers, paths, shader bytes or executable commands cross this boundary.
internal sealed class AdvancedSession {
    MemoryMappedFile? file;
    MemoryMappedViewAccessor? view;
    long lastSent;
    public int Pid {get;private set;}
    public bool Active(int pid){
        if(pid==0||Pid!=pid||view==null||view.ReadInt32(8)==0)return false;
        long applied=view.ReadInt64(16);
        return applied>0&&Environment.TickCount64-applied is >=0 and <2000;
    }
    public void Start(int pid){
        Stop();
        if(pid<=0)throw new ArgumentException("No running game.");
        file=MemoryMappedFile.CreateOrOpen(@"Local\AnyHDR.CP2077.v1."+pid,32);
        try{
            view=file.CreateViewAccessor(0,32);
            view.Write(0,0L);view.Write(8,0);view.Write(16,0L);
            Pid=pid;
        }catch{Stop();throw;}
    }
    public void Publish(int variant){
        if(view==null)return;
        if(view.ReadInt32(8)!=variant)view.Write(16,0L);
        view.Write(8,variant);
        view.Write(0,lastSent=Environment.TickCount64);
    }
    public void KeepAlive(){
        if(view!=null&&Environment.TickCount64-lastSent>=500)
            view.Write(0,lastSent=Environment.TickCount64);
    }
    public void Stop(){
        if(view!=null){view.Write(0,0L);view.Dispose();view=null;}
        file?.Dispose();file=null;Pid=0;
    }
}
public partial class MainWindow {
    readonly AdvancedSession advancedSession=new();
    void StartAdvanced(RunningApp app,GameProfile profile){
        if(display==null||!HdrDisplay.Active(display)){
            Status.Text="Enable Windows HDR and HDR10 PQ in the game first.";return;
        }
        if(!inspector.Check(app.Path,true).Requested(profile))return;
        RunningApps.SelectedItem=RunningApps.Items.Cast<RunningApp>().FirstOrDefault(a=>a.Handle==app.Handle);
        desktop.Restore();
        advancedSession.Start(app.Pid);
        activeProfile=profile;targetWindow=app.Handle;targetSession=app.Session;
        SetTone(profile.Tone);
        ConversionToggle.Content="Stop";
        ConversionToggle.ToolTip="Return to the game's original rendering";
        PublishAdvanced(profile.Tone);
    }
    void UpdateAdvanced(List<RunningApp> apps,RunningApp? foreground,bool eligible){
        bool allowed=eligible&&!paused&&!manualSuppressed&&!cameraActive&&!patternMode&&
            Preferences.CustomConversionEnabled&&!CrashRecovery.Interrupted;
        if(advancedSession.Pid==0&&allowed&&engine==null&&Preferences.AutomaticManagement&&
           foreground!=null&&OnDisplay(foreground)&&!stoppedSessions.Contains(foreground.Session)&&
           ProfileFor(foreground) is {AutoActivate:true} p&&inspector.Check(foreground.Path).Requested(p))
            StartAdvanced(foreground,p);
        if(advancedSession.Pid==0)return;
        var app=apps.FirstOrDefault(a=>a.Pid==advancedSession.Pid&&a.Handle==targetWindow);
        if(!allowed||app==null||app.Session!=targetSession||!OnDisplay(app)||activeProfile==null||
           !ReferenceEquals(ProfileFor(app),activeProfile)||!inspector.Check(app.Path).Requested(activeProfile)){
            Stop();return;
        }
        PublishAdvanced(activeProfile.Tone);
    }
    void PublishAdvanced(ToneSettings s){
        double peak=Math.Min(s.PeakNits,PanelLimit>0?PanelLimit:450);
        int index=peak>=1000?2:peak>=600?1:peak>=450?0:-1;
        bool use=index>=0&&s.Comparison==Comparison.FullHdr;
        advancedSession.Publish(use?1+index+(s.PaperWhite>=180?3:0):0);
        ConversionCaption.Text=index<0?"Original game · Advanced HDR needs a peak setting of at least 450 nits":
            !use?"Original game · Advanced HDR suspended":
            advancedSession.Active(advancedSession.Pid)?$"Advanced HDR · {(s.PaperWhite>=180?200:160)} nit white · {new[]{450,600,1000}[index]} nit peak":
            "Waiting for verified HDR10 PQ scene rendering · the original game remains visible";
    }
}
