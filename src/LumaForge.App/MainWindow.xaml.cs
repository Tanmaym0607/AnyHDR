using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using LumaForge.Core;
using LumaForge.Engine;
using LumaForge.Platform;
using Windows.Media.Control;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using Application=System.Windows.Application;
using Panel=System.Windows.Controls.Panel;
using Color=System.Windows.Media.Color;
using Forms=System.Windows.Forms;
namespace LumaForge.App;
public partial class MainWindow:Window
{
    public Settings Preferences {get;private set;}=new(){SeparateGameColor=true};
    readonly string settingsPath=System.IO.Path.Combine(Log.Folder,"settings.json");
    readonly DispatcherTimer fast=new(){Interval=TimeSpan.FromMilliseconds(50)};
    readonly DispatcherTimer slow=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly DispatcherTimer saveTone=new(){Interval=TimeSpan.FromMilliseconds(350)};
    readonly bool smokeMode;
    readonly RecordingCompatibility recording=new();
    double renderSourceWhite=200;
    readonly DesktopGamma desktop=new(); readonly HdrRequests requests=new();
    readonly Dictionary<string,Slider> sliders=[];readonly Dictionary<string,TextBlock> labels=[];
    readonly Forms.NotifyIcon tray=new();
    MonitorInfo? display; GpuPipeline? engine; PresentationWindow? output; nint targetWindow; GameProfile? activeProfile;
    bool initializing=true,busy,closing,hdrOwned,manualSuppressed,patternMode,settingsReadFailed; double gamma=2.3;
    long diagnosticTick,lastPresentCount;
    string presentRate=""; DateTime retryAfter; int sessionRevision;
    GlobalSystemMediaTransportControlsSessionManager? media;
    readonly HashSet<string> lastPlaying=new(StringComparer.OrdinalIgnoreCase);
    BrowserBridge? bridge;
    bool topologyDirty;DateTime pendingHdrUntil;
    bool forceExit; bool? lastHdrObserved; nint candidateWindow,selectedTuningWindow; DateTime candidateSince;
    Forms.ToolStripMenuItem? trayAutomation,trayConversion,trayState;
    string DisplayKey=>display?.MonitorDevicePath??"";
    sealed record RunningApp(nint Handle,string Path,string ProcessName,string Title,int Pid=0){public System.Windows.Media.ImageSource? GameIcon=>Choice.ReadIcon(Path);public long Session=>Pid!=0?Pid:Handle.ToInt64();public string Label=>string.IsNullOrWhiteSpace(Title)?ProcessName:Title;public override string ToString()=>Label;}
    public MainWindow(bool smoke=false,bool colorLab=false){
        smokeMode=smoke;
        if(colorLab)settingsPath=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"AnyHDR-ColorLab","settings.json");
        InitializeComponent();
        LoadSupportLinks();
        saveTone.Tick+=(_,_)=>{saveTone.Stop();try{Save();}catch(Exception ex){Report(ex);}};

