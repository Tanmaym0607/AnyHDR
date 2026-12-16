using System.Numerics;
using LumaForge.Core;
int assertions=0;
Check(System.Text.Json.JsonSerializer.Deserialize<Settings>("{}")!.AutomaticUpdates,"updates default on for old settings");
{
    var p = new PowerPolicy();
    var s = new Settings();
    var dc = new VideoPower(false,false,52,true);
    var acPower = dc with { OnAc=true };
    Check(!PowerPolicy.Pauses(s,dc) && s.RestoreHdrOnAc,"power defaults");
    s.PauseConversionOnBattery=true;
    Check(PowerPolicy.Pauses(s,dc)&&!PowerPolicy.Blocks(s,dc)&&!PowerPolicy.Pauses(s,acPower),"independent conversion pause");
    s.DisableHdrOnBattery=true;
    Check(p.Observe(s,dc,true,false)==PowerAction.Disable,"battery shutdown");
    Check(p.Observe(s,dc,false,false)==PowerAction.None,"no repeated shutdown");
    Check(p.Observe(s,acPower,false,false)==PowerAction.Restore,"restore prior HDR");
    Check(p.Observe(s,dc,false,false)==PowerAction.None&&p.Observe(s,acPower,false,false)==PowerAction.None,"respect Windows shutdown");
    Check(p.Observe(s,dc,true,true)==PowerAction.Disable&&p.Observe(s,acPower,false,false)==PowerAction.None,"no stale owner");
    s.DisableHdrInSaver=true;
    var saving=acPower with { Saver=true };
    Check(p.Observe(s,dc,true,false)==PowerAction.Disable&&p.Observe(s,saving,false,false)==PowerAction.None,"overlapping saver");
    s.RestoreHdrOnAc=false;
    Check(p.Observe(s,acPower,false,false)==PowerAction.None,"restore opt out");
    Check(p.Observe(s,saving,true,false)==PowerAction.Disable&&p.Observe(s,saving,true,false)==PowerAction.None,"respect external HDR on");
}
var srgbPanel=DisplayGamut.FromXy(new(.64f,.33f),new(.3f,.6f),new(.15f,.06f),new(.3127f,.329f));
Check(Vector3.Distance(srgbPanel.Red,Vector3.UnitX)<.0001&&Vector3.Distance(srgbPanel.Green,Vector3.UnitY)<.0001&&Vector3.Distance(srgbPanel.Blue,Vector3.UnitZ)<.0001,"sRGB display basis");
var widePanel=DisplayGamut.FromXy(new(.708f,.292f),new(.170f,.797f),new(.131f,.046f),new(.3127f,.329f));
Check(Vector3.Distance(widePanel.Red,new(.6274f,.3293f,.0433f))<.0001,"BT.2020 display basis");
Check(DisplayGamut.FromXy(default,default,default,default)==default,"reject missing primaries");
Check(new DisplayTarget(true).Limit(false,800,400)==0,"ignore SDR panel metadata");
Check(new DisplayTarget(true).Limit(true,800,400)==800,"HDR metadata");
Check(new DisplayTarget(true).Limit(true,800,900)==0,"inconsistent luminance fallback");
Check(new DisplayTarget(true,650).Limit(true,800,400)==650,"prefer measured override");
foreach(var source in Enum.GetValues<SourceStatus>()){
    var profile=new GameProfile{Source=source,Mode=ConversionMode.NativeHdrCorrection,Tone=new(){Correction=true}};
    Check((ProfilePolicy.Resolve(profile)==ProcessingPath.CorrectHdr)==ProfilePolicy.ConfirmedHdr(source),"HDR correction requires confirmed input");
    Check(ProfilePolicy.Resolve(profile with{Mode=ConversionMode.NativeHdrPassthrough},true)==ProcessingPath.Bypass,"passthrough never captures");
    if(ProfilePolicy.IsHdr(source))Check(!ToneMapping.ShouldConvert(ConversionMode.ForceSdrToHdr,source),"HDR override blocks expansion");
}
Near(HdrColor.Pq(100),.50807842,1e-7,"ST2084 100 nits");
Near(HdrColor.Pq(1000),.7518271,1e-7,"ST2084 1000 nits");
var wide=new Vector3(-.3f,3,1);
var skin=new Vector3(.56f,.32f,.2f);
var neutralGrade=new ToneSettings{Correction=true,PaperWhite=200,HdrReference=200,GamutExpansion=1};
Check(Vector3.Distance(HdrColor.Native(skin,neutralGrade),skin)<.00001,"moderate skin-like patch retains ratios");
var saturated=new Vector3(1,.03f,.06f);
var expanded=HdrColor.Native(saturated,neutralGrade);
Near(Vector3.Dot(expanded,HdrColor.Y),Vector3.Dot(saturated,HdrColor.Y),.00001,"gamut expansion conserves luminance");
var axis=Vector3.One*Vector3.Dot(saturated,HdrColor.Y);
Check(Vector3.Cross(expanded-axis,saturated-axis).Length()<.00001,"neutral-axis hue direction");
Check(HdrColor.Native(Vector3.Zero,neutralGrade with{FloorNits=1})==Vector3.Zero,"exact native black");
Check(HdrColor.Native(new(.0001f),neutralGrade with{FloorNits=.1}).X is >0 and <.0001f,"positive near-black toe");
var graded=new ToneSettings{Contrast=1.5,Intensity=0,Expansion=1,Shadow=.5};
Near(ToneMapping.Luminance(.4,graded),.4*graded.PaperWhite,.00001,"HDR intensity zero returns diffuse response");
Check(Vector3.Distance(ToneMapping.Map(saturated,graded),ToneMapping.Map(saturated,graded with{Correction=true,Strength=.000001}))<.0001,"continuous grade strength");
Check(HdrColor.Native(wide,new())==wide&&ToneMapping.Map(wide,new(){Comparison=Comparison.Original},true,200)==wide,"signed scRGB identity");
foreach(var preset in TonePresets.Choices.Values){
    double lastHdr=-1,lastSdr=-1;
    var grade=preset with{Correction=true,FloorNits=.05};
    for(int i=0;i<=1000;i++){
        double hdr=HdrColor.Native(new Vector3(i*.125f),grade).X*80;
        double sdr=ToneMapping.Map(new Vector3(i*.001f),grade).X*80;
        Check(hdr>=lastHdr-.001&&hdr<=grade.PeakNits+.001&&sdr>=lastSdr-.001&&sdr<=grade.PeakNits+.001,"graded neutral ramp");
        lastHdr=hdr;lastSdr=sdr;
    }
}
void Check(bool condition,string name){assertions++;if(!condition)throw new Exception(name);}
void Near(double a,double b,double tolerance,string name)=>Check(Math.Abs(a-b)<=tolerance,$"{name}: {a} != {b}");
Near(ToneMapping.Decode(.04045),.00313080495356,1e-12,"sRGB breakpoint");
Near(ToneMapping.Decode(.5),.214041140482,1e-12,"sRGB reference midpoint");
for(int step=0;step<=24;step++){
    double g=1.8+step*.05;
    var s=new ToneSettings{Gamma=g,Expansion=1};
    for(int i=0;i<=1000;i++){
        double e=i/1000.0;
        Near(ToneMapping.Response(e,g),Math.Pow(e,g),1e-12,"power law");
        Near(ToneMapping.LinearResponse(ToneMapping.Decode(e),g),ToneMapping.Response(e,g),1e-7,"linear vs encoded");
    }
    Near(ToneMapping.Map(Vector3.Zero,s).X,0,1e-8,"OLED black");
    Near(ToneMapping.Map(Vector3.One,s).X*80,1000,.001,"gamma-independent peak");
}
foreach(double g in ToneMapping.Presets){
    var s=new ToneSettings{Gamma=g,Expansion=1};double prior=-1;
    for(int i=0;i<=1000;i++){double y=ToneMapping.Map(new Vector3(i/1000f),s).X;Check(y>=prior-1e-6,"monotonic neutral ramp");prior=y;}
}
foreach(double contrast in new[]{.5,1,2})foreach(double shadow in new[]{.5,1,2})foreach(double mid in new[]{.5,1,2})foreach(double roll in new[]{.5,1,3}){
    var s=new ToneSettings{Contrast=contrast,Shadow=shadow,Midtone=mid,RollOff=roll};double last=0;
    for(int i=0;i<=1000;i++){double y=ToneMapping.Luminance(i/1000.0,s);Check(double.IsFinite(y)&&y>=last-1e-8&&y<=1000.00001,"parameter sweep monotonicity");last=y;}
}
Check(ToneMapping.Response(.5,2.8)<ToneMapping.Response(.5,2.6),"higher gamma darkens midpoint");
var originalColor=new Vector3(.2f,.7f,.9f);
Check(ToneMapping.Map(originalColor,new(){Comparison=Comparison.Original,Saturation=2})==ToneMapping.Map(originalColor,new(){Comparison=Comparison.Original,Saturation=1}),"original comparison bypasses saturation");
foreach(var rgb in new[]{new Vector3(1,0,0),new Vector3(0,1,0),new Vector3(0,0,1),new Vector3(1,1,0),new Vector3(.02f,.4f,.9f)}){
    var mapped=ToneMapping.Map(rgb,new ToneSettings{Saturation=2});Check(mapped.X>=0&&mapped.Y>=0&&mapped.Z>=0&&mapped.X<=12.5&&mapped.Y<=12.5&&mapped.Z<=12.5,"gamut bound");
}
foreach(var m in new[]{ConversionMode.Disabled,ConversionMode.NativeHdrPassthrough})foreach(var status in Enum.GetValues<SourceStatus>())Check(!ToneMapping.ShouldConvert(m,status),"excluded/native bypass");
Check(!ToneMapping.ShouldConvert(ConversionMode.Automatic,SourceStatus.Unknown),"unknown conservatively bypassed");
Check(ToneMapping.ShouldConvert(ConversionMode.Automatic,SourceStatus.ConfirmedSdr),"known SDR auto");
var forced=new GameProfile{Executable="Game.exe",Mode=ConversionMode.ForceSdrToHdr};
var excluded=new GameProfile{Executable="Game.exe",Mode=ConversionMode.Disabled};
Check(ProfilePolicy.Select([forced,excluded],@"C:\Games\Game.exe","Game")==excluded,"exclusion wins duplicate force profile");
var alternate=new GameProfile{Executable="GameDX11.exe",AlternateExecutables=["GameDX12.exe"]};
Check(ProfilePolicy.Matches(alternate,@"C:\Games\GameDX12.exe","GameDX12"),"grouped executable variant");
Check(ProfilePolicy.IsMediaProcess("brave")&&!ProfilePolicy.IsMediaProcess("RobloxPlayerBeta"),"native browser preservation");
var launchProfile=new GameProfile{AutoActivate=false,ConversionAllowed=false,WindowsHdrOnLaunch=true};
Check(ProfilePolicy.RequestsWindowsHdr(launchProfile,false),"display HDR request is independent of conversion");
launchProfile=launchProfile with{AutoActivate=true,ConversionAllowed=true,Mode=ConversionMode.ForceSdrToHdr,WindowsHdrOnLaunch=false};
Check(!ProfilePolicy.RequestsWindowsHdr(launchProfile,true),"explicit opt-out overrides legacy sync");
Check(ProfilePolicy.RequestsWindowsHdr(launchProfile with{WindowsHdrOnLaunch=null},true),"legacy sync continues to work");
Check(!ProfilePolicy.RequestsWindowsHdr(launchProfile with{WindowsHdrOnLaunch=null,Mode=ConversionMode.Automatic},true),"legacy unknown source does not activate HDR");
var playbackPolicy=new Settings{GlobalVideo=BrowserMode.Playback};
BrowserPolicy.Migrate(playbackPolicy);
Check(playbackPolicy.GlobalVideo==BrowserMode.Smart&&playbackPolicy.LocalVideo==BrowserMode.Smart,"legacy playback migrates to Smart");
var acVideo=new VideoPower(true,false,100,true);
Check(BrowserPolicy.MediaPlayback(playbackPolicy,"BraveSoftware.Brave",acVideo)==null,"SDR requires RTX confirmation");
playbackPolicy.RtxConfigured=true;
Check(BrowserPolicy.MediaPlayback(playbackPolicy,"BraveSoftware.Brave",acVideo)=="rtx-eligible","Brave eligible on AC");
Check(BrowserPolicy.LocalFile(playbackPolicy,VideoTransfer.Sdr,acVideo),"Smart local file does not require a second switch");
Check(BrowserPolicy.LocalFile(playbackPolicy,VideoTransfer.Sdr,acVideo,edge:true),"Edge Smart does not require a separate default player confirmation");
Check(BrowserPolicy.LocalFile(playbackPolicy,VideoTransfer.Unknown,acVideo,true,true),"untagged MOV with video track");
Check(!BrowserPolicy.LocalFile(playbackPolicy,VideoTransfer.Unknown,acVideo,true,false),"no unknown audio request");
Check(!BrowserPolicy.LocalFile(playbackPolicy,VideoTransfer.Sdr,acVideo with{OnAc=false},true,true),"Edge RTX blocked on battery");
foreach(var player in new[]{"vlc.exe","mpv.net","PotPlayerMini64.exe","Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic"})
    Check(BrowserPolicy.MediaPlayback(playbackPolicy,player,acVideo)=="local-rtx","Known local player "+player);
