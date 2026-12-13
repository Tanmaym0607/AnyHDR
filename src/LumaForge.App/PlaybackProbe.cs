using System.Diagnostics;
using LumaForge.Core;
using LumaForge.Platform;

namespace LumaForge.App;
public partial class MainWindow
{
    sealed record PlaybackProbe(string Token,DateTimeOffset Until,bool Sent=false);
    PlaybackProbe? probe;
    readonly HashSet<string> attemptedProbes=[];
    void UpdateProbe(List<BrowserSignal> signals,VideoPower power,DateTimeOffset now,bool confirmed){
        bool allowed=Preferences.AutomaticManagement&&Preferences.YouTubeCompanion&&Preferences.ProbeYouTube&&
            Preferences.GlobalVideo==BrowserMode.HdrOnly&&BrowserPolicy.NativeAllowed(Preferences,power)&&
            !videoHeld&&!paused&&!closing&&CanRequestDisplay&&!CrashRecovery.Interrupted&&display!=null;
        if(!allowed||confirmed)probe=null;
        else if(probe is {} current){
            // A reload briefly removes the tab's signal. Keep the original deadline.
            if(now>=current.Until||signals.Any(v=>v.ProbeId==current.Token&&(v.Skip||v.Paused&&!current.Sent)))probe=null;
        }else if(lastHdrObserved!=true&&signals.FirstOrDefault(v=>v.IsValid&&v.Tabs>0&&v.Playing&&v.Visible&&!v.Skip&&
            v.ProbeId!=null&&!attemptedProbes.Contains(v.ProbeId))?.ProbeId is {} token&&!HdrDisplay.Active(display!)){
            if(attemptedProbes.Count>=1024)attemptedProbes.Clear();
            attemptedProbes.Add(token);
            probe=new(token,now.AddSeconds(10));
        }
        requests.Set("youtube-probe",probe!=null,now);
    }
    string[]? ProbeRefresh(BrowserSignal signal){
        if(probe is not {Sent:false} p||p.Until<=DateTimeOffset.UtcNow||!CanRequestDisplay||paused||
            !signal.Expand().Any(v=>v.Playing&&!v.Skip&&v.ProbeId==p.Token))return null;
        probe=p with{Sent=true};
        return [p.Token];
    }

    // Opt-in, short-lived marker. Never log or forward the rest of the title.
    static IEnumerable<BrowserSignal> PlaybackMarkers(){
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach(var app in new[]{"brave","chrome","msedge","firefox","opera","vivaldi"})
        foreach(var process in Process.GetProcessesByName(app)){
            using(process){
                string title;
                try{title=process.MainWindowTitle;}catch(InvalidOperationException){continue;}
                if(!title.StartsWith("[AnyHDR:",StringComparison.Ordinal))continue;
                int end=title.IndexOf(']');
                if(end<0||end>28)continue;
                var parts=title[8..end].Split(':');
                if(parts.Length!=2||parts[0] is not ("pq" or "hlg" or "video" or "available")||
                   !long.TryParse(parts[1],out var at)||at<now-12||at>now+1)continue;
                yield return new(Guid.Empty.ToString("N"),"video",1,BrowserPolicy.Identify(app)??"Unknown",
                    true,false,true,false,parts[0] is "video" or "available"?"unknown":parts[0],NativeHdrAvailable:parts[0]=="available");
            }
        }
    }
}