        if(!smoke){try{if(File.Exists(settingsPath))Preferences=SettingsStore.Read(settingsPath);foreach(var p in Preferences.Profiles)p.Executable=GameLibrary.ProfilePath(p.Executable);}catch(Exception ex){settingsReadFailed=true;Status.Text="Settings could not load; saving is disabled to preserve the original. "+ex.Message;Log.Error(ex.ToString());}}
        InitControls();OverlayCompatibility.IsChecked=Preferences.OverlayCompatibility;ShowHdrPopups.IsChecked=Preferences.ShowHdrPopups;MenuField.Text=Preferences.MenuKey;SyncWindows.IsChecked=Preferences.SyncWindows;ExternalCapture.IsChecked=Preferences.ExternalCapture;CaptureMethod.SelectedIndex=Preferences.DesktopCaptureOnly?1:0;RefreshLooks();foreach(double g in ToneMapping.Presets){AddGammaButton(GammaButtons,g,false);AddGammaButton(DesktopButtons,g,true);}
        AddColorPresets();
        AddSlider("Paper white",80,400,5,ToneLeft);AddSlider("Peak nits",400,2000,10,ToneLeft);AddSlider("Highlight expansion",0,1,.01,ToneLeft);AddSlider("Highlight threshold",.2,.95,.01,ToneLeft);AddSlider("Highlight roll-off",.5,3,.05,ToneLeft);
        AddSlider("Midtone brightness",.5,2,.05,ToneRight);AddSlider("Shadow detail",.5,2,.05,ToneRight);AddSlider("Contrast",.5,2,.05,ToneRight);AddSlider("Saturation",0,2,.05,ToneRight);AddSlider("Black lift (nits)",0,5,.05,ToneRight);
        AddGradeControls();
        Compare.ItemsSource=Enum.GetValues<Comparison>();ProfileMode.ItemsSource=Enum.GetValues<ConversionMode>().Where(m=>m!=ConversionMode.Automatic);ProfileMode.SelectedItem=ConversionMode.ForceSdrToHdr;
        Companion.IsChecked=Preferences.YouTubeCompanion;
        StartupHdr.IsChecked=Preferences.HdrOnStartup;
        StartMinimized.IsChecked=Preferences.StartMinimized;TrayMinimize.IsChecked=Preferences.MinimizeToTray;
        AutomationEnabled.IsChecked=Preferences.AutomaticManagement;ConversionEnabled.IsChecked=Preferences.CustomConversionEnabled;TrayClose.IsChecked=Preferences.CloseToTray;ActivationDelay.Text=Preferences.ActivationSeconds.ToString();
        LoadBrowsers(!smoke && !colorLab);LoadPower();SetTone(Preferences.Tone);RefreshProfileList();initializing=false;SyncDesktop();
        InitializeUpdates(!smoke && !colorLab && !settingsReadFailed);
        if(smoke)return;
        if(colorLab){
            Title="AnyHDR · Color test";Pages.SelectedItem=DesktopPage;
            foreach(System.Windows.Controls.TabItem tab in Pages.Items)tab.IsEnabled=tab.IsSelected;
            Loaded+=async(_,_)=>{
                HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(WindowMessage);
                RefreshDisplays(this,new());await Tick([]);
                slow.Tick+=async(_,_)=>await Tick([]);slow.Start();
            };
            Closing+=(_,e)=>{
                try{slow.Stop();generation++;requests.Clear();Stop();desktop.Restore();RestoreOwnedHdr();Save();closing=true;}
                catch(Exception ex){e.Cancel=true;Report(ex);}
            };
            return;
        }
        bridge=new BrowserBridge(signal=>Dispatcher.InvokeAsync(()=>OnBrowserSignal(signal)).Task.Unwrap());
        if(CrashRecovery.Interrupted){
            // Restore the saved calibration automatically. A display mode change requires a choice.
            try{CrashRecovery.Recover(deferHdrSwitch:true);}
            catch(Exception ex){Report(ex);}
            if(CrashRecovery.Interrupted){
                RecoveryOptions.Visibility=Visibility.Visible;
                Status.Text="Open Desktop to resume after interrupted display changes.";
            }
        }
        try{StartupRegistration.RefreshLocationIfRequested(Preferences.StartupRequested);RunStartup.IsChecked=StartupRegistration.Enabled;}catch(Exception ex){Report(ex);}
        tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??System.Drawing.SystemIcons.Application;tray.Text="AnyHDR";tray.ContextMenuStrip=new();tray.ContextMenuStrip.Items.Add("Open AnyHDR",null,(_,_)=>RestoreWindow());
        trayState=new Forms.ToolStripMenuItem("No active game"){Enabled=false};tray.ContextMenuStrip.Items.Add(trayState);
        trayAutomation=new Forms.ToolStripMenuItem("Automatic HDR management"){Checked=Preferences.AutomaticManagement,CheckOnClick=true};trayAutomation.Click+=(_,_)=>{AutomationEnabled.IsChecked=trayAutomation.Checked;OptionsChanged(this,new());};tray.ContextMenuStrip.Items.Add(trayAutomation);
        trayConversion=new Forms.ToolStripMenuItem("Custom game conversion"){Checked=Preferences.CustomConversionEnabled,CheckOnClick=true};trayConversion.Click+=(_,_)=>{ConversionEnabled.IsChecked=trayConversion.Checked;OptionsChanged(this,new());};tray.ContextMenuStrip.Items.Add(trayConversion);
        var desktopMenu=new Forms.ToolStripMenuItem("Desktop gamma");foreach(double g in ToneMapping.Presets){double curve=g;desktopMenu.DropDownItems.Add(g==0?"Default":$"Gamma {g:0.0}",null,(_,_)=>{try{if(display==null)return;SelectDesktop(curve);}catch(Exception ex){Report(ex);}});}tray.ContextMenuStrip.Items.Add(desktopMenu);
        tray.ContextMenuStrip.Items.Add("Stop conversion / pause activation",null,(_,_)=>FailSafe());tray.ContextMenuStrip.Items.Add("Resume automation",null,(_,_)=>Resume(this,new()));tray.ContextMenuStrip.Items.Add("Exit",null,(_,_)=>{forceExit=true;Close();});tray.DoubleClick+=(_,_)=>RestoreWindow();tray.Visible=true;
        StateChanged+=(_,_)=>{if(IsLoaded&&WindowState==WindowState.Minimized&&Preferences.MinimizeToTray)Hide();};
        Loaded+=(_,_)=>{try{var hwnd=new WindowInteropHelper(this).Handle;HwndSource.FromHwnd(hwnd).AddHook(WindowMessage);ApplyKeys(this,new());rtxAvailable=GpuPipeline.HasRtxAdapter();cameraActive=CameraInUse();RefreshDisplays(this,new());ApplyStartupHdr();RefreshApps(this,new());_ = Discover();fast.Tick+=FastTick;slow.Tick+=async(_,_)=>{await Tick();if(IsVisible&&Pages.SelectedItem==RecordingPage)RefreshRecording();};fast.Start();slow.Start();if(WindowState==WindowState.Minimized&&Preferences.MinimizeToTray)Hide();}catch(Exception ex){Report(ex);}};
        Closing+=(_,e)=>{if(closing)return;if(Preferences.CloseToTray&&!forceExit){e.Cancel=true;Hide();return;}try{generation++;requests.Clear();Stop();try{desktop.Restore();}finally{RestoreOwnedHdr();}Save();}catch(Exception ex){Report(ex);e.Cancel=true;forceExit=false;return;}closing=true;bridge?.Dispose();fast.Stop();slow.Stop();foreach(int id in registered.Keys)UnregisterHotKey(new WindowInteropHelper(this).Handle,id);tray.Dispose();};
    }
    void AddGammaButton(Panel panel,double value,bool isDesktop){var b=new Button{Tag=value,Content=value==-1?"Bypass":value==0?(isDesktop?"Windows default":"sRGB"):value.ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)};b.Click+=(_,_)=>{try{if(isDesktop){SelectDesktop(value);}else{gamma=value;initializing=true;GammaSlider.Value=value<=0?2.3:value;initializing=false;ApplyTone();}}catch(Exception ex){Report(ex);}};panel.Children.Add(b);}
    void AddSlider(string name,double min,double max,double step,Panel panel){var text=new TextBlock{Margin=new(0,4,12,2)};var slider=new Slider{Minimum=min,Maximum=max,TickFrequency=step,SmallChange=step,LargeChange=step*5,IsMoveToPointEnabled=true,IsSnapToTickEnabled=true,Margin=new(0,4,24,8)};labels[name]=text;sliders[name]=slider;slider.ValueChanged+=ToneChanged;var row=new DockPanel();var number=new System.Windows.Controls.TextBox{Width=84};var reset=new Button{Content="⟲",Padding=new(7,2,7,2),ToolTip="Restore factory "+name.ToLowerInvariant()};reset.Click+=(_,_)=>slider.Value=FactoryValue(name);DockPanel.SetDock(reset,Dock.Right);row.Children.Add(reset);DockPanel.SetDock(number,Dock.Right);row.Children.Add(number);row.Children.Add(text);numbers[name]=number;BindNumber(number,slider);panel.Children.Add(row);panel.Children.Add(slider);}
    ToneSettings CurrentTone()=>new(){Gamma=gamma,PaperWhite=sliders["Paper white"].Value,PeakNits=sliders["Peak nits"].Value,Expansion=sliders["Highlight expansion"].Value,Threshold=sliders["Highlight threshold"].Value,RollOff=sliders["Highlight roll-off"].Value,Midtone=sliders["Midtone brightness"].Value,Shadow=sliders["Shadow detail"].Value,Contrast=sliders["Contrast"].Value,Saturation=sliders["Saturation"].Value,BlackLift=sliders["Black lift (nits)"].Value,Intensity=sliders["HDR intensity"].Value,GamutExpansion=sliders["Gamut expansion"].Value,
        Correction=Grade.IsChecked==true,Adaptive=AdaptScene.IsChecked==true,SpatialHighlights=Spatial.IsChecked==true,Strength=sliders["Correction strength"].Value,
        FloorNits=sliders["Black floor (nits)"].Value,HighlightDesaturation=sliders["Highlight desaturation"].Value,
        HdrReference=sliders["HDR input white"].Value,Comparison=Compare.SelectedItem is Comparison mode?mode:Comparison.FullHdr};
    void SetTone(ToneSettings tone){bool was=initializing;initializing=true;gamma=tone.Gamma;GammaSlider.Value=gamma<=0?2.3:gamma;sliders["Paper white"].Value=tone.PaperWhite;sliders["Peak nits"].Value=tone.PeakNits;sliders["Highlight expansion"].Value=tone.Expansion;sliders["Highlight threshold"].Value=tone.Threshold;sliders["Highlight roll-off"].Value=tone.RollOff;sliders["Midtone brightness"].Value=tone.Midtone;sliders["Shadow detail"].Value=tone.Shadow;sliders["Contrast"].Value=tone.Contrast;sliders["Saturation"].Value=tone.Saturation;sliders["Black lift (nits)"].Value=tone.BlackLift;LoadGrade(tone);Compare.SelectedItem=tone.Comparison;initializing=was;UpdateLabels();DrawGraph();}
    void UpdateLabels(){
        var tone=CurrentTone();
        bool previous=initializing;initializing=true;
        SyncLook(tone);
        initializing=previous;
        bool full=tone.Comparison==Comparison.FullHdr,original=tone.Comparison==Comparison.Original;
        bool advanced=advancedSession.Pid!=0;
        bool native=NativeView;
        CurveCanvas.Visibility=advanced?Visibility.Collapsed:Visibility.Visible;
        Grade.IsEnabled=full&&!advanced;Spatial.IsEnabled=AdaptScene.IsEnabled=full&&!native;
        Spatial.Visibility=AdaptScene.Visibility=native?Visibility.Collapsed:Visibility.Visible;
        GradeHint.Text=advanced?"Advanced HDR uses the game’s own grading. Paper white and peak select the closest supported output.":native?"Existing HDR · input white is the original diffuse white in nits. Gamma and SDR expansion are bypassed.":
            "SDR · HDR intensity scales added highlights. Black floor reduces raised blacks. Highlight desaturation controls color near peak.";
        foreach(var pair in labels){pair.Value.Text=$"{pair.Key}  {sliders[pair.Key].Value:0.##}";bool enabled=advanced?full&&pair.Key is "Paper white" or "Peak nits":ParameterActive(pair.Key,tone,native);numbers[pair.Key].IsEnabled=enabled;numbers[pair.Key].Text=sliders[pair.Key].Value.ToString("0.00");pair.Value.Text=pair.Key;sliders[pair.Key].IsEnabled=enabled;pair.Value.Opacity=enabled?1:.45;sliders[pair.Key].ToolTip=enabled?$"{pair.Key}: {sliders[pair.Key].Value:0.##}":"Bypassed in the selected comparison mode";}
        GameNumber.IsEnabled=!original&&!native;GameNumber.Text=gamma<0?"Bypass":gamma==0?"sRGB":gamma.ToString("0.00");GammaValue.Text=gamma<0?"Windows default":gamma==0?"sRGB (piecewise)":$"Gamma {gamma:0.00}";GammaSlider.IsEnabled=!original&&!native;GammaButtons.IsEnabled=!original&&!native;
        foreach(Button b in GammaButtons.Children){bool selected=b.Tag is double g&&Math.Abs(g-gamma)<.001;b.Background=new SolidColorBrush(selected?Color.FromRgb(52,104,112):Color.FromRgb(33,58,66));b.FontWeight=selected?FontWeights.Bold:FontWeights.Normal;}
        if(native){
            if(advanced){
                TuningStatus.Text="Advanced HDR · choose Original to suspend scene conversion";
                CurveCaption.Text="160 or 200 nit white · 450, 600 or 1,000 nit peak";
                return;
            }
            TuningStatus.Text=tone.Correction&&full&&tone.Strength>0?"HDR correction · linear scRGB input":"Original HDR · correction bypassed";
            CurveCaption.Text=$"Input and output 0–{1.5*tone.PeakNits:0} nits · cyan is unchanged · gold shows the corrected master";
            return;
        }
        double middle=ToneMapping.Map(new System.Numerics.Vector3(.5f),tone,false,renderSourceWhite).X*80;
        CurveCaption.Text=$"Cyan: gamma response (0–1) · gold: master before scene and display limits (0–{Math.Max(tone.PeakNits,renderSourceWhite):0} nits) · input: encoded SDR 0–1 · 50% gray: {middle:0.0} nits";
        if(full&&tone.SpatialHighlights)CurveCaption.Text=$"Gold shows the isolated highlight limit before scene and display adjustment. Broad white stays near {tone.PaperWhite:0} nits.";
        TuningStatus.Text=original?"Original SDR comparison: gamma and HDR tuning are bypassed.":full?"Full HDR tuning · changes apply live; return to the game to view them.":"Gamma-only comparison: highlight, contrast and color tuning are bypassed.";
    }
    void ToneChanged(object sender,RoutedPropertyChangedEventArgs<double> e){if(initializing)return;if(ReferenceEquals(sender,GammaSlider))gamma=GammaSlider.Value;try{ApplyTone();}catch(Exception ex){Report(ex);}}
    void CompareChanged(object sender,SelectionChangedEventArgs e){if(!initializing){if(NativeView&&Compare.SelectedItem is Comparison.GammaOnly){Compare.SelectedItem=Comparison.Original;return;}if(activeProfile?.Mode==ConversionMode.GammaOnly&&Compare.SelectedItem is Comparison.FullHdr){Compare.SelectedItem=Comparison.GammaOnly;return;}ApplyTone();}}
    GameProfile? WorkingProfile=>activeProfile??(Pages.SelectedItem==ProfilesPage?SelectedProfile:null)??(RunningApps.SelectedItem is RunningApp app?ProfilePolicy.Select(Preferences.Profiles,app.Path,app.ProcessName):null);
    void ApplyTone(){var tone=CurrentTone().Validate();SendTone(tone);if(WorkingProfile is {} target){target.SavedTone??=target.Tone;target.Tone=tone;}else Preferences.Tone=tone;UpdateLabels();DrawGraph();saveTone.Stop();if(!smokeMode)saveTone.Start();}
    double SourceWhite()=>display==null?200:MonitorInfo.SanitizeSdrWhiteLevel(DisplayConfig.TryGetSdrWhiteLevelNits(display.DeviceName)??display.SdrWhiteLevel);
    void GraphChanged(object sender,SizeChangedEventArgs e)=>DrawGraph();
    void DrawGraph(){if(CurveCanvas==null||sliders.Count<16)return;double w=CurveCanvas.ActualWidth,h=CurveCanvas.ActualHeight;if(w<=0)return;CurveCanvas.Children.Clear();var tone=CurrentTone();
        for(int i=1;i<4;i++)CurveCanvas.Children.Add(new Line{X1=0,Y1=h*i/4,X2=w,Y2=h*i/4,Stroke=new SolidColorBrush(Color.FromRgb(35,51,60)),StrokeThickness=1});
        var response=new Polyline{Stroke=new SolidColorBrush(Color.FromRgb(146,227,234)),StrokeThickness=2};var mapped=new Polyline{Stroke=new SolidColorBrush(Color.FromRgb(244,192,112)),StrokeThickness=2};
        bool advanced=advancedSession.Pid!=0;
        bool native=NativeView||advanced;
        CurveCanvas.Visibility=advanced?Visibility.Collapsed:Visibility.Visible;
        for(int i=0;i<=256;i++){double x=i/256.0;
            if(native){
                double input=x*tone.PeakNits*1.5;
                double output=HdrColor.Native(new System.Numerics.Vector3((float)(input/80)),tone).X*80;
                response.Points.Add(new(x*w,h*(1-x)));
                mapped.Points.Add(new(x*w,h*(1-output/(1.5*tone.PeakNits))));
                continue;
            }
            response.Points.Add(new(x*w,h*(1-ToneMapping.Response(x,tone.Comparison==Comparison.Original?0:gamma))));double n=ToneMapping.Map(new System.Numerics.Vector3((float)x),tone,false,renderSourceWhite,spatialWeight:1).X*80;mapped.Points.Add(new(x*w,h*(1-n/Math.Max(tone.PeakNits,renderSourceWhite))));}
        CurveCanvas.Children.Add(response);CurveCanvas.Children.Add(mapped);
    }
    void Save(){if(smokeMode||initializing||closing||settingsReadFailed)return;saveTone.Stop();SettingsStore.Write(settingsPath,Preferences);}
    void Report(Exception ex){Status.Text=ex.Message;Log.Error(ex.ToString());}
    void RestoreWindow(){Show();WindowState=WindowState.Normal;Activate();}
    void RefreshDisplays(object sender,RoutedEventArgs e){try{var monitors=new MonitorManager().EnumerateMonitors();Displays.ItemsSource=monitors;Displays.SelectedItem=monitors.FirstOrDefault(x=>x.MonitorDevicePath==Preferences.Display) ?? monitors.FirstOrDefault(x=>x.IsHdrCapable) ?? monitors.FirstOrDefault();}catch(Exception ex){Report(ex);}}
    void DisplayChanged(object sender,SelectionChangedEventArgs e){if(Displays.SelectedItem is not MonitorInfo next)return;try{generation++;requests.Clear();Stop();desktop.Restore();RestoreOwnedHdr();powerPolicy=new();batteryDisplayBlocked=false;display=next;gammaHdrState=null;RefreshPanel();SyncDesktop();Preferences.Display=DisplayKey;manualSuppressed=false;lastHdrObserved=HdrDisplay.Active(next);RefreshDisplayInfo();Save();ApplyDesktop();}catch(Exception ex){Report(ex);}}
    void SwitchWindows(object sender,RoutedEventArgs e){try{if(display!=null&&HdrDisplay.Active(display))HdrOff(sender,e);else HdrOn(sender,e);}catch(Exception ex){Report(ex);}}
    void RefreshDisplayInfo(){DisplayBadge.Text=display==null?"Select display":HdrDisplay.Active(display)?"Windows HDR on":"Windows HDR off";if(display!=null)WindowsToggle.Content=HdrDisplay.Active(display)?"Windows · SDR":"Windows · HDR";if(display!=null)DisplayInfo.Text=$"{display.DeviceName} · Windows HDR {(HdrDisplay.Active(display)?"ON":"OFF")} · DXGI peak / full / min {display.HdrPeakNits:0.#} / {display.HdrMaxFullFrameNits:0.#} / {display.HdrMinNits:0.###} nits · SDR white {SourceWhite():0.#} · physical output unknown";}
    void OpenGraphicsSettings(object sender,RoutedEventArgs e){
        try{Process.Start(new ProcessStartInfo("ms-settings:display-advancedgraphics"){UseShellExecute=true});Status.Text="Select "+(SelectedProfile?.Name??"the game")+" in Windows Graphics settings, disable Auto HDR and restart the game.";}catch(Exception ex){Report(ex);}
    }
    void RefreshApps(object sender,RoutedEventArgs e)=>RefreshRunning(EnumerateApps());
    void RefreshRunning(List<RunningApp> apps){
        UpdateLibraryRows(apps);
        if(RunningApps.IsDropDownOpen||engine!=null||advancedSession.Pid!=0)return;
        var selected=RunningApps.SelectedItem as RunningApp;
        var choices=apps.Where(a=>ProfilePolicy.Eligible(a.ProcessName)||Preferences.Profiles.Any(p=>Matches(p,a))).OrderByDescending(a=>Preferences.Profiles.Any(p=>Matches(p,a))).ThenByDescending(a=>library.Any(g=>g.Includes(a.Path))).ToArray();
        if(choices.SequenceEqual(RunningApps.Items.Cast<RunningApp>()))return;
        RunningApps.ItemsSource=choices;RunningApps.SelectedItem=choices.FirstOrDefault(a=>a.Handle==selected?.Handle)??choices.FirstOrDefault(a=>ProfilePolicy.Select(Preferences.Profiles,a.Path,a.ProcessName)?.Executable.Equals(Preferences.SelectedGame,StringComparison.OrdinalIgnoreCase)==true)??choices.FirstOrDefault(a=>Preferences.Profiles.Any(p=>Matches(p,a))||library.Any(g=>g.Includes(a.Path)));
    }
    IReadOnlyList<LibraryGame> library=[];
    void RunningAppChanged(object sender,SelectionChangedEventArgs e){
        if(initializing)return;
        RefreshEngineSummary();
        if(RunningApps.SelectedItem is not RunningApp app)return;
        if((engine!=null||advancedSession.Pid!=0)&&targetWindow!=app.Handle){BlockSession();Stop();}
        if(advancedSession.Pid!=0)return;
        if(engine!=null)return;
        if(selectedTuningWindow==app.Handle)return;selectedTuningWindow=app.Handle;
        var profile=ProfilePolicy.Select(Preferences.Profiles,app.Path,app.ProcessName);
        if(profile!=null){Preferences.SelectedGame=profile.Executable;SelectProfile(profile);Save();}
        ConversionCaption.Text=$"{app.ProcessName} · source {ProfilePolicy.Classify(profile)} · no conversion";
        if(profile!=null)SetTone(profile.Mode==ConversionMode.GammaOnly?profile.Tone with{Comparison=Comparison.GammaOnly}:profile.Tone);else SetTone(Preferences.Tone);
    }
    void EnsureHdr(){if(cameraActive)throw new OperationCanceledException("HDR paused while camera is open");if(PowerBlocked)throw new OperationCanceledException("HDR paused by power settings");if(paused||closing)throw new OperationCanceledException("Use Resume automation first");if(display==null||string.IsNullOrWhiteSpace(DisplayKey))throw new InvalidOperationException("Select a display with a stable identity");if(CrashRecovery.Interrupted)throw new InvalidOperationException("Recover interrupted display changes first");if(!HdrDisplay.Active(display)&&DateTime.UtcNow>=pendingHdrUntil){pendingHdrUntil=DateTime.UtcNow.AddSeconds(4);if(!smokeMode)CrashRecovery.SaveHdr(display.MonitorDevicePath);try{HdrDisplay.Set(display,true);hdrOwned=true;}catch{pendingHdrUntil=default;if(!smokeMode&&!hdrOwned)CrashRecovery.ClearHdr();throw;}desktop.Invalidate();}manualSuppressed=false;}
    async Task WaitForHdr(){int epoch=generation;EnsureHdr();for(int i=0;i<30;i++){if(closing||paused||generation!=epoch)throw new OperationCanceledException();if(display!=null&&HdrDisplay.Active(display)){await Task.Delay(400);if(closing||paused||epoch!=generation)throw new OperationCanceledException();if(display!=null&&HdrDisplay.Active(display)){pendingHdrUntil=default;lastHdrObserved=true;return;}}await Task.Delay(100);}throw new IOException("HDR transition did not complete");}
    async void StartConversion(object sender,RoutedEventArgs e){
        try{
            if(engine!=null||advancedSession.Pid!=0){StopClicked(sender,e);return;}
            if(paused){Status.Text="Emergency pause is active. Choose Resume automation in Settings.";return;}
            if(CrashRecovery.Interrupted){Status.Text="Recover interrupted display changes in Settings first.";return;}
            int epoch=generation;
            while(busy&&!closing&&generation==epoch)await Task.Delay(50);
            if(closing||generation!=epoch||engine!=null||paused)return;
            if(sender==this&&!smokeMode)SelectForegroundGame();
            if(RunningApps.SelectedItem is not RunningApp app||!PresentationWindow.IsWindow(app.Handle)){
                Status.Text="Select a running game first.";return;
            }
            stoppedSessions.Remove(app.Session);
            await Start(app,ProfileFor(app),true);
        }catch(Exception ex){Report(ex);}
    }
    void PrepareToneForStart(GameProfile? profile,bool useCurrentTone){if(profile!=null&&!useCurrentTone)SetTone(profile.Tone with{Comparison=profile.Mode==ConversionMode.GammaOnly?Comparison.GammaOnly:Comparison.FullHdr});}
    async Task Start(RunningApp app,GameProfile? profile,bool useCurrentTone=false,bool followDisplay=false){
        if(busy){Status.Text="Display check in progress. Try again shortly.";return;}busy=true;
        try{
            if(cameraActive){Status.Text="Conversion paused while camera is open.";return;}
            if(PowerPolicy.Pauses(Preferences,ReadVideoPower())){Status.Text="Game conversion paused by power settings.";return;}
            Stop();if(profile?.ConversionAllowed==false)throw new InvalidOperationException("HDR conversion is disabled for this profile.");if(display==null)throw new InvalidOperationException("Select an HDR display");
            if(!Preferences.CustomConversionEnabled)throw new InvalidOperationException("Custom game conversion is disabled in Settings");
            if(ProfilePolicy.IsMediaProcess(app.ProcessName))throw new InvalidOperationException("Browser and media-player windows are excluded from game conversion to preserve native HDR video");
            if(PresentationWindow.MonitorFromWindow(app.Handle,2)!=display.HMonitor)throw new InvalidOperationException("Select the display containing the game before conversion");
            if(Preferences.Profiles.Any(p=>!string.IsNullOrWhiteSpace(p.Launcher)&&(p.Launcher.Equals(app.Path,StringComparison.OrdinalIgnoreCase)||p.Launcher.Equals(app.ProcessName+".exe",StringComparison.OrdinalIgnoreCase)))){Status.Text="Waiting for the game window after launcher handoff.";return;}
            var info=inspector.Check(app.Path,true);
            var path=info.Capture(profile,useCurrentTone);
            if(info.Requested(profile)){
                StartAdvanced(app,profile!);return;
            }
            if(path==ProcessingPath.Bypass&&info.ProtectHdr){
                Status.Text=info.ExternalHdr||info.SourceUnavailable?info.Reason:"Game HDR is configured. SDR conversion is blocked.";
                RefreshEngineSummary();return;
            }
            if(path==ProcessingPath.Bypass){
                Status.Text=$"{profile?.Name} · {ProfilePolicy.Classify(profile)} · original game preserved. HDR correction requires a confirmed HDR source and enabled correction.";
                State.Text="Bypassed · no capture";return;
            }
            startingWindow=app.Handle;
            int revision=sessionRevision;ConversionToggle.IsEnabled=false;PatternButton.IsEnabled=false;ConversionCaption.Text=path==ProcessingPath.CorrectHdr?"Starting HDR correction…":"Starting SDR → HDR…";
            desktop.Restore();
            if(followDisplay){
                if(!HdrDisplay.Active(display)){Stop();return;}
                requests.Set("conversion",true,DateTimeOffset.UtcNow);
            }
            else{requests.Set("conversion",true,DateTimeOffset.UtcNow);await WaitForHdr();}
            if(revision!=sessionRevision||closing)return;
            if(inspector.Check(app.Path,true).Capture(profile,useCurrentTone)!=path||!PresentationWindow.IsWindow(app.Handle)){
                Stop();Status.Text="Game or source settings changed during HDR activation. Recheck the selected game.";return;
            }
            if(!smokeMode&&CameraInUse()){cameraActive=true;Stop();RestoreOwnedHdr();return;}
            PrepareToneForStart(profile,useCurrentTone);
            if(profile?.Mode==ConversionMode.GammaOnly)SetTone(CurrentTone() with{Comparison=Comparison.GammaOnly});
            else if(useCurrentTone&&CurrentTone().Comparison!=Comparison.FullHdr)SetTone(CurrentTone() with{Comparison=Comparison.FullHdr});
            output=new PresentationWindow{Width=800,Height=600,KeepGameVisible=Preferences.OverlayCompatibility};output.ConfigureRecording(Preferences.ExternalCapture,Preferences.DesktopCaptureOnly);
            long luid=((long)display.AdapterLuid.HighPart<<32)|display.AdapterLuid.LowPart;
            renderSourceWhite=SourceWhite();
            engine=new GpuPipeline(output.Handle,800,600,luid,preferHdr10:PanelTarget.PreferHdr10);
            sessionPath=path;targetWindow=app.Handle;targetSession=app.Session;activeProfile=profile;
            SendTone(CurrentTone());
            if(profile!=null)profile.LastUsed=DateTimeOffset.UtcNow;
            if(smokeMode&&Forms.Control.FromHandle(targetWindow) is Forms.Form fixture)engine.CaptureFixture(fixture);
            else engine.Capture(targetWindow);
            if(followDisplay)engine.SetEnabled(PresentationWindow.GetForegroundWindow()==targetWindow);
            ApplyTone();
            bool native=path==ProcessingPath.CorrectHdr;
            ConversionToggle.Content=native?"Original HDR":"SDR";
            ConversionToggle.ToolTip="Stop processing and restore the original game";
            ConversionCaption.Text=native?"HDR correction · SDR conversion bypassed":"SDR → HDR session ready. Return to the game for converted output.";
            Status.Text=$"Capturing {app.ProcessName}. Return to the game to show the HDR surface.";
        }catch(Exception ex){Stop();RestoreOwnedHdr();Report(ex);}finally{busy=false;ConversionToggle.IsEnabled=true;PatternButton.IsEnabled=true;FinishPresetCycle();}
    }
    async void StartPatterns(object sender,RoutedEventArgs e){if(busy)return;busy=true;try{Stop();int revision=sessionRevision;ConversionToggle.IsEnabled=false;PatternButton.IsEnabled=false;desktop.Restore();requests.Set("conversion",true,DateTimeOffset.UtcNow);await WaitForHdr();if(revision!=sessionRevision||closing)return;output=new PresentationWindow{Width=900,Height=600};if(display!=null)output.Location=new(display.MonitorBounds.Left+60,display.MonitorBounds.Top+60);output.ConfigureRecording(Preferences.ExternalCapture,Preferences.DesktopCaptureOnly);engine=new GpuPipeline(output.Handle,900,600,display==null?0:((long)display.AdapterLuid.HighPart<<32)|display.AdapterLuid.LowPart);renderSourceWhite=SourceWhite();SendTone(CurrentTone());patternMode=true;output.Show();ConversionToggle.Content="Stop HDR test patterns";ConversionCaption.Text="HDR test pattern session";Status.Text="HDR patterns · fixed patches in nits: 0, 1, 10, 80, 100, 200, 400, 600, 800, 1000, 1400, 2000. Use the registered emergency shortcut to close it.";}catch(Exception ex){Stop();RestoreOwnedHdr();Report(ex);}finally{busy=false;ConversionToggle.IsEnabled=true;PatternButton.IsEnabled=true;}}
    void StopClicked(object sender,RoutedEventArgs e){BlockSession();Stop();Status.Text="Original game presentation restored. Automatic processing paused for this game session.";}
    void Stop(){bool wasAdvanced=advancedSession.Pid!=0;advancedSession.Stop();DismissNotice();announced=false;diagnosticTick=lastPresentCount=0;presentRate="";ReleaseMenuShortcut();if(paused||closing||!IsActive)menuOpen=false;sessionRevision++;output?.Hide();engine?.Dispose();engine=null;sessionPath=ProcessingPath.ReconstructSdr;output?.Dispose();output=null;targetWindow=0;targetSession=0;activeProfile=null;patternMode=false;if(wasAdvanced){UpdateLabels();DrawGraph();}requests.Set("conversion",false,DateTimeOffset.UtcNow);State.Text="Original game · conversion off";ConversionToggle.Content="HDR";ConversionToggle.ToolTip="Turn SDR-to-HDR game conversion on";ConversionCaption.Text="Conversion off · original presentation. Windows HDR is managed separately.";}
    public void FailSafe(){
        generation++;overrideUntil=default;videoCandidates.Clear();launcherSeen.Clear();handoffUntil=default;localOpen=false;localSession=null;localPlaying=false;videoSession++;powerPolicy=new();paused=manualSuppressed=true;requests.Clear();feeds.Clear();lastPlaying.Clear();
        Status.Text="Emergency pause · use Resume automation in Settings.";
        foreach(Action action in new Action[]{Stop,desktop.Restore,RestoreOwnedHdr})try{action();}catch(Exception e){Report(e);}
        windowSafe=false;plotted=default;DrawColorCurve();
        DesktopState.Text="Emergency pause · "+desktop.Status;SyncVideoState();
    }
    void Emergency(object sender,RoutedEventArgs e)=>FailSafe();
    void FastTick(object? sender,EventArgs e){
        if(advancedSession.Pid!=0&&!paused&&!closing)advancedSession.KeepAlive();
        if(engine==null||output==null||topologyDirty&&!output.Visible)return;
        try{
            if(engine.ExtendedRangeDetected&&sessionPath==ProcessingPath.ReconstructSdr){
                BlockSession();
                Stop();
                Status.Text="Repeated brightness above SDR white. Processing paused for this session. Check the game’s HDR mode and Windows SDR white before restarting.";
                return;
            }
            if(engine.Error!=null||engine.TargetClosed||!patternMode&&!PresentationWindow.IsWindow(targetWindow)){string reason=engine.Error??"Target closed";Stop();Status.Text=reason;retryAfter=DateTime.UtcNow.AddSeconds(10);return;}
            if(patternMode)engine.DrawPattern(PatternChoice.SelectedIndex+1);
            else{var foreground=PresentationWindow.GetForegroundWindow();bool menuFocused=menuOpen&&IsActive;FollowMenuTarget();bool eligible=(foreground==targetWindow||menuFocused||recording.IsCaptureTool(foreground,!Preferences.ExternalCapture||Preferences.DesktopCaptureOnly))&&!PresentationWindow.IsIconic(targetWindow)&&display!=null&&PresentationWindow.MonitorFromWindow(targetWindow,2)==display.HMonitor;engine.SetEnabled(eligible);
                bool wasVisible=output.Visible;
                output.Place(targetWindow,eligible&&engine.HasProcessedFrame);
                if(!announced&&foreground==targetWindow&&output.Visible&&engine.HasFreshFrame){
                    announced=true;passthroughSession=0;
                    NotifyHdr(sessionPath==ProcessingPath.CorrectHdr?"HDR correction":CurrentTone().Comparison==Comparison.GammaOnly?"SDR gamma":PresetPicker.SelectedItem as string??"Custom");
                }
                if(wasVisible!=output.Visible)Log.DebugRateLimited("game-visibility",$"Game output visible {output.Visible}, focused {foreground==targetWindow}, menu {menuFocused}",TimeSpan.FromSeconds(1));}
            long now=Environment.TickCount64;
            if(now-diagnosticTick>=1000){
                var count=engine.FrameCounts.Presented;
                presentRate=diagnosticTick>0&&count>lastPresentCount?$" · AnyHDR {(count-lastPresentCount)*1000d/(now-diagnosticTick):0.#} fps":"";
                diagnosticTick=now;lastPresentCount=count;
                if(IsVisible)Diagnostics.Text=engine.Metrics;
            }
            State.Text=engine.HasFreshFrame&&(patternMode||output.Visible)?(patternMode?"HDR test pattern presenting":(Comparison)Compare.SelectedItem switch{Comparison.Original=>sessionPath==ProcessingPath.CorrectHdr?"Original HDR comparison":"Original SDR comparison",Comparison.GammaOnly=>"Gamma only · source white",_=>sessionPath==ProcessingPath.CorrectHdr?"HDR correction · presenting":"Converted HDR · presenting"})+presentRate:"Capture ready · output hidden / waiting";
        }catch(Exception ex){Stop();Report(ex);}
    }
    readonly HashSet<nint> launcherSeen=[];
    DateTimeOffset handoffUntil;
    void TrackHandoff(List<RunningApp> apps){
        var now=DateTimeOffset.UtcNow;
        var launchers=apps.Where(a=>Preferences.AutomaticManagement&&Preferences.Profiles.Any(p=>ProfilePolicy.RequestsWindowsHdr(p,Preferences.SyncWindows)&&!string.IsNullOrWhiteSpace(p.Launcher)&&(System.IO.Path.IsPathRooted(p.Launcher)?string.Equals(p.Launcher,a.Path,StringComparison.OrdinalIgnoreCase):string.Equals(p.Launcher,a.ProcessName+".exe",StringComparison.OrdinalIgnoreCase)))).Select(a=>a.Handle).ToHashSet();
        if(!manualSuppressed&&launchers.Except(launcherSeen).Any())handoffUntil=now.AddSeconds(45);
        launcherSeen.IntersectWith(launchers);launcherSeen.UnionWith(launchers);
        requests.Set("launcher-handoff",Preferences.AutomaticManagement&&!manualSuppressed&&now<handoffUntil,now);
        requests.Set("timed-override",now<overrideUntil,now);
    }
    bool? previousAc;
    bool refreshRtx;
    bool batteryDisplayBlocked;
    DateTime powerStableAt;
    bool CanRequestDisplay=>!cameraActive&&!PowerBlocked&&!manualSuppressed&&!batteryDisplayBlocked&&DateTime.UtcNow>=powerStableAt;
    async Task Tick(List<RunningApp>? testApps=null){
        if(busy||closing)return;ShowPower(ReadVideoPower());if(display==null)return;if(paused){if(hdrOwned)try{RestoreOwnedHdr();}catch(Exception ex){Report(ex);}return;}int epoch=generation;busy=true;RunningApp? startApp=null;GameProfile? startProfile=null;
        try{
            if(topologyDirty){
                var next=new MonitorManager().EnumerateMonitors().FirstOrDefault(m=>m.MonitorDevicePath==DisplayKey);
                if(next==null){
                    Stop();manualSuppressed=true;windowSafe=false;
                    DesktopState.Text=Status.Text="Display disconnected. Reconnect and refresh displays.";
                    desktop.Restore();return;
                }
                if(next.AdapterLuid.LowPart!=display.AdapterLuid.LowPart||next.AdapterLuid.HighPart!=display.AdapterLuid.HighPart||next.HMonitor!=display.HMonitor)Stop();
                display=next;sdrReferences.Remove(DisplayKey);refreshRtx=true;topologyDirty=false;RefreshPanel();if(PanelTarget.Method!=ColorMethod.Fixed)SyncDesktop();if(engine!=null)SendTone(CurrentTone());
            }
            if(!smokeMode){
                bool wasCameraActive=cameraActive;
                cameraActive=CameraInUse();
                if(wasCameraActive&&!cameraActive)Status.Text="Camera closed · normal HDR policy resumed";
                if(cameraActive){
                    if(engine!=null||advancedSession.Pid!=0)Stop();
                    desktop.Restore();
                    RestoreOwnedHdr();
                    Status.Text="Camera open · gamma and HDR processing paused";
                }
            }
            var apps=testApps??await Task.Run(EnumerateApps);if(closing||paused||generation!=epoch)return;RefreshRunning(apps);FollowMenuTarget();
            var power=ReadVideoPower();
            if(power.OnAc is bool ac){
                if(previousAc.HasValue&&previousAc!=ac){powerStableAt=DateTime.UtcNow.AddSeconds(3);refreshRtx=true;}
                if(refreshRtx&&DateTime.UtcNow>=powerStableAt){
                    rtxAvailable=GpuPipeline.HasRtxAdapter();refreshRtx=false;
                    power=power with{HasRtxAdapter=rtxAvailable};
                }
                if(ac)batteryDisplayBlocked=false;
                previousAc=ac;
            }
            try{await RefreshBrowserPlayback(epoch);}catch(Exception ex){Log.DebugRateLimited("media-sessions",ex.Message,TimeSpan.FromSeconds(30));}
            if(closing||paused||generation!=epoch)return;
            var foreground=apps.FirstOrDefault(a=>a.Handle==PresentationWindow.GetForegroundWindow());
            var profile=foreground==null?null:ProfilePolicy.Select(Preferences.Profiles,foreground.Path,foreground.ProcessName);
            if(engine!=null&&!patternMode&&apps.FirstOrDefault(a=>a.Handle==targetWindow) is {} capturing
                &&inspector.Check(capturing.Path).Capture(ProfileFor(capturing),true)!=sessionPath)Stop();
            string videoInfo=UpdateVideos(power);nativeGame=apps.Any(a=>ProfileFor(a)!=null&&inspector.Check(a.Path).ProtectHdr||ProfilePolicy.Select(Preferences.Profiles,a.Path,a.ProcessName)?.Mode==ConversionMode.NativeHdrPassthrough||ProfilePolicy.IsHdr(ProfilePolicy.Classify(ProfilePolicy.Select(Preferences.Profiles,a.Path,a.ProcessName))));
            if(engine!=null&&foreground?.Handle==targetWindow&&
                (profile?.Mode is ConversionMode.Disabled or ConversionMode.NativeHdrPassthrough||profile?.ConversionAllowed==false||
                 (sessionPath==ProcessingPath.CorrectHdr?!ProfilePolicy.ConfirmedHdr(ProfilePolicy.Classify(profile)):ProfilePolicy.IsHdr(ProfilePolicy.Classify(profile)))))Stop();
            bool active=HdrDisplay.Active(display);
            if(PowerPolicy.Pauses(Preferences,power)&&engine!=null)Stop();
            if(!smokeMode&&!CrashRecovery.Interrupted&&DateTime.UtcNow>=powerStableAt&&DateTime.UtcNow>=pendingHdrUntil)
                active=ApplyPower(power,active);
            ObserveGammaDisplay(active);
            if(active)pendingHdrUntil=default;
            if((hdrOwned||lastHdrObserved==true)&&!active&&DateTime.UtcNow>=pendingHdrUntil){
                // Only classify an OS power transition when we owned the change.
                batteryDisplayBlocked=!manualSuppressed&&power.OnAc==false&&(DateTime.UtcNow<powerStableAt||powerPolicy.Restricted);
                if(hdrOwned&&!smokeMode)CrashRecovery.ClearHdr();
                hdrOwned=false;
                if(!batteryDisplayBlocked)SuppressCurrentGames(apps);
                Stop();
                startApp=null;
                Status.Text=batteryDisplayBlocked?"Windows disabled HDR on battery. Waiting for AC.":"Windows HDR was disabled externally. Automatic activation paused.";
            }
            UpdateLaunchRequest(apps,active);
            if(!hdrOwned)requests.ClearHolds();
            bool wanted=requests.WantsHdr(DateTimeOffset.UtcNow,Preferences.GameReturnSeconds,Preferences.DeactivationSeconds);
            if(requests.Owners.Length>0&&!active&&CanRequestDisplay&&!CrashRecovery.Interrupted)EnsureHdr();else if(!wanted&&DateTime.UtcNow>=powerStableAt)RestoreOwnedHdr();
            active=HdrDisplay.Active(display);
            if(active)pendingHdrUntil=default;
            if((engine!=null||advancedSession.Pid!=0)&&!active)Stop();
            if(foreground!=null&&profile!=null&&!OnDisplay(foreground))
                Status.Text="This game is on another monitor. Select its display in Game conversion.";
            if(!cameraActive)NotifyPassthrough(apps,foreground,profile,active);
            UpdateAdvanced(apps,foreground,active&&!PowerPolicy.Pauses(Preferences,power));
            RefreshEngineCard();RefreshEngineSummary();
            startApp=advancedSession.Pid!=0||PowerPolicy.Pauses(Preferences,power)?null:ChooseConversion(apps,foreground,active);
            if(startApp!=null)startProfile=ProfileFor(startApp);
            else if(active&&engine==null&&advancedSession.Pid==0&&profile is {AutoActivate:true,Mode:ConversionMode.Automatic,Source:SourceStatus.Unknown or SourceStatus.ProbableSdr})
                ConversionCaption.Text="Windows HDR on · source unconfirmed. In Profiles, confirm SDR or select SDR to HDR after checking the game.";

            if(engine!=null&&DisplayConfig.TryGetSdrWhiteLevelNits(display.DeviceName) is double white&&white>=40&&white<=1000){if(Math.Abs(white-renderSourceWhite)>.01){Log.Info($"Game SDR white changed from {renderSourceWhite} to {white}");renderSourceWhite=white;SendTone(CurrentTone());UpdateLabels();DrawGraph();}}
            // Conservative native/browser bypass: device-wide gamma cannot isolate native HDR video.
            ApplyDesktop();
            SyncVideoState();BrowserStatus.Text=$"{videoInfo}\nRequest owners: {string.Join(", ",requests.Owners.DefaultIfEmpty("none"))}";
            TemporaryButton.Content=PreparingHdr?"End temporary HDR":"Keep HDR on for 10 minutes";
            RefreshDisplayInfo();
            lastHdrObserved=HdrDisplay.Active(display);
            if(trayState!=null)trayState.Text=$"Windows HDR {(lastHdrObserved==true?"on":"off")} · {activeProfile?.Name??(engine==null?"idle":"manual conversion")}";
        }catch(Exception ex){if(engine!=null||advancedSession.Pid!=0)Stop();Report(ex);}finally{busy=false;}
        if(startApp!=null&&epoch==generation&&!paused&&PresentationWindow.IsWindow(startApp.Handle))await Start(startApp,startProfile,followDisplay:true);
    }
    static bool IsBrowser(string name)=>BrowserPolicy.Identify(name)!=null;
    static bool Matches(GameProfile p,RunningApp a)=>ProfilePolicy.Matches(p,a.Path,a.ProcessName);
    DateTime gammaStableAt; int gammaRetries;
    bool? gammaHdrState;
    void ObserveGammaDisplay(bool active){
        if(gammaHdrState==active)return;
        Log.Info($"Windows HDR observed {active}, owned {hdrOwned}, requests {string.Join(", ",requests.Owners)}");
        gammaHdrState=active;gammaRetries=active?2:0;desktop.Invalidate();topologyDirty=true;
        gammaStableAt=DateTime.UtcNow.AddMilliseconds(650);
    }
    void RestoreOwnedHdr(){if(hdrOwned&&display!=null&&(closing||cameraActive||requests.Owners.Length==0)){if(!HdrDisplay.Active(display)&&DateTime.UtcNow<pendingHdrUntil)return;if(HdrDisplay.Active(display))HdrDisplay.Set(display,false);if(HdrDisplay.Active(display))throw new IOException("HDR restoration pending");pendingHdrUntil=default;lastHdrObserved=false;desktop.Invalidate();hdrOwned=false;if(!smokeMode)CrashRecovery.ClearHdr();}}
    void HdrOn(object sender,RoutedEventArgs e){try{if(cameraActive){Status.Text="HDR paused while camera is open.";return;}if(display==null||paused||CrashRecovery.Interrupted)return;HdrDisplay.Set(display,true);if(!HdrDisplay.Active(display))throw new IOException("Waiting for HDR activation");lastHdrObserved=true;videoHeld=false;ObserveGammaDisplay(true);hdrOwned=false;if(!smokeMode)CrashRecovery.ClearHdr();batteryDisplayBlocked=false;manualSuppressed=false;ApplyDesktop();RefreshDisplayInfo();}catch(Exception ex){Report(ex);}}
    void HdrOff(object sender,RoutedEventArgs e){try{if(CrashRecovery.Interrupted)return;generation++;Stop();desktop.Restore();if(display!=null){HdrDisplay.Set(display,false);if(HdrDisplay.Active(display))throw new IOException("Waiting for Windows HDR to turn off");}pendingHdrUntil=default;lastHdrObserved=false;ObserveGammaDisplay(false);hdrOwned=false;if(!smokeMode)CrashRecovery.ClearHdr();SuppressCurrentGames(libraryApps);RefreshDisplayInfo();ApplyDesktop();}catch(Exception ex){Report(ex);}}
    void RestoreState(object sender,RoutedEventArgs e){
        try{
            if(display==null)return;
            desktop.Restore();
            Preferences.DisabledDesktopDisplays.Add(DisplayKey);
            SyncDesktop();ApplyDesktop();Save();
        }catch(Exception ex){Report(ex);}
    }
    void StartupChanged(object sender,RoutedEventArgs e){try{StartupRegistration.Set(RunStartup.IsChecked==true);Preferences.StartupRequested=StartupRegistration.Enabled;Save();}catch(Exception ex){Report(ex);}RunStartup.IsChecked=StartupRegistration.Enabled;}
    void OptionsChanged(object sender,RoutedEventArgs e){
        if(initializing)return;
        try{
            if(sender==StartMinimized||sender==TrayMinimize||sender==TrayClose){
                Preferences.StartMinimized=StartMinimized.IsChecked==true;
                Preferences.MinimizeToTray=TrayMinimize.IsChecked==true;
                Preferences.CloseToTray=TrayClose.IsChecked==true;
                Save();return;
            }
            if(!int.TryParse(ActivationDelay.Text,out int activation)||activation<0||activation>30)throw new ArgumentException("Activation delay must be 0–30 seconds");
            bool wasAutomatic=Preferences.AutomaticManagement,wasConversion=Preferences.CustomConversionEnabled;
            Preferences.YouTubeCompanion=Companion.IsChecked==true;
            Preferences.StartMinimized=StartMinimized.IsChecked==true;Preferences.MinimizeToTray=TrayMinimize.IsChecked==true;Preferences.CloseToTray=TrayClose.IsChecked==true;
            Preferences.AutomaticManagement=AutomationEnabled.IsChecked==true;Preferences.CustomConversionEnabled=ConversionEnabled.IsChecked==true;Preferences.ActivationSeconds=activation;
            if(!Preferences.AutomaticManagement||!Preferences.YouTubeCompanion)feeds.Clear();
            if(!Preferences.AutomaticManagement){lastPlaying.Clear();localOpen=false;localSession=null;}
            UpdateVideos(ReadVideoPower());
            SyncVideoState();
            if(!Preferences.CustomConversionEnabled||!Preferences.AutomaticManagement&&wasAutomatic&&activeProfile!=null)Stop();
            if(trayAutomation!=null)trayAutomation.Checked=Preferences.AutomaticManagement;if(trayConversion!=null)trayConversion.Checked=Preferences.CustomConversionEnabled;
            if(!paused&&(Preferences.AutomaticManagement&&!wasAutomatic||Preferences.CustomConversionEnabled&&!wasConversion)){stoppedSessions.Clear();manualSuppressed=false;}
            Save();
        }catch(Exception ex){Report(ex);}
    }
    void ResetTone(object sender,RoutedEventArgs e){Preferences.HiddenLooks.Clear();RefreshLooks();SetTone(TonePresets.Natural);ApplyTone();Save();}
    void ResetDesktop(object sender,RoutedEventArgs e){try{if(display==null&&!smokeMode)return;SelectDesktop(0);}catch(Exception ex){Report(ex);}}
    async void OpenLocalVideo(object sender,RoutedEventArgs e){
        if(paused){Status.Text="Use Resume automation before opening a video.";return;}
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="MP4 / MOV video|*.mp4;*.mov;*.m4v"};if(dialog.ShowDialog()!=true)return;
        await StartLocalPlayback(dialog.FileName,sender==PlayEdge);
    }
    async Task StartLocalPlayback(string path,bool edge){
        int epoch=generation,token=++videoSession;
        try{
            var (transfer,video)=await Task.Run(()=>{using var file=File.OpenRead(path);var t=VideoMetadata.Read(file,out bool v);return (t,v);});
            if(paused||closing||epoch!=generation||token!=videoSession)return;
            localOpen=Preferences.AutomaticManagement&&Preferences.LocalVideo!=BrowserMode.Manual;
            localPlaying=localOpen;
            localSession=null;
            localTransfer=transfer;
            localHasVideo=video;
            edgeId=edge?Guid.NewGuid().ToString("N")[..12]:null;
            edgeDeadline=DateTime.UtcNow.AddSeconds(15);
            // An explicit file open starts a new session even when the previous one was manually stopped.
            if(localOpen&&video){videoHeld=false;ObservePlayback(true,DateTimeOffset.UtcNow,WantsLocal(ReadVideoPower()));}
            bool request=CanRequestDisplay&&!videoHeld&&WantsLocal(ReadVideoPower());
            requests.Set("local-video",request,DateTimeOffset.UtcNow);
            if(video&&localPlaying){videoRisk=true;ObserveGammaPlayback(true,Environment.TickCount64);adaptiveVideoRisk=true;ApplyDesktop();}
            if(request){
                desktop.Restore();
                await WaitForHdr();
                if(token!=videoSession||epoch!=generation||paused||closing)return;
            }
            if(edge){
                using var player=LaunchEdgeVideo(path,edgeId!);
            }else{
                var player=Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
                if(player!=null&&localOpen)_ = FollowPlayer(player,token);else player?.Dispose();
            }
            Status.Text=$"Video transfer metadata: {transfer}. "+(request?"Windows HDR ready.":
                manualSuppressed?"Use Resume automation to allow automatic HDR.":
                !Preferences.AutomaticManagement?"Automatic HDR is off. Enable it under Video.":"Opened with the current display mode.");
        }catch(Exception ex){if(epoch==generation&&token==videoSession){EndLocalVideo(this,new());Report(ex);}}
    }
    bool localOpen,localPlaying,localHasVideo;
    bool WantsLocal(VideoPower power)=>localOpen&&localPlaying&&BrowserPolicy.LocalFile(Preferences,localTransfer,power,edgeId!=null,localHasVideo);
    string? localSession;
    VideoTransfer localTransfer;
    int videoSession;
    async Task FollowPlayer(Process player,int token){
        try{using(player)await player.WaitForExitAsync();if(token==videoSession&&!closing&&localSession==null)EndLocalVideo(this,new());}catch(Exception ex){Log.Info(ex.Message);}
    }
    void EndLocalVideo(object sender,RoutedEventArgs e){localOpen=localPlaying=false;localSession=edgeId=null;videoSession++;requests.Set("local-video",false,DateTimeOffset.UtcNow);Status.Text="Local video HDR request released.";}
    async Task<BrowserReply> OnBrowserSignal(BrowserSignal signal){
        if(paused||closing||!Preferences.AutomaticManagement||!Preferences.YouTubeCompanion||display==null)
            return new(false,"Unknown",paused?"Emergency pause. Resume automation in AnyHDR.":"Enable automatic HDR management and the YouTube companion option in AnyHDR.");
        var now=DateTimeOffset.UtcNow;
        if(feeds.Count>=32&&!feeds.ContainsKey(signal.Session)&&feeds.Values.All(feed=>now-feed.At<=TimeSpan.FromSeconds(90)))
            return new(false,"Unknown","Too many companion sessions; wait for expired sessions to clear");
        if(signal.Site=="video"&&signal.Tabs==0&&signal.Items is {Length:0})feeds.Remove(signal.Session);
        else feeds[signal.Session]=(signal,now);
        try{
            UpdateVideos(ReadVideoPower());
            if(videoRisk||AdaptiveDesktop||desktop.OwnsRestoration||PanelTarget.Method!=ColorMethod.Fixed)ApplyDesktop();
            if(BrowserHdrRequested()&&CanRequestDisplay&&!CrashRecovery.Interrupted&&lastHdrObserved!=true){
                await WaitForHdr();
                ApplyDesktop();
            }
            bool active=HdrDisplay.Active(display);
            var refresh=active&&!manualSuppressed&&requests.Owners.Contains("native-video")
                ?signal.Expand().Where(tab=>tab.NativeHdrAvailable&&tab.Transfer=="sdr"&&BrowserPolicy.Video(Preferences,tab,ReadVideoPower())=="native-video").Select(tab=>tab.Tab).ToArray():null;
            var playing=signal.Expand().Where(v=>v.Playing).ToArray();
            string evidence=playing.Length==1?playing[0].Transfer:"unknown";
            string note=manualSuppressed||videoHeld?"HDR was turned off manually. Choose Resume automation in AnyHDR.":
                active?"Windows HDR ready. NVIDIA enhancement is unverified.":
                playing.Length==0?"Waiting for video playback.":VideoGuidance();
            return new(active,evidence,note,refresh,active?ProbeRefresh(signal):null);
        }catch(OperationCanceledException){return new(false,"Unknown","HDR request was canceled.");}
        catch(Exception ex){Report(ex);return new(false,"Unknown",ex.Message);}
    }
    void RecoverDisplay(object sender,RoutedEventArgs e){
        if(!CrashRecovery.Interrupted){Status.Text="No interrupted display changes.";return;}
        try{
            CrashRecovery.Recover(keepCurrentHdr:ReferenceEquals(sender,KeepCurrentHdr));
            RecoveryOptions.Visibility=Visibility.Collapsed;
            desktop.Invalidate();
            gammaHdrState=lastHdrObserved=null;
            topologyDirty=true;
            SyncDesktop();
            ApplyDesktop();
            Status.Text="Display recovered. Desktop correction follows the selected curve when Windows HDR is on.";
            _=Tick();
        }catch(Exception ex){Report(ex);}
    }
    List<RunningApp> libraryApps=[];
    List<Choice> libraryRows=[];
    GameProfile? SelectedProfile=>(Profiles.SelectedItem as Choice)?.Profile;
    void SelectProfile(GameProfile? profile){
        Profiles.SelectedItem=libraryRows.FirstOrDefault(row=>ReferenceEquals(row.Profile,profile));
    }
    void UpdateLibraryRows(List<RunningApp> apps){
        var rows=Preferences.Profiles.Where(p=>!ProfilePolicy.IsWallpaper(p.Executable)&&!ProfilePolicy.SystemUtility(System.IO.Path.GetFileNameWithoutExtension(p.Executable))).Select(profile=>{
            var app=apps.FirstOrDefault(a=>Matches(profile,a));
            var game=library.FirstOrDefault(g=>g.Includes(app?.Path??profile.Executable));
            return new Choice(profile.Name,app?.Path??game?.Executable??profile.Executable,game?.Store??"Profile",app,profile);
        }).OrderByDescending(row=>row.App!=null).ThenBy(row=>row.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        libraryApps=apps;
        if(rows.SequenceEqual(libraryRows)&&Profiles.ItemsSource!=null)return;
        var selected=SelectedProfile;
        libraryRows=rows;Profiles.ItemsSource=rows;
        SearchProfiles(this,null!);
        if(selected!=null)SelectProfile(selected);
    }
    void RefreshProfileList(){
        var selected=SelectedProfile;
        Profiles.SelectedIndex=-1;Profiles.ItemsSource=null;UpdateLibraryRows(libraryApps);
        if(selected!=null)SelectProfile(selected);
    }
    void ProfileWindowsHdrChanged(object sender,RoutedEventArgs e){
        if(SelectedProfile is not GameProfile profile)return;
        profile.WindowsHdrOnLaunch=ProfileWindowsHdr.IsChecked==true;
        Save();
        _ = Tick();
    }
    void ProfileChanged(object sender,SelectionChangedEventArgs e){
        var p=SelectedProfile;
        ProfileMode.IsEnabled=ProfileAuto.IsEnabled=ProfileWindowsHdr.IsEnabled=p!=null;
        ProfileAuto.IsChecked=p?.AutoActivate==true;
        ProfileWindowsHdr.IsChecked=ProfilePolicy.RequestsWindowsHdr(p,Preferences.SyncWindows);
        RefreshGameSource(p);RefreshEngineCard();
        if(p==null)return;if(Pages.SelectedItem==ProfilesPage&&engine==null&&advancedSession.Pid==0){Preferences.SelectedGame=p.Executable;RunningApps.SelectedItem=RunningApps.Items.Cast<RunningApp>().FirstOrDefault(a=>Matches(p,a));Save();}Evidence.Text="";ProfileName.Text=p.Name;ProfileExe.Text=p.Executable;LauncherExe.Text=p.Launcher;ProfileAlternates.Text=string.Join(Environment.NewLine,p.AlternateExecutables);ProfileMode.SelectedItem=p.Mode;if(Pages.SelectedItem==ProfilesPage&&(engine==null&&advancedSession.Pid==0||activeProfile==p))SetTone(p.Tone);if(engine!=null&&activeProfile==p){if(p.Mode==ConversionMode.GammaOnly)SetTone(p.Tone with{Comparison=Comparison.GammaOnly});SendTone(CurrentTone());}}
    void SaveProfile(object sender,RoutedEventArgs e){if(RunningApps.SelectedItem is not RunningApp a)return;var existing=ProfilePolicy.Select(Preferences.Profiles,a.Path,a.ProcessName);if(existing!=null){existing.SavedTone=existing.Tone=CurrentTone();Save();Status.Text="Updated saved tuning.";return;}var p=new GameProfile{Name=a.ProcessName,Executable=GameLibrary.ProfilePath(a.Path),Mode=ConversionMode.ForceSdrToHdr,Tone=CurrentTone()};Preferences.Profiles.Add(p);if(targetWindow==a.Handle)activeProfile=p;RefreshProfileList();SelectProfile(p);Save();Status.Text="Game profile saved. Automatic activation follows the saved source setting.";}
    void NewProfile(object sender,RoutedEventArgs e){var d=new Microsoft.Win32.OpenFileDialog{Filter="Executable|*.exe",Multiselect=true};if(d.ShowDialog()!=true)return;foreach(string path in d.FileNames){if(ProfilePolicy.IsWallpaper(path))continue;string name=System.IO.Path.GetFileNameWithoutExtension(path);if(ProfilePolicy.Select(Preferences.Profiles,path,name)==null)Preferences.Profiles.Add(new(){Name=name,Executable=GameLibrary.ProfilePath(path),Tone=CurrentTone()});}RefreshProfileList();Save();RefreshApps(this,new());Status.Text="Profile saved. Launch the game and select its running window.";}
    void DesktopCustomChanged(object sender,RoutedPropertyChangedEventArgs<double> e){if(initializing)return;try{SelectCustom(Math.Round(DesktopCustom.Value,2));}catch(Exception ex){Report(ex);}}
    void UpdateProfile(object sender,RoutedEventArgs e){try{if(SelectedProfile is not GameProfile p)return;if(string.IsNullOrWhiteSpace(ProfileExe.Text)||!ProfileExe.Text.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Enter an executable path or .exe filename");if(!p.Executable.Equals(ProfileExe.Text.Trim(),StringComparison.OrdinalIgnoreCase)){p.AdvancedHdrBuild=null;p.PreferAdvancedHdr=false;}
        p.Name=ProfileName.Text.Trim();p.Executable=ProfileExe.Text.Trim();p.Launcher=LauncherExe.Text.Trim();p.AlternateExecutables=ProfileAlternates.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();var mode=(ConversionMode)ProfileMode.SelectedItem;
        p.Source=EditedGameSource(p.Source);p.Mode=mode;p.AutoActivate=ProfileAuto.IsChecked==true;if(engine==null&&advancedSession.Pid==0||activeProfile==p)p.SavedTone=p.Tone=CurrentTone();
        p.Tone=p.Tone with{Comparison=mode==ConversionMode.GammaOnly?Comparison.GammaOnly:Comparison.FullHdr};
        p.SavedTone=p.Tone;
        if(activeProfile==p&&(advancedSession.Pid!=0?!ProfileEvidence(p).Requested(p):ProfileEvidence(p).Capture(p)!=sessionPath))Stop();
        if(engine==null&&advancedSession.Pid==0||activeProfile==p){
            SetTone(p.Mode==ConversionMode.GammaOnly?p.Tone with{Comparison=Comparison.GammaOnly}:p.Tone);
            SendTone(CurrentTone());
        }
        RefreshProfileList();Save();if(!smokeMode)_=Tick();
        Status.Text=p.Mode==ConversionMode.NativeHdrCorrection&&!ProfilePolicy.ConfirmedHdr(p.Source)?
            "Saved. Confirm an HDR source before using native correction.":$"Profile saved · {EngineTitle.Text}";}catch(Exception ex){Report(ex);}}
    void DuplicateProfile(object sender,RoutedEventArgs e){if(SelectedProfile is not GameProfile p)return;Preferences.Profiles.Add(p with{Name=p.Name+" copy",AdvancedHdrBuild=null,PreferAdvancedHdr=false,AutoActivate=false,AlternateExecutables=p.AlternateExecutables.ToList()});RefreshProfileList();Save();}
    void DeleteProfile(object sender,RoutedEventArgs e){if(SelectedProfile is not GameProfile p)return;if(activeProfile==p)Stop();Preferences.Profiles.Remove(p);RefreshProfileList();Save();}
    void ImportProfiles(object sender,RoutedEventArgs e){try{var d=new Microsoft.Win32.OpenFileDialog{Filter="LumaForge settings|*.json"};if(d.ShowDialog()!=true)return;var imported=SettingsStore.Read(d.FileName);foreach(var p in imported.Profiles){p.AdvancedHdrBuild=null;p.PreferAdvancedHdr=false;p.AutoActivate=false;if(!Preferences.Profiles.Any(old=>old.Executable.Equals(p.Executable,StringComparison.OrdinalIgnoreCase)&&old.Mode==p.Mode&&old.Name==p.Name))Preferences.Profiles.Add(p);}RefreshProfileList();Save();}catch(Exception ex){Report(ex);}}
    void ExportProfiles(object sender,RoutedEventArgs e){try{var d=new Microsoft.Win32.SaveFileDialog{Filter="JSON|*.json",FileName="LumaForge-profiles.json"};if(d.ShowDialog()==true)SettingsStore.Write(d.FileName,new(){Profiles=Preferences.Profiles});}catch(Exception ex){Report(ex);}}
    void ImportLegacy(object sender,RoutedEventArgs e){try{
        string path=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Windows HDR Manager","settings.json");
        if(!File.Exists(path)){var d=new Microsoft.Win32.OpenFileDialog{Filter="Previous settings|*.json"};if(d.ShowDialog()!=true)return;path=d.FileName;}
        using var doc=JsonDocument.Parse(File.ReadAllText(path));var root=doc.RootElement;
        if(root.TryGetProperty("Gamma",out var curves))foreach(var p in curves.EnumerateObject())Preferences.DesktopGamma[p.Name]=p.Value.GetInt32() switch{0=>2.2,1=>2.4,2=>0,3=>2.6,4=>2,5=>2.3,_=>0};
        if(root.TryGetProperty("Added",out var games))foreach(var g in games.EnumerateArray()){string? exe=g.GetString();if(!string.IsNullOrEmpty(exe)&&!Preferences.Profiles.Any(p=>p.Executable.Equals(exe,StringComparison.OrdinalIgnoreCase)))Preferences.Profiles.Add(new(){Name=System.IO.Path.GetFileNameWithoutExtension(exe),Executable=exe,Mode=ConversionMode.ForceSdrToHdr});}
        if(root.TryGetProperty("VideoDelaySeconds",out var delay)){Preferences.DeactivationSeconds=Settings.ReturnDelay(Math.Max(0,delay.GetInt32()));VideoReturn.SelectedIndex=Array.IndexOf(ReturnTimes,Preferences.DeactivationSeconds);}
        RefreshProfileList();SyncDesktop();ApplyDesktop();Save();Status.Text="Imported desktop gamma, tracked games and release delay. Previous files remain unchanged; imported games require an explicit conversion mode.";
    }catch(Exception ex){Report(ex);}}
    void ExportDiagnostics(object sender,RoutedEventArgs e){try{var d=new Microsoft.Win32.SaveFileDialog{Filter="ZIP|*.zip",FileName="LumaForge-diagnostics.zip"};if(d.ShowDialog()!=true)return;using var zip=ZipFile.Open(d.FileName,ZipArchiveMode.Create);var entry=zip.CreateEntry("status.txt");using(var writer=new StreamWriter(entry.Open()))writer.WriteLine($"AnyHDR 0.1\n{DisplayInfo.Text}\n{Diagnostics.Text}\n{BrowserStatus.Text}\n{Status.Text}");string log=System.IO.Path.Combine(Log.Folder,"diagnostics.log");if(File.Exists(log))zip.CreateEntryFromFile(log,"diagnostics.log");Status.Text="Diagnostics exported locally.";}catch(Exception ex){Report(ex);}}
    async void GpuTestClicked(object sender,RoutedEventArgs e){try{Status.Text="Running GPU numerical comparisons…";string result=await Task.Run(Program.GpuTest);Status.Text=result;}catch(Exception ex){Report(ex);}}
    nint WindowMessage(nint hwnd,int msg,nint w,nint l,ref bool handled){if(msg==0x312){if(w==menuId&&menuId!=0)ToggleGameMenu();else if(w==emergencyId)FailSafe();else if(w==cycleId&&cycleId!=0)CyclePreset(this,new());else if(w==toggleId)StartConversion(this,new());handled=true;}if(msg==0x218&&w==4){generation++;Stop();try{desktop.Restore();}catch(Exception ex){Report(ex);}desktop.Invalidate();gammaHdrState=null;}if(msg==0x7E||msg==0x218&&w==18){
            // Display notifications can repeat with no change to the active output.
            // Keep a valid surface presenting while the slow tick checks adapter identity.
            topologyDirty=true;gammaStableAt=DateTime.UtcNow.AddMilliseconds(650);
            gammaHdrState=null;desktop.Invalidate();
            if(msg==0x218||display==null||targetWindow==0||PresentationWindow.MonitorFromWindow(targetWindow,2)!=display.HMonitor)
                output?.Hide();
            else try{if(!HdrDisplay.Active(display))output?.Hide();}catch{output?.Hide();}
        }return 0;}
    [DllImport("user32.dll")]static extern bool RegisterHotKey(nint hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(nint hwnd,int id);
}




