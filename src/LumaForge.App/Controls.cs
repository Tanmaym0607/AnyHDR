using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using LumaForge.Core;
using LumaForge.Platform;
using TextBox=System.Windows.Controls.TextBox;
using Button=System.Windows.Controls.Button;
using Slider=System.Windows.Controls.Slider;
using Color=System.Windows.Media.Color;
using KeyEventArgs=System.Windows.Input.KeyEventArgs;
namespace LumaForge.App;
public partial class MainWindow {
    readonly Dictionary<string,TextBox> numbers=[];
    bool paused,videoRisk,nativeGame,rtxAvailable;
    int generation;
    readonly Dictionary<string,(BrowserSignal Signal,DateTimeOffset At)> feeds=[];
    readonly Dictionary<string,DateTimeOffset> videoCandidates=[];
    DateTimeOffset overrideUntil;
    async void TemporaryHdr(object sender,RoutedEventArgs e){
        if(paused){Status.Text="Use Resume automation first.";return;}
        bool enable=!PreparingHdr;
        overrideUntil=enable?DateTimeOffset.UtcNow.AddMinutes(10):default;
        requests.Set("timed-override",enable,DateTimeOffset.UtcNow);
        try{
            if(enable)await WaitForHdr();
            Status.Text=PreparingHdr?"Windows HDR ready. Reload the video now.":"Temporary request released.";
        }catch(Exception ex){requests.Set("timed-override",false,DateTimeOffset.UtcNow);overrideUntil=default;Report(ex);}
        TemporaryButton.Content=PreparingHdr?"End temporary HDR":"Keep HDR on for 10 minutes";
    }
    static readonly int[] ReturnTimes=[0,10,30,60,-1];
    void ReturnChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e){
        if(initializing||GameReturn.SelectedIndex<0||VideoReturn.SelectedIndex<0)return;
        Preferences.GameReturnSeconds=ReturnTimes[GameReturn.SelectedIndex];
        Preferences.DeactivationSeconds=ReturnTimes[VideoReturn.SelectedIndex];
        Save();
    }
    void InitControls(){
        GameReturn.ItemsSource=VideoReturn.ItemsSource=new[]{"0 s","10 s","30 s","1 minute","Never"};
        GameReturn.SelectedIndex=Array.IndexOf(ReturnTimes,Preferences.GameReturnSeconds);
        VideoReturn.SelectedIndex=Array.IndexOf(ReturnTimes,Preferences.DeactivationSeconds);
        VideoDelay.Text=Preferences.VideoActivationSeconds.ToString();
        BindNumber(GameNumber,GammaSlider,v=>{gamma=v;ApplyTone();});
        BindNumber(DesktopNumber,DesktopCustom,SelectCustom);
        SourceOverride.SelectedIndex=0;
        ProfileMode.ItemTemplate=GlobalMode.ItemTemplate;
        BrowserPolicy.Migrate(Preferences);
        GlobalMode.ItemsSource=LocalMode.ItemsSource=BrowserPolicy.Modes;
        GlobalMode.SelectedItem=Preferences.GlobalVideo;
        LocalMode.SelectedItem=Preferences.LocalVideo;
        ProbeYouTube.IsChecked=Preferences.ProbeYouTube;
        VideoMarkers.IsChecked=Preferences.VideoMarkers;
        SyncVideoState();
        ProtectRtxGamma.IsChecked=Preferences.SuspendGammaForRtxVideo;
        Configured.IsChecked=Preferences.RtxConfigured;NativeBattery.IsChecked=Preferences.NativeBattery;ProtectVideo.IsChecked=Preferences.ProtectUnknownVideo;BackgroundPlayback.IsChecked=Preferences.BackgroundVideo;
        EmergencyField.Text=Preferences.EmergencyKey;ToggleField.Text=Preferences.ToggleKey;CycleField.Text=Preferences.CycleKey;
    }
    void VideoChanged(object sender,RoutedEventArgs e){
        if(initializing)return;
        Preferences.SuspendGammaForRtxVideo=ProtectRtxGamma.IsChecked==true;
        if(sender==ProtectVideo||sender==ProtectRtxGamma){
            Preferences.ProtectUnknownVideo=ProtectVideo.IsChecked==true;
            Save();UpdateVideos(ReadVideoPower());ApplyDesktop();return;
        }
        if(int.TryParse(VideoDelay.Text,out int delay))Preferences.VideoActivationSeconds=Math.Clamp(delay,0,30);VideoDelay.Text=Preferences.VideoActivationSeconds.ToString();
        Preferences.GlobalVideo=(BrowserMode)GlobalMode.SelectedItem;Preferences.LocalVideo=(BrowserMode)LocalMode.SelectedItem;
        if(Preferences.LocalVideo==BrowserMode.Manual&&localOpen)EndLocalVideo(this,e);
        Preferences.ProbeYouTube=ProbeYouTube.IsChecked==true;
        Preferences.VideoMarkers=VideoMarkers.IsChecked==true;
        Preferences.RtxConfigured=Configured.IsChecked==true;Preferences.NativeBattery=NativeBattery.IsChecked==true;Preferences.ProtectUnknownVideo=ProtectVideo.IsChecked==true;Preferences.BackgroundVideo=BackgroundPlayback.IsChecked==true;
        UpdateVideos(ReadVideoPower());SyncVideoState();Save();if(!smokeMode)_=Tick();
    }
    void BindNumber(TextBox box,Slider slider,Action<double>? commit=null,bool allowDefault=false){
        string? original=null;
        void Commit(bool cancel){
            if(original==null)return;
            cancel|=original==box.Text;
            original=null;
            if(!cancel&&allowDefault&&string.IsNullOrWhiteSpace(box.Text))slider.Value=DefaultPosition;
            else if(!cancel&&double.TryParse(box.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out double value)&&double.IsFinite(value)){
                var step=slider.TickFrequency;double v=Math.Round(Math.Clamp(Math.Round(value/step)*step,allowDefault?1:slider.Minimum,slider.Maximum),4);
                if(slider.Value!=v)slider.Value=v;else commit?.Invoke(v);
            }
            box.Text=allowDefault&&CurveGamma(slider.Value)==0?"":box==GameNumber&&gamma<0?"Bypass":box==GameNumber&&gamma==0?"sRGB":box==DesktopNumber&&SelectedDesktop<=0?DesktopText:slider.Value.ToString("0.00");
        }
        box.GotKeyboardFocus+=(_,_)=>{original=box.Text;box.SelectAll();};
        box.LostKeyboardFocus+=(_,_)=>Commit(false);
        box.PreviewKeyDown+=(_,e)=>{if(e.Key is Key.Enter or Key.Escape){Commit(e.Key==Key.Escape);e.Handled=true;slider.Focus();}};
    }
    double SelectedDesktop=>Curves.Select(SavedPreset,VideoContext,desktopFocused);
    string DesktopText=>SelectedDesktop switch{0=>"Default",_=>SelectedDesktop.ToString("0.00")};
    void Resume(object sender,RoutedEventArgs e){videoHeld=false;stoppedSessions.Clear();suppressedGames.Clear();paused=manualSuppressed=false;desktop.Invalidate();Status.Text="Automation resumed.";_ = Tick();}
    internal string CheckShortcuts(){
        if(!smokeMode)throw new InvalidOperationException();
        nint hwnd=new WindowInteropHelper(this).EnsureHandle();
        try{
            ApplyKeys(this,new());
            if(registered.Count!=3)throw new InvalidOperationException(Status.Text+" · "+ShortcutLabel.Text);
            var original=ToggleField.Text;
            ToggleField.Text=new KeyGestureConverter().ConvertToInvariantString(new KeyGesture(Key.K,ModifierKeys.Windows|ModifierKeys.Control|ModifierKeys.Shift))!;
            ApplyKeys(this,new());
            string winResult=ToggleField.Text==original?"Win shortcut unavailable, previous retained":"Win+Ctrl+Shift+K registered";
            ToggleField.Text=original;
            ApplyKeys(this,new());
            int prior=toggleId;ToggleField.Text=EmergencyField.Text;ApplyKeys(this,new());
            if(prior!=toggleId||registered.Count!=3)throw new InvalidOperationException("Conflicting registration replaced shortcut");
            int oldCycle=cycleId;CycleField.Text=EmergencyField.Text;ApplyKeys(this,new());
            if(oldCycle!=cycleId||registered.Count!=3)throw new InvalidOperationException("Cycle conflict lost binding");
            PresetPicker.SelectedItem="Punchy HDR";
            bool keyHandled=false;
            foreach(string expected in new[]{"Vibrant","Accurate / Natural"}){
                WindowMessage(hwnd,0x312,cycleId,0,ref keyHandled);
                if(!keyHandled||CurrentTone()!=TonePresets.Choices[expected])throw new InvalidOperationException("Preset cycle failed at "+expected);
            }
            bool handled=false;requests.Set("native-video",true,DateTimeOffset.UtcNow);
            WindowMessage(hwnd,0x312,emergencyId,0,ref handled);
            if(!handled||!paused||requests.Owners.Length!=0||!manualSuppressed)throw new InvalidOperationException("Emergency suppression failed");
            return "PASS: "+winResult+" · "+ShortcutLabel.Text+" · Windows registration, conflict preservation, emergency dispatch and owner clearing";
        }finally{foreach(int id in registered.Keys)UnregisterHotKey(hwnd,id);}
    }
    void RecordKey(object sender,KeyEventArgs e){
        e.Handled=true;var k=e.Key==Key.System?e.SystemKey:e.Key;
        if(k is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)return;
        var mods=Keyboard.Modifiers;
        if(Keyboard.IsKeyDown(Key.LWin)||Keyboard.IsKeyDown(Key.RWin)||WinModifier.IsChecked==true)mods|=ModifierKeys.Windows;
        if(CtrlModifier.IsChecked==true)mods|=ModifierKeys.Control;
        if(ShiftModifier.IsChecked==true)mods|=ModifierKeys.Shift;
        if(AltModifier.IsChecked==true)mods|=ModifierKeys.Alt;
        if(k==Key.F12||mods==ModifierKeys.None&&sender!=MenuField){
            Status.Text="Choose a modifier and a key other than F12.";
            return;
        }
        try{
            ((TextBox)sender).Text=mods==ModifierKeys.None?k.ToString():
                new KeyGestureConverter().ConvertToInvariantString(new KeyGesture(k,mods))!;
            WinModifier.IsChecked=CtrlModifier.IsChecked=AltModifier.IsChecked=ShiftModifier.IsChecked=false;
            Status.Text="Choose Apply shortcuts to register the new binding.";
        }catch(Exception ex){Status.Text=ex.Message;}
    }
    readonly Dictionary<int,string> registered=[];
    int nextId=10,emergencyId,toggleId,cycleId;
    void ApplyKeys(object sender,RoutedEventArgs e){
        var hwnd=new WindowInteropHelper(this).Handle;
        bool Register(string text,ref int id){
            if(registered.GetValueOrDefault(id)==text)return true;
            try{
                if(new KeyGestureConverter().ConvertFromInvariantString(text) is not KeyGesture g||g.Modifiers==0||g.Key==Key.F12)throw new ArgumentException("Choose a modified shortcut other than F12");
                int candidate=++nextId;
                if(!RegisterHotKey(hwnd,candidate,0x4000|(uint)g.Modifiers,(uint)KeyInterop.VirtualKeyFromKey(g.Key)))throw new ArgumentException("Shortcut reserved by Windows or already in use");
                if(id!=0){UnregisterHotKey(hwnd,id);registered.Remove(id);}registered[candidate]=text;id=candidate;return true;
            }catch(Exception ex){Status.Text=text+" · "+ex.Message;return false;}
        }
        if(sender!=this)Status.Text="Shortcuts applied.";
        if(Register(EmergencyField.Text,ref emergencyId))Preferences.EmergencyKey=EmergencyField.Text;
        if(Register(ToggleField.Text,ref toggleId))Preferences.ToggleKey=ToggleField.Text;
        if(CycleField.Text.Equals(MenuField.Text,StringComparison.OrdinalIgnoreCase)||CycleField.Text.Equals(Preferences.MenuKey,StringComparison.OrdinalIgnoreCase))
            Status.Text="Preset shortcut conflicts with the game menu.";
        else if(Register(CycleField.Text,ref cycleId))Preferences.CycleKey=CycleField.Text;
        ToggleField.Text=Preferences.ToggleKey;
        EmergencyField.Text=Preferences.EmergencyKey;
        CycleField.Text=Preferences.CycleKey;
        NextPreset.Content="Next preset · "+registered.GetValueOrDefault(cycleId,"unavailable");
        ApplyMenuBinding(hwnd);
        ShortcutLabel.Text=$"Menu {Preferences.MenuKey} · Restore {registered.GetValueOrDefault(emergencyId,"unavailable")} · Toggle {registered.GetValueOrDefault(toggleId,"unavailable")}";
        if(sender==this)return;Save();
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]static extern bool GetSystemPowerStatus(out Power power);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct Power{public byte Ac,Flags,Battery,Saver;public uint Life,Full;}
    VideoPower ReadVideoPower(){
        bool known=GetSystemPowerStatus(out var power);
        bool? ac=known?power.Ac switch{0=>false,1=>true,_=>(bool?)null}:null;
        return new(ac,!known||power.Saver!=0,known&&power.Battery<=100?power.Battery:-1,rtxAvailable);
    }
    bool rtxVideoEligible;
    string UpdateVideos(VideoPower power){
        var now=DateTimeOffset.UtcNow;
        foreach(var key in feeds.Where(p=>now-p.Value.At>TimeSpan.FromSeconds(90)).Select(p=>p.Key).ToArray())feeds.Remove(key);
        var signals=feeds.Values.SelectMany(x=>x.Signal.Expand()).ToList();
        bool anyPlaying=localOpen&&localPlaying||lastPlaying.Count>0||signals.Any(v=>v.Playing);
        bool localRequest=WantsLocal(power);
        var owners=signals.Select(v=>BrowserPolicy.Video(Preferences,v,power)).ToHashSet();
        markerActive=false;
        if(Preferences.VideoMarkers&&Preferences.GlobalVideo!=BrowserMode.Manual){
            foreach(var marker in PlaybackMarkers()){
                markerActive=true;
                if(signals.Any(v=>v.Browser==marker.Browser&&(v.Playing||v.Skip)))continue;
                anyPlaying=true;
                owners.Add(BrowserPolicy.Video(Preferences,marker,power,true));
            }
        }
        var companionBrowsers=signals.Where(v=>v.Playing)
            .Select(v=>BrowserPolicy.Identify(v.Browser)).ToHashSet();
        foreach(var name in lastPlaying){
            if(localOpen&&name==localSession)continue;
            var owner=BrowserPolicy.MediaPlayback(Preferences,name,power);
            if(owner!=null&&(BrowserPolicy.Identify(name) is not {} browser||!companionBrowsers.Contains(browser)))owners.Add(owner);
        }
        ObserveGammaPlayback(anyPlaying,Environment.TickCount64);
        ObservePlayback(anyPlaying,now,localRequest||owners.Any(x=>x!=null));
        UpdateProbe(signals,power,now,owners.Contains("native-video"));
        requests.Set("local-video",!videoHeld&&localRequest,now);
        foreach(var key in new[]{"local-rtx","native-video","rtx-eligible"}){
            if(videoHeld||!owners.Contains(key))videoCandidates.Remove(key);
            else videoCandidates.TryAdd(key,now);
            requests.Set(key,videoCandidates.TryGetValue(key,out var since)&&now-since>=TimeSpan.FromSeconds(Preferences.VideoActivationSeconds),now);
        }
        if(Preferences.NativeBattery&&power.OnAc==false&&!power.Saver&&requests.Owners.Contains("native-video"))
            batteryDisplayBlocked=false;
        bool risk=probe!=null||owners.Contains("native-video")||localOpen&&localPlaying||mediaUnavailable&&Preferences.ProtectUnknownVideo||
            lastPlaying.Count>0&&(Preferences.ProtectUnknownVideo||Preferences.RtxConfigured)||
            owners.Contains("local-rtx")||owners.Contains("rtx-eligible")||signals.Any(v=>v.Playing&&
            (v.Transfer is "pq" or "hlg"||v.NativeHdrAvailable||Preferences.RtxConfigured||v.Transfer is not "sdr"&&Preferences.ProtectUnknownVideo));
        bool unknownSession=lastPlaying.Any(name=>!(localOpen&&localPlaying&&name==localSession&&localTransfer==VideoTransfer.Sdr)
            && !(BrowserPolicy.Identify(name) is {} id&&companionBrowsers.Contains(id)));
        bool rtxCandidate=unknownSession||markerActive||
            localOpen&&localPlaying&&localTransfer is not (VideoTransfer.Pq or VideoTransfer.Hlg)||
            signals.Any(v=>v.Playing&&!v.NativeHdrAvailable&&v.Transfer is not ("pq" or "hlg"));
        rtxVideoEligible=rtxCandidate&&Preferences.RtxConfigured&&power.HasRtxAdapter&&power.OnAc==true&&!power.Saver;
        adaptiveVideoRisk=probe!=null||owners.Contains("native-video")
            ||Preferences.ProtectUnknownVideo&&(mediaUnavailable||unknownSession||markerActive||localOpen&&localPlaying&&localTransfer!=VideoTransfer.Sdr)
            ||localOpen&&localPlaying&&(localTransfer is VideoTransfer.Pq or VideoTransfer.Hlg)
            ||signals.Any(v=>v.Playing&&(v.NativeHdrAvailable||v.Transfer is "pq" or "hlg"||Preferences.ProtectUnknownVideo&&v.Transfer!="sdr"));
        if(videoRisk!=risk)desktop.Invalidate();videoRisk=risk;
        string source=power.OnAc switch{true=>"AC",false=>"battery",_=>"unknown"};
        string playback=signals.Count==0?$"{lastPlaying.Count} video sessions reported by Windows":string.Join(", ",signals.Select(v=>$"{v.Browser} · {(v.Playing?"playing":v.Paused?"paused":"idle")} · HDR format {(v.NativeHdrAvailable?"available":"unknown")} · transfer hint: {v.Transfer} · {(v.Fullscreen?"fullscreen":v.Visible?"visible":"background")}"));
        return $"Power {source} · RTX adapter {rtxAvailable} · NVIDIA enhancement unverified\n{playback}";
    }
    bool BrowserHdrRequested()=>requests.Owners.Any(x=>x is "native-video" or "rtx-eligible" or "youtube-probe");

    bool mediaUnavailable;
    async Task RefreshBrowserPlayback(int epoch){
        var current=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        mediaUnavailable=false;
        if(BrowserPolicy.WatchMediaSessions(Preferences)||PanelTarget.Method!=ColorMethod.Fixed||SelectedDesktop>0&&!Preferences.DisabledDesktopDisplays.Contains(DisplayKey)){
            try{
                media??=await Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                if(closing||paused||generation!=epoch)return;
                bool trackedSessionPresent=false;
                foreach(var session in media.GetSessions()){
                    string name=session.SourceAppUserModelId;
                    var playback=session.GetPlaybackInfo();
                    if(playback==null)continue;
                    var type=playback.PlaybackType;
                    if(type==null&&playback.PlaybackStatus==Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing){
                        try{type=(await session.TryGetMediaPropertiesAsync())?.PlaybackType;}catch{continue;}
                    }
                    if(type!=Windows.Media.MediaPlaybackType.Video)continue;
                    if(name==localSession)trackedSessionPresent=true;
                    if(playback.PlaybackStatus!=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)continue;
                    if(BrowserPolicy.Identify(name)=="msedge"){
                        try{var title=(await session.TryGetMediaPropertiesAsync())?.Title;
                            if(title==PlayerTitle||edgeId!=null&&title?.StartsWith($"AnyHDR {edgeId} ",StringComparison.Ordinal)==true)continue;}
                        catch(Exception){if(localOpen&&edgeId!=null)continue;}
                    }
                    current.Add(name);
                }
                if(closing||paused||generation!=epoch)return;
                if(localOpen&&edgeId==null){
                    var candidates=current.Where(name=>!IsBrowser(name)&&!lastPlaying.Contains(name)).ToArray();
                    if(localSession==null&&candidates.Length==1)localSession=candidates[0];
                    else if(localSession!=null&&!trackedSessionPresent)EndLocalVideo(this,new());
                    if(localSession!=null)localPlaying=current.Contains(localSession);
                }
            }catch(Exception ex){mediaUnavailable=true;media=null;Log.DebugRateLimited("browser-media",ex.Message,TimeSpan.FromMinutes(1));}
        }
        if(localOpen&&edgeId!=null)RefreshEdgeVideo();
        lastPlaying.Clear();
        lastPlaying.UnionWith(current);
    }
}
