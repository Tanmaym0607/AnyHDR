using System.Text.Json;
namespace LumaForge.Core;
public sealed record GameProfile
{
    public string Name {get;set;}="New game";
    public string Executable {get;set;}="";
    public string Launcher {get;set;}="";
    public List<string> AlternateExecutables {get;set;}=[];
    public ConversionMode Mode {get;set;}=ConversionMode.ForceSdrToHdr;
    public SourceStatus Source {get;set;}
    public ToneSettings? SavedTone {get;set;}
    public DateTimeOffset LastUsed {get;set;}
    public bool ConversionAllowed {get;set;}=true;
    public bool PreferAdvancedHdr {get;set;}
    // Explicit permission for one verified game build. Never inherited by a preset.
    public string? AdvancedHdrBuild {get;set;}
    public bool? WindowsHdrOnLaunch {get;set;}
    public bool AutoActivate {get;set;}=true;
    public ToneSettings Tone {get;set;}=TonePresets.Natural;
    public override string ToString()=>Name;
}
public sealed record DisplayTarget(bool UseReported=false,double Peak=0,bool PreferHdr10=false,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]bool AdaptiveShadows=false,
    ColorMethod Method=ColorMethod.Fixed,int BlackRestoration=30,SdrGamut SdrColors=SdrGamut.Automatic){
    public double Limit(bool hdrActive,double reported,double fullFrame){
        if(Peak>0)return Peak;
        return UseReported&&hdrActive&&reported is >=200 and <=10000&&fullFrame>=0&&fullFrame<=reported?reported:0;
    }
}
public enum DesktopMode { Preset, Custom, Adaptive }
public sealed record DesktopCurves(DesktopMode Mode=DesktopMode.Preset, double Custom=2.2,
    double Desktop=2.2, double Video=2.2, double App=2.2, int VideoHoldSeconds=5)
{
    public double Select(double preset,bool playing,bool onDesktop)=>Mode switch{
        DesktopMode.Custom=>Custom,
        DesktopMode.Adaptive=>playing?Video:onDesktop?Desktop:App,
        _=>preset
    };
}
public sealed class Settings
{
    public Dictionary<string,ToneSettings> CustomLooks {get;set;}=new();
    public HashSet<string> HiddenLooks {get;set;}=[];
    public string SelectedGame {get;set;}="";
    public string MenuKey {get;set;}="Home";
    public HashSet<string> DisabledDesktopDisplays {get;set;}=[];
    public bool SyncWindows {get;set;}
    public bool ShowHdrPopups {get;set;}=true;
    public bool ExternalCapture {get;set;}
    public bool OverlayCompatibility {get;set;}
    public bool DesktopCaptureOnly {get;set;}
    public string EmergencyKey {get;set;}="Ctrl+Alt+F11";
    public string CycleKey {get;set;}="Ctrl+Alt+K";
    public string ToggleKey {get;set;}="Ctrl+Alt+H";
    public bool ProtectUnknownVideo {get;set;}=true;
    public bool ProbeYouTube {get;set;}
    public bool VideoMarkers {get;set;}
    public bool SeparateGameColor {get;set;}
    public bool RtxConfigured {get;set;}
    public bool SuspendGammaForRtxVideo {get;set;}=true;
    public bool NativeBattery {get;set;}=true;
    public bool DisableHdrOnBattery {get;set;}
    public bool AutomaticUpdates {get;set;}=true;
    public bool RestoreHdrOnAc {get;set;}=true;
    public bool PauseConversionOnBattery {get;set;}
    public bool DisableHdrInSaver {get;set;}
    public bool BackgroundVideo {get;set;}=true;
    public BrowserMode? LocalVideo {get;set;}
    public BrowserMode GlobalVideo {get;set;}=BrowserMode.UseGlobalSettings;
    public int Version {get;set;}=1;
    public bool StartMinimized {get;set;}
    public bool MinimizeToTray {get;set;}=true;
    public bool CloseToTray {get;set;}
    public bool AutomaticManagement {get;set;}=true;
    public bool CustomConversionEnabled {get;set;}=true;
    public bool HdrOnStartup {get;set;}
    public bool StartupRequested {get;set;}
    public int VideoActivationSeconds {get;set;}
    public int ActivationSeconds {get;set;}
    public bool BrowserAlwaysHdr {get;set;}
    public bool YouTubeCompanion {get;set;}
    public bool BrowserPlaybackHdr {get;set;}
    public int GameReturnSeconds {get;set;}=10;
    public int DeactivationSeconds {get;set;}=10;
    public string Display {get;set;}="";
    public Dictionary<string,DisplayTarget> DisplayTargets {get;set;}=[];
    public Dictionary<string,double> DesktopGamma {get;set;}=new();
    public Dictionary<string,DesktopCurves> GammaProfiles {get;set;}=new();
    public List<GameProfile> Profiles {get;set;}=[];
    public ToneSettings Tone {get;set;}=TonePresets.Natural;
    public static int ReturnDelay(int seconds)=>seconds switch{-1=>-1,<=0=>0,<=10=>10,<=30=>30,_=>60};
    public void Validate(){
        if(Version!=1)throw new InvalidDataException("Unsupported settings version");
        if(Tone==null||!Enum.IsDefined(GlobalVideo)||string.IsNullOrWhiteSpace(EmergencyKey)||string.IsNullOrWhiteSpace(ToggleKey))throw new InvalidDataException("Invalid preferences");
        Tone.Validate();
        foreach(var curves in GammaProfiles.Values)
            if(!Enum.IsDefined(curves.Mode)||!double.IsFinite(curves.Custom)||curves.Custom is <1 or >6||
                new[]{curves.Desktop,curves.Video,curves.App}
                .Any(g=>!double.IsFinite(g)||g!=0&&(g<1||g>6)))throw new InvalidDataException("Invalid desktop curves");
        foreach(var look in CustomLooks.Values)look.Validate();
        foreach(var game in Profiles??[]){
            if(game?.Mode!=ConversionMode.Automatic)continue;
            game.Mode=ProfilePolicy.IsHdr(game.Source)
                ? ProfilePolicy.ConfirmedHdr(game.Source)&&game.Tone.Correction ? ConversionMode.NativeHdrCorrection : ConversionMode.NativeHdrPassthrough
                : ConversionMode.ForceSdrToHdr;
        }
        if(DisplayTargets==null||DisplayTargets.Values.Any(v=>v==null||!double.IsFinite(v.Peak)||v.Peak!=0&&v.Peak is <100 or >10000))
            throw new InvalidDataException("Invalid display calibration");
        foreach(var (key,v) in DisplayTargets.ToArray()){
            if(!Enum.IsDefined(v.SdrColors)||v.AdaptiveShadows||!Enum.IsDefined(v.Method)||v.BlackRestoration is <0 or >100)
                DisplayTargets[key]=v with{SdrColors=Enum.IsDefined(v.SdrColors)?v.SdrColors:SdrGamut.Automatic,AdaptiveShadows=false,Method=v.AdaptiveShadows?ColorMethod.Adaptive:
                    Enum.IsDefined(v.Method)?v.Method:ColorMethod.Fixed,BlackRestoration=Math.Clamp(v.BlackRestoration,0,100)};
        }
        foreach(var profile in Profiles??[])profile?.SavedTone?.Validate();
        if(DisabledDesktopDisplays==null||Profiles==null||DesktopGamma==null)throw new InvalidDataException("Missing settings collections");
        foreach(var p in Profiles){if(p?.Tone==null||!Enum.IsDefined(p.Source))throw new InvalidDataException("Invalid profile");p.Tone.Validate();p.SavedTone?.Validate();if(!Enum.IsDefined(p.Mode)||string.IsNullOrWhiteSpace(p.Executable)||p.AlternateExecutables==null||p.AlternateExecutables.Any(string.IsNullOrWhiteSpace))throw new InvalidDataException("Invalid game profile");}
        foreach(double g in DesktopGamma.Values)if(!double.IsFinite(g)||g is not (0 or -1)&&(g<1||g>6))throw new InvalidDataException("Invalid desktop gamma");
        if(!SeparateGameColor){
            foreach(var (id,target) in DisplayTargets){
                if(target.Method==ColorMethod.Fixed)continue;
                DesktopGamma[id]=0;
                if(DisabledDesktopDisplays.Contains(id))DisplayTargets[id]=target with{Method=ColorMethod.Fixed};
            }
            SeparateGameColor=true;
        }
        foreach(string id in DesktopGamma.Where(x=>x.Value==-1).Select(x=>x.Key).ToArray())DesktopGamma[id]=0;
        GameReturnSeconds=ReturnDelay(GameReturnSeconds);
        DeactivationSeconds=ReturnDelay(DeactivationSeconds);
        ActivationSeconds=Math.Clamp(ActivationSeconds,0,30);VideoActivationSeconds=Math.Clamp(VideoActivationSeconds,0,30);
    }
}
public static class SettingsStore
{
    public static readonly JsonSerializerOptions Json=new(){WriteIndented=true};
    public static Settings Read(string path){var result=JsonSerializer.Deserialize<Settings>(File.ReadAllText(path))??throw new InvalidDataException("Empty settings");result.Validate();return result;}
    public static void Write(string path,Settings settings){settings.Validate();Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);string tmp=path+".tmp";File.WriteAllText(tmp,JsonSerializer.Serialize(settings,Json));if(File.Exists(path))File.Copy(path,path+".bak",true);File.Move(tmp,path,true);}
}
// Pure ownership/debounce policy; the platform performs and acknowledges actual transitions.
public sealed class HdrRequests
{
    readonly HashSet<string> owners=[];
    DateTimeOffset? gameEnded,videoEnded;
    static bool Game(string owner)=>owner is "conversion" or "game-launch" or "launcher-handoff";
    public void Set(string owner,bool wanted,DateTimeOffset now){
        if(owner is "timed-override" or "youtube-probe"){if(wanted)owners.Add(owner);else owners.Remove(owner);return;}
        bool game=Game(owner);
        ref var ended=ref (game?ref gameEnded:ref videoEnded);
        if(wanted){owners.Add(owner);ended=null;}
        else if(owners.Remove(owner)&&!owners.Any(x=>x is not ("timed-override" or "youtube-probe")&&Game(x)==game))ended=now;
    }
    public void ClearHolds(){gameEnded=videoEnded=null;}
    public void Clear(){owners.Clear();ClearHolds();}
    public bool WantsHdr(DateTimeOffset now,int gameSeconds,int videoSeconds){
        if(gameSeconds>=0&&gameEnded is {} g&&now-g>=TimeSpan.FromSeconds(gameSeconds))gameEnded=null;
        if(videoSeconds>=0&&videoEnded is {} v&&now-v>=TimeSpan.FromSeconds(videoSeconds))videoEnded=null;
        return owners.Count>0||gameEnded!=null||videoEnded!=null;
    }
    public string[] Owners=>owners.Order().ToArray();
}
