namespace LumaForge.Core;
public enum BrowserMode { UseGlobalSettings, Manual, Playback, PreemptiveYouTube, AlwaysWhileRunning, HdrOnly, Smart, AllVideos }
public readonly record struct VideoPower(bool? OnAc, bool Saver, int BatteryPercent, bool HasRtxAdapter);
public static class BrowserPolicy
{
    public static string? Identify(string name){
        name=Path.GetFileName(name);
        foreach(var (key,aliases) in new[]{("brave",new[]{"brave","BraveSoftware.Brave","BraveBrowser"}),("chrome",new[]{"chrome"}),("msedge",new[]{"edge","msedge","Microsoft.MicrosoftEdge"}),("firefox",new[]{"firefox","Mozilla.Firefox","308046B0AF4A39CB"})})
            if(aliases.Any(a=>name.Equals(a,StringComparison.OrdinalIgnoreCase)||name.StartsWith(a+".",StringComparison.OrdinalIgnoreCase)||name.StartsWith(a+"!",StringComparison.OrdinalIgnoreCase)||name.StartsWith(a+"_",StringComparison.OrdinalIgnoreCase)))return key;
        return null;
    }
    public static readonly BrowserMode[] Modes=[BrowserMode.Manual,BrowserMode.HdrOnly,BrowserMode.Smart];

    public static void Migrate(Settings s){
        var prior=s.GlobalVideo;
        if(prior==BrowserMode.UseGlobalSettings)
            prior=s.RtxConfigured||s.BrowserPlaybackHdr?BrowserMode.Smart:
                s.YouTubeCompanion||s.BrowserAlwaysHdr?BrowserMode.HdrOnly:BrowserMode.Manual;
        s.GlobalVideo=Normalize(prior);
        s.LocalVideo=Normalize(s.LocalVideo??s.GlobalVideo);
        s.BrowserAlwaysHdr=s.BrowserPlaybackHdr=false;
    }
    static BrowserMode Normalize(BrowserMode mode)=>mode switch{
        BrowserMode.AllVideos or BrowserMode.Playback or BrowserMode.Smart=>BrowserMode.Smart,
        BrowserMode.PreemptiveYouTube or BrowserMode.AlwaysWhileRunning or BrowserMode.HdrOnly=>BrowserMode.HdrOnly,
        _=>BrowserMode.Manual
    };

    public static bool NativeAllowed(Settings s,VideoPower power)=>power.OnAc==true||s.NativeBattery;
    static bool RtxAllowed(Settings s,VideoPower power) => s.RtxConfigured && power.HasRtxAdapter && power.OnAc == true && !power.Saver;

    public static bool LocalFile(Settings s,VideoTransfer transfer,VideoPower power,bool edge=false,bool hasVideo=false){
        if(!s.AutomaticManagement||s.LocalVideo is not (BrowserMode.HdrOnly or BrowserMode.Smart))return false;
        if(transfer is VideoTransfer.Pq or VideoTransfer.Hlg)return NativeAllowed(s,power);
        return (transfer==VideoTransfer.Sdr||hasVideo)&&s.LocalVideo==BrowserMode.Smart&&
            RtxAllowed(s,power);
    }

    public static bool WatchMediaSessions(Settings s)=>s.AutomaticManagement&&
        (s.GlobalVideo!=BrowserMode.Manual||s.LocalVideo!=BrowserMode.Manual);

    // Windows media sessions provide playback type, but no reliable transfer metadata.
    public static string? MediaPlayback(Settings s,string name,VideoPower power){
        if(!s.AutomaticManagement)return null;
        var browser=Identify(name);
        if(browser!=null)return s.GlobalVideo==BrowserMode.Smart&&RtxAllowed(s,power)?"rtx-eligible":null;
        bool knownPlayer=ProfilePolicy.IsMediaProcess(name)||ProfilePolicy.IsMediaProcess(Path.GetFileNameWithoutExtension(name))||
            name.StartsWith("Microsoft.ZuneMusic_8wekyb3d8bbwe!",StringComparison.OrdinalIgnoreCase);
        return s.LocalVideo==BrowserMode.Smart&&knownPlayer
            &&RtxAllowed(s,power)?"local-rtx":null;
    }

    public static string? Video(Settings s,BrowserSignal v,VideoPower power,bool marker=false){
        if(!s.AutomaticManagement||!(marker?s.VideoMarkers:s.YouTubeCompanion)||v.Skip||!v.IsValid||v.Tabs==0||
           !v.Playing||!s.BackgroundVideo&&!v.Visible||s.GlobalVideo==BrowserMode.Manual)return null;
        if(v.NativeHdrAvailable||v.Transfer is "pq" or "hlg")return NativeAllowed(s,power)?"native-video":null;
        return s.GlobalVideo==BrowserMode.Smart&&RtxAllowed(s,power)?"rtx-eligible":null;
    }
}