Check(BrowserPolicy.MediaPlayback(playbackPolicy,"Unidentified",acVideo)==null,"Unknown player");
playbackPolicy.AutomaticManagement=false;
Check(!BrowserPolicy.LocalFile(playbackPolicy,VideoTransfer.Sdr,acVideo)&&BrowserPolicy.MediaPlayback(playbackPolicy,"brave",acVideo)==null,"Master safety");
playbackPolicy.AutomaticManagement=true;
Check(BrowserPolicy.LocalFile(playbackPolicy,VideoTransfer.Sdr,acVideo),"confirmed local RTX playback");
playbackPolicy.LocalVideo=BrowserMode.HdrOnly;
Check(!BrowserPolicy.LocalFile(playbackPolicy,VideoTransfer.Unknown,acVideo,true,true),"untagged file is not native HDR evidence");
Check(!BrowserPolicy.LocalFile(playbackPolicy,VideoTransfer.Sdr,acVideo)&&BrowserPolicy.LocalFile(playbackPolicy,VideoTransfer.Pq,acVideo),"local mode independent");
Check(BrowserPolicy.MediaPlayback(playbackPolicy,"Brave",acVideo with{Saver=true})==null,"saver blocks enhancement");
playbackPolicy.NativeBattery=false;
Check(!BrowserPolicy.LocalFile(playbackPolicy,VideoTransfer.Hlg,acVideo with{OnAc=false}),"native battery policy");
var batterySettings=new Settings{DisableHdrOnBattery=true,NativeBattery=true};
var batteryPolicy=new PowerPolicy();
Check(!PowerPolicy.Blocks(batterySettings,acVideo with{OnAc=false},true),"native battery exception overrides Windows HDR battery block");
Check(PowerPolicy.Blocks(batterySettings,acVideo with{OnAc=false},false),"battery block remains for non-native HDR");
Check(PowerPolicy.Pauses(batterySettings,acVideo with{OnAc=false}),"battery block still pauses game conversion");
Check(batteryPolicy.Observe(batterySettings,acVideo with{OnAc=false},true,false,true)==PowerAction.None&&!batteryPolicy.Restricted,"native video preserves HDR on battery");
Check(batteryPolicy.Observe(batterySettings,acVideo with{OnAc=false},true,false)==PowerAction.Disable,"battery policy disables HDR without native video");
 batterySettings.NativeBattery=false;
