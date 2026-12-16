using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using LumaForge.Core;
using Brush=System.Windows.Media.Brush;
using Brushes=System.Windows.Media.Brushes;

namespace LumaForge.App;

// Never infer permission from the absence of an anti-cheat process. Look only at
// game identity, installation metadata and the game's own display preferences.
internal sealed class GameInspector {
    readonly Dictionary<string,(long Checked,GameEvidence Evidence)> cache=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,(DateTime Modified,long Size,string Digest)> hashes=new(StringComparer.OrdinalIgnoreCase);
    public GameEvidence Check(string path,bool refresh=false){
        if(!refresh&&cache.TryGetValue(path,out var last)&&Environment.TickCount64-last.Checked<2000)return last.Evidence;
        GameEvidence result;
        try{result=Inspect(path);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException){
            result=new(IntegrationStatus.Unknown,SourceUnavailable:true);
        }
        cache[path]=(Environment.TickCount64,result);
        return result;
    }
    GameEvidence Inspect(string path){
        bool restricted=GameCompatibility.ProtectedTitle(path);
        bool cp=Path.GetFileName(path).Equals("Cyberpunk2077.exe",StringComparison.OrdinalIgnoreCase);
        var status=restricted?IntegrationStatus.Protected:GameCompatibility.OffersStoryMode(path)?IntegrationStatus.StoryModeChoice:IntegrationStatus.Unknown;
        if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\",StringComparison.Ordinal))
            return new(status,SourceUnavailable:cp);
        string dir=Path.GetDirectoryName(path)!;
        if(status!=IntegrationStatus.StoryModeChoice&&(Directory.Exists(Path.Combine(dir,"EasyAntiCheat"))||Directory.Exists(Path.Combine(dir,"BattlEye"))))
            status=IntegrationStatus.Protected;
        bool reno=Directory.Exists(dir)&&Directory.EnumerateFiles(dir,"renodx*.addon64").Any();
        if(!cp)return new(status,reno);
        var settings=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CD Projekt Red","Cyberpunk 2077","UserSettings.json");
        using var json=JsonDocument.Parse(File.ReadAllBytes(settings));
        var output=GameCompatibility.CyberpunkHdr(json.RootElement);
        bool hdr=output is GameOutput.Pq or GameOutput.ScRgb;
        if(status==IntegrationStatus.Protected||reno)return new(status,reno,hdr,output==GameOutput.Unknown);
        var file=new FileInfo(path);
        if(!file.Exists)return new(IntegrationStatus.UnverifiedBuild,HdrConfigured:hdr,SourceUnavailable:true);
        if(!hashes.TryGetValue(path,out var saved)||saved.Modified!=file.LastWriteTimeUtc||saved.Size!=file.Length){
            using var stream=file.OpenRead();
            saved=(file.LastWriteTimeUtc,file.Length,Convert.ToHexString(SHA256.HashData(stream)));
            hashes[path]=saved;
        }
        bool match=saved.Digest==GameCompatibility.CyberpunkBuild;
        status=match?IntegrationStatus.MissingAddon:IntegrationStatus.UnverifiedBuild;
        string dxgi=Path.Combine(dir,"dxgi.dll");
        if(match&&File.Exists(Path.Combine(dir,"AnyHDR.Cyberpunk.addon64"))&&File.Exists(dxgi)){
            var host=System.Diagnostics.FileVersionInfo.GetVersionInfo(dxgi);
            if(host.ProductName=="ReShade"&&host.FileVersion=="6.8.0.2155")status=IntegrationStatus.Ready;
        }
        return new(status,reno,hdr,output==GameOutput.Unknown,saved.Digest,output==GameOutput.Pq);
    }
}

public partial class MainWindow {
    readonly GameInspector inspector=new();
    GameEvidence ProfileEvidence(GameProfile p,bool refresh=false)=>inspector.Check(
        Profiles.SelectedItem is Choice {App:{} a} row&&ReferenceEquals(row.Profile,p)?a.Path:p.Executable,refresh);

