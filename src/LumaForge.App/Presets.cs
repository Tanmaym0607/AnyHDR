using System.Windows;
using System.Windows.Controls;
using LumaForge.Core;
namespace LumaForge.App;
public partial class MainWindow {
    static double FactoryValue(string name){
        var s=TonePresets.Natural;
        return name switch{
            "Paper white"=>s.PaperWhite,"Peak nits"=>s.PeakNits,"Highlight expansion"=>s.Expansion,
            "Highlight threshold"=>s.Threshold,"Highlight roll-off"=>s.RollOff,"Midtone brightness"=>s.Midtone,
            "Shadow detail"=>s.Shadow,"Contrast"=>s.Contrast,"Saturation"=>s.Saturation,"Black lift (nits)"=>s.BlackLift,
            "HDR intensity"=>s.Intensity,"Gamut expansion"=>s.GamutExpansion,"Correction strength"=>s.Strength,
            "Highlight desaturation"=>s.HighlightDesaturation,"Black floor (nits)"=>s.FloorNits,"HDR input white"=>s.HdrReference,
            _=>throw new ArgumentOutOfRangeException(nameof(name))
        };
    }
    void PopupChanged(object sender,RoutedEventArgs e){
        Preferences.ShowHdrPopups=ShowHdrPopups.IsChecked==true;
        if(!Preferences.ShowHdrPopups)DismissNotice();
        try{Save();}catch(Exception ex){Report(ex);}
    }
    nint startingWindow,queuedWindow;
    DateTime cycleUntil;
    int queuedSteps;
    void FinishPresetCycle(){
        startingWindow=0;
        int steps=queuedSteps;
        queuedSteps=0;
        if(engine!=null&&targetWindow==queuedWindow&&DateTime.UtcNow<cycleUntil)
            AdvancePreset(steps);
    }
    void CyclePreset(object sender,RoutedEventArgs e){
        if(initializing||closing||paused||patternMode)return;
        if(!ConversionToggle.IsEnabled||(sender==this&&!smokeMode&&engine==null&&!IsActive)){
            nint window=startingWindow!=0?startingWindow:LumaForge.Engine.PresentationWindow.GetForegroundWindow();
            if(cameraActive||window==0||startingWindow==0&&window!=candidateWindow&&
                !(RunningApps.SelectedItem is RunningApp app&&app.Handle==window&&ProfileFor(app)?.AutoActivate==true))return;
            if(window!=queuedWindow||DateTime.UtcNow>=cycleUntil)queuedSteps=0;
            queuedWindow=window;
            queuedSteps++;
            cycleUntil=DateTime.UtcNow.AddSeconds(10+Preferences.ActivationSeconds);
            return;
        }
        AdvancePreset(1);
    }
    void AdvancePreset(int steps){
        if(steps<=0||paused||closing)return;
        if(CurrentTone().Comparison!=Comparison.FullHdr||WorkingProfile?.Mode==ConversionMode.GammaOnly){
            Status.Text="Choose Full HDR to cycle image presets.";return;
        }
        var named=Enumerable.Range(0,PresetPicker.Items.Count)
            .Where(index=>PresetPicker.Items[index] is string name&&name!="Custom").ToArray();
        if(named.Length==0)return;
        int current=Array.IndexOf(named,PresetPicker.SelectedIndex);
        PresetPicker.SelectedIndex=named[(current+steps)%named.Length];
    }
    void PickPreset(object sender,SelectionChangedEventArgs e){
        if(initializing||PresetPicker.SelectedItem is not string name)return;
        if(name=="Custom"){NewLook(sender,e);return;}
        if(!Looks.TryGetValue(name,out var preset))return;
        draftLook=null;
        SetTone(preset);
        ApplyTone();Status.Text=name+" applied";
        if(engine!=null&&!patternMode&&output?.Visible==true)NotifyHdr(name);
    }
    void ResetGameGamma(object sender,RoutedEventArgs e){SetTone(CurrentTone() with{Gamma=TonePresets.Natural.Gamma});ApplyTone();}
    void ReloadTone(object sender,RoutedEventArgs e){
        var p=WorkingProfile;
        if(p==null){Status.Text="Select a saved game profile first.";return;}
        SetTone(p.SavedTone??p.Tone);ApplyTone();Status.Text="Loaded saved tone for "+p.Name;
    }
    void ResetBrowser(object sender,RoutedEventArgs e){
        if(System.Windows.MessageBox.Show(this,"Restore browser, local video and power settings to their defaults?","Restore browser defaults",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        var defaults=new Settings();initializing=true;
        try{
            GlobalMode.SelectedItem=BrowserMode.Manual;LocalMode.SelectedItem=BrowserMode.Manual;
            VideoMarkers.IsChecked=ProbeYouTube.IsChecked=Companion.IsChecked=Configured.IsChecked=false;
            ProtectRtxGamma.IsChecked=defaults.SuspendGammaForRtxVideo;
            NativeBattery.IsChecked=ProtectVideo.IsChecked=BackgroundPlayback.IsChecked=true;VideoDelay.Text="0";
        }finally{initializing=false;}
        Preferences.YouTubeCompanion=defaults.YouTubeCompanion;
        Preferences.BrowserAlwaysHdr=defaults.BrowserAlwaysHdr;
        Preferences.BrowserPlaybackHdr=defaults.BrowserPlaybackHdr;
        Preferences.DeactivationSeconds=defaults.DeactivationSeconds;
        VideoReturn.SelectedIndex=Array.IndexOf(ReturnTimes,Preferences.DeactivationSeconds);
        feeds.Clear();lastPlaying.Clear();videoCandidates.Clear();
        VideoChanged(this,e);UpdateVideos(ReadVideoPower());
    }
}