Check(PowerPolicy.Blocks(batterySettings,acVideo with{OnAc=false},true),"native battery opt-out blocks native HDR");
var requests=new HdrRequests();var now=DateTimeOffset.UtcNow;requests.Set("game",true,now);requests.Set("browser",true,now);requests.Set("game",false,now);Check(requests.WantsHdr(now,0,0),"remaining owner");requests.Set("browser",false,now);Check(requests.WantsHdr(now.AddSeconds(9),0,10),"delay hold");Check(!requests.WantsHdr(now.AddSeconds(11),0,10),"delay release");
requests.Set("game-launch",true,now);
requests.Set("native-video",true,now);
requests.Set("game-launch",false,now);
requests.Set("native-video",false,now.AddSeconds(5));
Check(requests.WantsHdr(now.AddSeconds(29),30,0),"game delay survives video exit");
Check(!requests.WantsHdr(now.AddSeconds(30),30,0),"game delay expires exactly");
requests.Set("local-video",true,now);
requests.Set("local-video",false,now);
Check(requests.WantsHdr(now.AddDays(1),0,-1)&&requests.Owners.Length==0,"Never holds without activating");
requests.Set("native-video",true,now);
requests.Set("native-video",false,now.AddSeconds(1));
Check(requests.WantsHdr(now.AddSeconds(10),0,30),"video return delay holds HDR after final video owner ends");
requests.Set("conversion",true,now.AddSeconds(10));
Check(requests.WantsHdr(now.AddSeconds(40),0,30),"game owner keeps HDR after video return delay");
requests.Set("conversion",false,now.AddSeconds(41));
Check(requests.WantsHdr(now.AddSeconds(70),30,0),"game return delay remains after video owner release");
Check(!requests.WantsHdr(now.AddSeconds(71),30,0),"HDR returns after final owner delay expires");
requests.Clear();
Check(!requests.WantsHdr(now,-1,-1),"emergency cancels Never");
string temp=Path.Combine(Path.GetTempPath(),"lumaforge-tests-"+Guid.NewGuid()+".json");
try{var config=new Settings{AutomaticUpdates=false,DesktopGamma=new(){["test"]=2.6,["low"]=1,["high"]=6},GameReturnSeconds=-1,DeactivationSeconds=30,ExternalCapture=true,DesktopCaptureOnly=true,ShowHdrPopups=false,DisplayTargets=new(){["test"]=new(AdaptiveShadows:true)},Profiles=[new(){WindowsHdrOnLaunch=true,AutoActivate=false,Name="Roblox",Executable="RobloxPlayerBeta.exe",Mode=ConversionMode.ForceSdrToHdr,Tone=new(){Gamma=2.8}}]};SettingsStore.Write(temp,config);var read=SettingsStore.Read(temp);Check(!read.AutomaticUpdates,"update opt-out persists");Check(read.DesktopGamma["test"]==0&&read.DesktopGamma["low"]==1&&read.DesktopGamma["high"]==6,"Desktop migration and range");Check(read.ExternalCapture&&read.DesktopCaptureOnly&&!read.ShowHdrPopups&&read.DisplayTargets["test"] is {Method:ColorMethod.Adaptive,BlackRestoration:30,AdaptiveShadows:false},"recording, adaptive shadows and notifications persist");
Check(read.Profiles[0].WindowsHdrOnLaunch==true&&!read.Profiles[0].AutoActivate,"independent game switches survive restart");
Check(read.GameReturnSeconds==-1&&read.DeactivationSeconds==30,"separate return preferences persist");Near(read.Profiles[0].Tone.Gamma,2.8,0,"profile persistence");SettingsStore.Write(temp,read);Check(File.Exists(temp+".bak"),"recoverable settings backup");File.WriteAllText(temp,"{broken");try{SettingsStore.Read(temp);Check(false,"invalid JSON accepted");}catch(System.Text.Json.JsonException){assertions++;}}finally{File.Delete(temp);File.Delete(temp+".bak");}
var natural=TonePresets.Natural;
Near(ToneMapping.Map(Vector3.One,natural).X*80,370,.01,"natural white is restrained");
foreach(var patch in new[]{new Vector3(.45f,.31f,.26f),new Vector3(.76f,.59f,.51f),new Vector3(.1f,.58f,.28f),new Vector3(.7f,.18f,.14f),new Vector3(.04f)}){
    float Reference(float e)=>(float)(e<=.04045?e/12.92:Math.Pow((e+.055)/1.055,2.4))*2;
    var refColor=new Vector3(Reference(patch.X),Reference(patch.Y),Reference(patch.Z));
    Check(Vector3.Distance(refColor,ToneMapping.Map(patch,natural))<.00001f,"natural neutral and colour patches below shoulder");
}
foreach(double bad in new[]{double.NaN,double.PositiveInfinity,-1,3.1}){try{new ToneSettings{Gamma=bad}.Validate();Check(false,"invalid gamma accepted");}catch(ArgumentOutOfRangeException){assertions++;}}
Check(new BrowserSignal(Guid.NewGuid().ToString("N"),"youtube.com",1).IsValid,"browser message accepted");
Check(!new BrowserSignal("invalid","youtube.com",1).IsValid,"browser invalid session");
Check(!new BrowserSignal(Guid.NewGuid().ToString("N"),"evil.example",1).IsValid,"browser site allowlist");
Check(!new BrowserSignal(Guid.NewGuid().ToString("N"),"youtube.com",201).IsValid,"browser payload bound");
byte[] Box(string type,byte[] payload){var bytes=new byte[8+payload.Length];System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes,(uint)bytes.Length);System.Text.Encoding.ASCII.GetBytes(type).CopyTo(bytes,4);payload.CopyTo(bytes,8);return bytes;}
byte[] Video(int transfer){var color=new byte[11];System.Text.Encoding.ASCII.GetBytes("nclx").CopyTo(color,0);System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(color.AsSpan(4),9);System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(color.AsSpan(6),(ushort)transfer);System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(color.AsSpan(8),9);return Box("moov",Box("trak",Box("mdia",Box("minf",Box("stbl",Box("stsd",new byte[8].Concat(Box("hvc1",new byte[78].Concat(Box("colr",color)).ToArray())).ToArray()))))));}
foreach(var (code,expected) in new[]{(16,VideoTransfer.Pq),(18,VideoTransfer.Hlg),(1,VideoTransfer.Sdr),(2,VideoTransfer.Unknown)}){using var file=new MemoryStream(Video(code));Check(VideoMetadata.Read(file)==expected,"explicit video transfer metadata");}
using(var file=new MemoryStream(Video(16)[..^3]))Check(VideoMetadata.Read(file)==VideoTransfer.Unknown,"truncated metadata rejected");
using(var file=new MemoryStream(Box("mdat",Video(16))))Check(VideoMetadata.Read(file)==VideoTransfer.Unknown,"payload bytes are not metadata");
foreach(var track in new[]{"vide","soun"}){
    using var file=new MemoryStream(Box("moov",Box("trak",Box("mdia",Box("hdlr",new byte[8].Concat(System.Text.Encoding.ASCII.GetBytes(track)).ToArray())))));
    Check(VideoMetadata.Read(file,out bool hasTrack)==VideoTransfer.Unknown&&hasTrack==(track=="vide"),"identify track independently of colour metadata");
}
Check(ProfilePolicy.InspectConfig(["bUseHDRDisplayOutput=True"])==SourceStatus.ProbableHdr,"HDR configuration evidence");
Check(ProfilePolicy.InspectConfig(["HDREnabled=0","UseHDR=1"])==SourceStatus.Unknown,"conflicting metadata");
Check(ProfilePolicy.InspectConfig(["HDRSupported=true"])==SourceStatus.Unknown,"capability alone is not evidence");
var prefs=new Settings{GlobalVideo=BrowserMode.HdrOnly,RtxConfigured=true,YouTubeCompanion=true};
var video=new BrowserSignal(Guid.NewGuid().ToString("N"),"youtube.com",1,"brave",true,false,true,false,"sdr");
Check(BrowserPolicy.Video(prefs,video,new(true,false,90,true))==null,"HDR Only rejected SDR");
Check(BrowserPolicy.Video(prefs,video with{Transfer="pq"},new(true,false,90,true))=="native-video","native playback");
Check(BrowserPolicy.Video(prefs,video with{NativeHdrAvailable=true},new(true,false,90,true))=="native-video","available native format while selected stream is SDR");
prefs.GlobalVideo=BrowserMode.Smart;
Check(BrowserPolicy.Video(prefs,video,new(true,false,90,true))=="rtx-eligible","eligible SDR");
Check(BrowserPolicy.Video(prefs,video with{Playing=false},new(true,false,90,true))==null,"AC alone cannot request HDR");
Check(BrowserPolicy.Video(prefs,video,new(false,false,90,true))==null,"RTX battery default");
Check(BrowserPolicy.Video(prefs,video with{Transfer="unknown"},new(true,false,90,true))=="rtx-eligible","unknown stream is a candidate on AC");
Check(BrowserPolicy.Video(prefs,video with{Browser="firefox"},new(false,false,100,true))==null,"Firefox RTX requires AC");
Check(BrowserPolicy.Video(prefs,video,new(null,false,90,true))==null,"unknown power blocks RTX");
Check(BrowserPolicy.Video(prefs,video,new(false,false,90,true))==null,"Chromium processor requires AC");
Check(BrowserPolicy.Video(prefs,video with{Skip=true},new(true,false,90,true))==null,"per-video SDR override");
Check(BrowserPolicy.Video(prefs,video,new(false,true,90,true))==null&&BrowserPolicy.Video(prefs,video,new(false,false,15,true))==null,"battery limits");
prefs.GlobalVideo=BrowserMode.Manual;
Check(BrowserPolicy.Video(prefs,video,acVideo)==null,"browser Off");
Check(!ProfilePolicy.Eligible("SystemSettings")&&ProfilePolicy.Eligible("IndependentGame"),"game picker filtering");
Check(!ToneMapping.ShouldConvert(ConversionMode.ForceSdrToHdr,SourceStatus.ConfirmedNativeHdr),"confirmed HDR protection");
Check(!ToneMapping.ShouldConvert(ConversionMode.Automatic,SourceStatus.ProbableSdr),"probable is not confirmed");
requests.Set("youtube-manual-launch",true,now);requests.Clear();Check(!requests.WantsHdr(now,-1,-1),"emergency clears all owners and hold");
foreach(var mode in new[]{Comparison.GammaOnly,Comparison.Original})Near(ToneMapping.Map(Vector3.One,new(){Comparison=mode,PaperWhite=300},false,160).X*80,160,.001,"comparison source white");
var shadows=new ShadowTracker();
for(int i=0;i<40;i++){
    double prior=shadows.State.Weight;
    shadows.Observe(.005,.92,.18,.25);
    Check(shadows.State.Weight-prior<=.081,"Adaptive slew limit");
    if(i<2)Check(shadows.State.Weight==0,"Premature shadow response");
}
Check(shadows.State.Weight>.85&&shadows.Interval>.25,"Dwell and static backoff");
var stable=shadows.State;
shadows.Observe(.005,.9,.62,.25);
Check(shadows.State.Weight<stable.Weight&&stable.Weight-shadows.State.Weight<=.121,"Scene cut");
shadows.Observe(.005,.92,.18,3);
Check(shadows.State.Weight==0,"Stale after capture gap");
foreach(var request in new ColorRequest[]{new(ColorMethod.Match,2),new(ColorMethod.Match,2.2),new(ColorMethod.Match,2.6),
    new(ColorMethod.Adaptive,Strength:0),new(ColorMethod.Adaptive),new(ColorMethod.Adaptive,Strength:100)}){
    double last=-1;
    for(int i=0;i<=10000;i++){
        double x=i/10000d,mapped=request.Map(x,stable);
        Check(mapped>last&&mapped>=0,"Monotone color curve");
        if(x==0||x>=.25||request.Strength==0)Check(mapped==x,"Black, midtone and white identity");
        last=mapped;
    }
    foreach(var status in Enum.GetValues<SourceStatus>())
    foreach(var path in Enum.GetValues<ProcessingPath>())
    foreach(var comparison in Enum.GetValues<Comparison>())
    foreach(double gammaValue in new[]{0,2.2}){
        bool expected=status==SourceStatus.ConfirmedSdr&&path==ProcessingPath.ReconstructSdr&&comparison==Comparison.GammaOnly&&gammaValue==0;
        Check(request.Permitted(new(){Comparison=comparison,Gamma=gammaValue},path,status)==expected,"Source isolation");
    }
}
{
    var force=new GameProfile{Mode=ConversionMode.ForceSdrToHdr,Source=SourceStatus.ConfirmedSdr};
    var ready=new GameEvidence(IntegrationStatus.Ready,HdrConfigured:true,Build:GameCompatibility.CyberpunkBuild,Pq:true);
    Check(!ready.Requested(force)&&ready.Capture(force,true)==ProcessingPath.Bypass,"PQ needs explicit permission and never gets SDR expansion");
    var approved=force with{AdvancedHdrBuild=ready.Build};
    var preference=force with{Executable="Cyberpunk2077.exe",PreferAdvancedHdr=true};
    var reloaded=System.Text.Json.JsonSerializer.Deserialize<GameProfile>(System.Text.Json.JsonSerializer.Serialize(preference))!;
    Check(reloaded.PreferAdvancedHdr&&ready.Requested(reloaded),"Saved preference is used when the matching integration becomes available");
    Check(!ready.Requested(reloaded with{Executable="GTA5.exe"}),"Preference cannot transfer between titles");
    foreach(var state in new[]{IntegrationStatus.Unknown,IntegrationStatus.Protected,IntegrationStatus.StoryModeChoice}){
        var unsupported=new GameEvidence(state);
        Check(!unsupported.Requested(reloaded)&&unsupported.Capture(reloaded)==unsupported.Capture(force),"Preference preserves fallback");
    }
    Check(ready.Requested(approved)&&ready.Capture(approved)==ProcessingPath.Bypass,"Advanced and external paths are exclusive");
    Check(!ready.Requested(approved with{AdvancedHdrBuild="stale"}),"Consent scoped to a build");
    Check(!ready.Requested(approved with{ConversionAllowed=false}),"Disabled game blocks add-on");
    foreach(var other in new[]{SourceStatus.WindowsAutoHdr,SourceStatus.NvidiaRtxHdr,SourceStatus.OtherHdr})
        Check(!ready.Requested(approved with{Source=other}),"An existing HDR enhancement blocks advanced rendering");
    foreach(var disabled in new[]{ConversionMode.Disabled,ConversionMode.NativeHdrPassthrough,ConversionMode.GammaOnly})
        Check(!ready.Requested(approved with{Mode=disabled}),"Explicit mode blocks integration");
    foreach(var status in Enum.GetValues<IntegrationStatus>()){
        var candidate=ready with{Status=status};
        Check(candidate.Requested(approved)==(status==IntegrationStatus.Ready),"Allowlist is closed by default");
        Check(candidate.Capture(force,true)==ProcessingPath.Bypass,"Force cannot expand known HDR");
    }
    foreach(var unsafeSource in new[]{ready with{ExternalHdr=true},ready with{SourceUnavailable=true},
        ready with{Pq=false},ready with{Build="unknown"}})
        Check(!unsafeSource.CanEnable&&unsafeSource.Capture(approved,true)==ProcessingPath.Bypass,"Suspend incompatible integrations");
    Check(new GameEvidence(IntegrationStatus.Protected).Capture(force)==ProcessingPath.ReconstructSdr,"Protected game stays on external capture");
    Check(GameCompatibility.ProtectedTitle("VALORANT-Win64-Shipping.EXE")&&!GameCompatibility.ProtectedTitle("example.exe"),"Known restrictions");
    foreach(var (value,output) in new[]{("HDR10_PQ",GameOutput.Pq),("HDR10_scRGB",GameOutput.ScRgb),("Off",GameOutput.Sdr),("unexpected",GameOutput.Unknown)}){
        var data=System.Text.Json.JsonSerializer.SerializeToElement(new {groups=new[]{new {name="HDRModes",value}}});
        Check(GameCompatibility.CyberpunkHdr(data)==output,"Read nested game output");
    }
    var reference=TonePresets.Reference;
    Check(!TonePresets.Natural.SpatialHighlights&&reference.SpatialHighlights,"Reference HDR is opt-in");
    Near(ToneMapping.HighlightWeight(1,1,1),0,1e-6,"Suppress flat field expansion");
    Near(ToneMapping.HighlightWeight(1,0,0),1,1e-6,"Isolated glint expands");
    Near(ToneMapping.Map(Vector3.One,reference).X*80,160,.002,"Large whites stay at paper white");
    Near(ToneMapping.Map(Vector3.One,reference,spatialWeight:1).X*80,450,.002,"Point highlight reaches peak");
    double previous=-1;
    for(int code=0;code<=255;code++){
        var gray=code/255f;
        double n=ToneMapping.Map(new Vector3(gray),reference,spatialWeight:1).X*80;
        Check(n>previous,"Preserve code separation for a fixed neighbourhood");
        if(ToneMapping.Decode(gray)<=reference.Threshold)Near(n,160*ToneMapping.Decode(gray),.003,"SDR shadow and midtone identity");
        previous=n;
    }
}
Console.WriteLine($"PASS: {assertions.ToString("N0",System.Globalization.CultureInfo.InvariantCulture)} numerical, gamut, profile, browser protocol and HDR ownership assertions.");