    static readonly Brush Caution=new SolidColorBrush(System.Windows.Media.Color.FromRgb(255,195,119));
    void ContinueStoryHdr(object sender,RoutedEventArgs args){
        if(SelectedProfile is not {} p||!ReferenceEquals(StoryHdr.Tag,p))return;
        try{
            var info=ProfileEvidence(p,true);
            if(info.Status!=IntegrationStatus.StoryModeChoice||info.ProtectHdr||!GameCompatibility.OffersStoryMode(p.Executable)){
                RefreshEngineCard();Status.Text=info.Reason;return;
            }
            if(!p.ConversionAllowed||p.Mode==ConversionMode.Disabled){
                Status.Text="Enable conversion for this profile first.";return;
            }
            if(StorySource.SelectedIndex is not (1 or 2)){Status.Text="Select SDR or native HDR to continue.";return;}
            bool native=StorySource.SelectedIndex==2;
            if(ReferenceEquals(activeProfile,p)){BlockSession();Stop();}
            p.WindowsHdrOnLaunch??=ProfilePolicy.RequestsWindowsHdr(p,Preferences.SyncWindows);
            p.AdvancedHdrBuild=null;
            p.AutoActivate=false;
            p.Source=native?SourceStatus.ConfirmedNativeHdr:SourceStatus.ConfirmedSdr;
            p.Mode=native?ConversionMode.NativeHdrCorrection:ConversionMode.ForceSdrToHdr;
            p.SavedTone??=p.Tone;
            p.Tone=native?ModeTone(p.Mode,p.Tone):TonePresets.Reference;
            Save();
            StoryHdr.IsExpanded=false;
            RefreshProfileList();SelectProfile(p);RefreshEngineCard();RefreshEngineSummary();
            Status.Text="Story Mode profile saved. Start external processing with HDR in Game conversion.";
        }catch(Exception ex){Report(ex);}
    }
    GameProfile? pendingAdvanced;
    string? pendingExecutable;
    void RefreshEngineCard(){
        var p=SelectedProfile;
        var info=p==null?default:ProfileEvidence(p);
        bool story=info.Status==IntegrationStatus.StoryModeChoice&&!info.ProtectHdr&&p!=null&&GameCompatibility.OffersStoryMode(p.Executable);
        if(!story||!ReferenceEquals(StoryHdr.Tag,p)){
            StoryHdr.IsExpanded=false;StorySource.SelectedIndex=0;
            StoryHdr.Tag=story?p:null;
        }
        StoryHdr.Visibility=story?Visibility.Visible:Visibility.Collapsed;
        if(!ReferenceEquals(pendingAdvanced,p)||p?.Executable!=pendingExecutable)pendingAdvanced=null;
        AdvancedWarning.Visibility=pendingAdvanced!=null?Visibility.Visible:Visibility.Collapsed;
        bool requested=p!=null&&(p.PreferAdvancedHdr||p.AdvancedHdrBuild!=null);
        bool permitted=info.CanRequest(p);
        AdvancedEngine.IsEnabled=p!=null&&pendingAdvanced==null;
        AdvancedEngine.IsChecked=requested;
        EngineReason.Foreground=info.Status==IntegrationStatus.Protected?Brushes.Salmon:
            info.ProtectHdr||requested&&!permitted?Caution:Brushes.LightSteelBlue;
        EngineTitle.Text=p==null?"Rendering off":p.Mode==ConversionMode.Disabled||!p.ConversionAllowed?"Conversion disabled":
            info.Requested(p)?"Advanced HDR · requested":info.Capture(p)==ProcessingPath.Bypass?"Original game · passthrough":
            info.Capture(p)==ProcessingPath.CorrectHdr?"Native HDR correction":"Universal HDR · external capture";
        string reason=info.CanEnable&&!permitted?"Check the profile’s conversion mode and disable other HDR enhancements before using the add-on.":info.Reason;
        EngineReason.Text=p==null?"Select a saved game to check compatibility.":
            (requested&&!info.Requested(p)?"Preference saved. Advanced HDR is inactive. ":"")+reason;
    }
    void RefreshEngineSummary(){
        var app=RunningApps.SelectedItem as RunningApp;
        EngineSummary.Foreground=Brushes.LightSteelBlue;
        if(patternMode){EngineSummary.Text="Calibration patterns";return;}
        if(app==null){EngineSummary.Text="Select a running game to check compatibility.";return;}
        var p=ProfileFor(app);
        var info=inspector.Check(app.Path);
        string route=engine!=null&&targetWindow==app.Handle?
            (sessionPath==ProcessingPath.CorrectHdr?"HDR correction":"Universal HDR")+(engine.HasFreshFrame?" active":" · waiting for frames"):
            info.Requested(p)?(advancedSession.Pid!=app.Pid?"Advanced HDR · idle":
                p!.Tone.Comparison!=Comparison.FullHdr?"Original game · Advanced HDR suspended":
                advancedSession.Active(app.Pid)?"Advanced HDR active":"Advanced HDR · waiting for game"):
            info.Capture(p,true) switch {
                ProcessingPath.Bypass=>"Passthrough",
                ProcessingPath.CorrectHdr=>"HDR correction · idle",
                _=>"Universal HDR · idle"
            };
        bool fallback=p?.PreferAdvancedHdr==true&&!info.Requested(p);
        EngineSummary.Text=$"{p?.Name??app.ProcessName} · {route}"+(fallback?" · Advanced HDR inactive":"")+
            (fallback||info.Status is IntegrationStatus.Protected or IntegrationStatus.StoryModeChoice||info.ExternalHdr||info.SourceUnavailable?"\n"+info.Reason:"");
        EngineSummary.Foreground=info.Status==IntegrationStatus.Protected?Brushes.Salmon:Brushes.LightSteelBlue;
    }
    void ManageEngine(object sender,RoutedEventArgs args){
        var p=activeProfile??(RunningApps.SelectedItem is RunningApp a?ProfileFor(a):SelectedProfile);
        Pages.SelectedItem=ProfilesPage;
        if(p!=null){
            ProfileSearch.Clear();SelectProfile(p);RefreshEngineCard();EngineTitle.BringIntoView();
        }else Status.Text="Save the running game or add a game to manage its rendering engine.";
    }
    void AdvancedEngineChanged(object sender,RoutedEventArgs args){
        if(initializing||SelectedProfile is not {} p)return;
        if(AdvancedEngine.IsChecked!=true){SetAdvancedPreference(p,false);return;}
        pendingAdvanced=p;
        pendingExecutable=p.Executable;
        var info=ProfileEvidence(p,true);
        AdvancedWarningText.Text=$"Save this preference for {p.Name}? A supported add-on can access in-game scene colour. Unauthorised mods may result in an account ban. "+
            (info.CanRequest(p)?"This game has a compatible renderer.":"Your current processing mode will continue. This option cannot bypass anti-cheat or supply a missing renderer.");
        RefreshEngineCard();
        AdvancedWarning.BringIntoView();
    }
    void CancelAdvanced(object sender,RoutedEventArgs args){
        pendingAdvanced=null;
        RefreshEngineCard();
    }
    void ConfirmAdvanced(object sender,RoutedEventArgs args){
        if(pendingAdvanced is not {} p||!ReferenceEquals(SelectedProfile,p)||pendingExecutable!=p.Executable){
            CancelAdvanced(sender,args);return;
        }
        SetAdvancedPreference(p,true);
    }
    void SetAdvancedPreference(GameProfile p,bool enabled){
        pendingAdvanced=null;
        var previous=(p.PreferAdvancedHdr,p.AdvancedHdrBuild);
        try{
            var info=ProfileEvidence(p,true);
            bool before=info.Requested(p);
            p.PreferAdvancedHdr=enabled;
            p.AdvancedHdrBuild=enabled&&info.Build==GameCompatibility.CyberpunkBuild?info.Build:null;
            Save();
            if(ReferenceEquals(activeProfile,p)&&(before!=info.Requested(p)||!enabled&&advancedSession.Pid!=0))Stop();
            if(!smokeMode)_=Tick();
        }catch(Exception ex){(p.PreferAdvancedHdr,p.AdvancedHdrBuild)=previous;Report(ex);}
        finally{RefreshEngineCard();RefreshEngineSummary();}
    }
}
