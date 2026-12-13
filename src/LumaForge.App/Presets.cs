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
    void CyclePreset(object sender,RoutedEventArgs e){
        if(initializing||closing||paused||patternMode||!ConversionToggle.IsEnabled)return;
        if(sender==this&&!smokeMode&&engine==null&&!IsActive)return;
        if(CurrentTone().Comparison!=Comparison.FullHdr||WorkingProfile?.Mode==ConversionMode.GammaOnly){
            Status.Text="Choose Full HDR to cycle image presets.";return;
        }
        int count=PresetPicker.Items.Count-1;if(count==0)return;
        PresetPicker.SelectedIndex=PresetPicker.SelectedIndex>=count?0:(PresetPicker.SelectedIndex+1)%count;
    }
    void PickPreset(object sender,SelectionChangedEventArgs e){
        if(initializing||PresetPicker.SelectedItem is not string name)return;
        if(name=="Custom"){NewLook(sender,e);return;}
        if(!Looks.TryGetValue(name,out var preset))return;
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
