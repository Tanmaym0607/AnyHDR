namespace LumaForge.Core;
public static class ProfilePolicy
{
    // A saved setting is evidence of intent only. It cannot establish the current swap-chain format.
    public static SourceStatus InspectConfig(IEnumerable<string> lines){
        var found=new HashSet<bool>();
        foreach(var raw in lines.Take(20000)){
            var pair=raw.Trim().TrimEnd(',').Split(new[]{'=',':'},2);if(pair.Length!=2)continue;
            var key=pair[0].Trim().Trim('"').ToLowerInvariant();
            if(key is not ("busehdrdisplayoutput" or "hdrenabled" or "enablehdr" or "usehdr" or "r.hdr.enablehdroutput"))continue;
            string value=pair[1].Trim().Trim('"').ToLowerInvariant();
            if(value is "true" or "1")found.Add(true);else if(value is "false" or "0")found.Add(false);
        }
        return found.Count==1?(found.Single()?SourceStatus.ProbableHdr:SourceStatus.ProbableSdr):SourceStatus.Unknown;
    }
    public static bool RequestsWindowsHdr(GameProfile? profile,bool syncWindows)=>profile!=null&&
        (profile.WindowsHdrOnLaunch??(syncWindows&&profile.AutoActivate&&profile.ConversionAllowed&&profile.Mode!=ConversionMode.Disabled&&
            (ConfirmedHdr(Classify(profile))||profile.Mode==ConversionMode.NativeHdrPassthrough||ToneMapping.ShouldConvert(profile.Mode,Classify(profile)))));
    public static SourceStatus Classify(GameProfile? p)=>p?.Source??SourceStatus.Unknown;
    public static bool ConfirmedHdr(SourceStatus status)=>status is SourceStatus.ConfirmedNativeHdr or SourceStatus.WindowsAutoHdr or SourceStatus.NvidiaRtxHdr or SourceStatus.OtherHdr;
    public static bool IsHdr(SourceStatus status)=>ConfirmedHdr(status)||status==SourceStatus.ProbableHdr;
    public static ProcessingPath Resolve(GameProfile? profile,bool manual=false){
        var status=Classify(profile);
        var mode=profile?.Mode??ConversionMode.Automatic;
        if(profile?.ConversionAllowed==false||mode is ConversionMode.Disabled or ConversionMode.NativeHdrPassthrough)return ProcessingPath.Bypass;
        if(ConfirmedHdr(status)&&mode is ConversionMode.Automatic or ConversionMode.NativeHdrCorrection)
            return profile!.Tone.Correction&&profile.Tone.Strength>0?ProcessingPath.CorrectHdr:ProcessingPath.Bypass;
        if(ToneMapping.ShouldConvert(mode,status)||manual&&mode==ConversionMode.Automatic&&!IsHdr(status))
            return ProcessingPath.ReconstructSdr;
        return ProcessingPath.Bypass;
    }
    public static bool IsWallpaper(string path){
        var name=Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return name is "wallpaper32" or "wallpaper64" or "wallpaperui" or "wallpaperservice32" or "wallpaperservice64"
            or "webwallpaper32" or "webwallpaper64" or "edgewallpaper32" or "edgewallpaper64"
            ||path.Replace('\\','/').Contains("/wallpaper_engine/",StringComparison.OrdinalIgnoreCase);
    }
    public static bool SystemUtility(string name)=>ProfilePolicy.IsWallpaper(name)||new[]{"ApplicationFrameHost","RtkUWP","RtkAudUService64","RealtekAudioControl","RtkAudioConsole"}.Contains(name,StringComparer.OrdinalIgnoreCase);
    public static bool Eligible(string name)=>!SystemUtility(name)&&!IsMediaProcess(name)&&!new[]{"ApplicationFrameHost","SystemSettings","explorer","SearchHost","ShellExperienceHost","Taskmgr","TextInputHost","StartMenuExperienceHost","SecurityHealthSystray","cmd","powershell","pwsh","WindowsTerminal","steam","EpicGamesLauncher","Discord","Code","notepad","msedgewebview2","Codex"}.Contains(name,StringComparer.OrdinalIgnoreCase)&&!new[]{"launcher","anticheat","unins","crashhandler","crashreport","helper","setup","installer","updater"}.Any(t=>name.Contains(t,StringComparison.OrdinalIgnoreCase));
    public static bool Matches(GameProfile profile,string executable,string processName)=>new[]{profile.Executable}.Concat(profile.AlternateExecutables).Any(target=>
        Path.IsPathRooted(target)?target.Equals(executable,StringComparison.OrdinalIgnoreCase):Path.GetFileNameWithoutExtension(target).Equals(processName,StringComparison.OrdinalIgnoreCase));
    public static GameProfile? Select(IEnumerable<GameProfile> profiles,string executable,string processName)=>ProfilePolicy.IsWallpaper(executable)||ProfilePolicy.IsWallpaper(processName)?null:profiles.Where(p=>!ProfilePolicy.IsWallpaper(p.Executable)&&Matches(p,executable,processName))
        // An explicit exclusion or passthrough wins over duplicate force profiles.
        .OrderBy(p=>!p.ConversionAllowed?-1:p.Mode switch{ConversionMode.Disabled=>0,ConversionMode.NativeHdrPassthrough=>1,_ when IsHdr(p.Source)=>2,_=>3})
        .ThenBy(p=>Path.IsPathRooted(p.Executable)?0:1).FirstOrDefault();
    public static bool IsMediaProcess(string name)=>new[]{"brave","chrome","msedge","firefox","opera","vivaldi","vlc","mpv","mpvnet","mpv.net","potplayer","potplayermini","potplayermini64","wmplayer","mplayerc","mpc-hc","mpc-hc64","mpc-be","mpc-be64","Microsoft.Media.Player"}.Contains(name,StringComparer.OrdinalIgnoreCase);
}
