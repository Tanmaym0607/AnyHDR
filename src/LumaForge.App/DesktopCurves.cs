using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using LumaForge.Core;
using LumaForge.Engine;
using Button=System.Windows.Controls.Button;
using TextBox=System.Windows.Controls.TextBox;
namespace LumaForge.App;

public partial class MainWindow
{
    bool videoPlaying,desktopFocused,adaptiveVideoRisk;
    double SavedPreset=>Preferences.DesktopGamma.GetValueOrDefault(DisplayKey);
    DesktopCurves Curves=>Preferences.GammaProfiles.TryGetValue(DisplayKey,out var curves)?curves:
        new(Custom:SavedPreset>0?SavedPreset:2.2,Desktop:SavedPreset>0?SavedPreset:2.2);
    bool AdaptiveDesktop=>Curves.Mode==DesktopMode.Adaptive;
    static readonly int[] GammaDelays=[0,3,5,10,30,60];
    readonly System.Windows.Threading.DispatcherTimer gammaCountdownTimer=new(){Interval=TimeSpan.FromSeconds(1)};
    long gammaHoldUntil;
    bool holdProtectedVideo;
    string? holdDisplay;
    bool VideoContext=>videoPlaying||gammaHoldUntil!=0;
    string CurrentContext=>VideoContext?"Video":desktopFocused?"Desktop Screen":"App/browser";
    void EndGammaHold(){
        gammaCountdownTimer.Stop();
        gammaHoldUntil=0;
        holdProtectedVideo=false;
        GammaCountdown.Text="";
    }
    void ObserveGammaPlayback(bool playing,long now){
        if(playing||!AdaptiveDesktop)EndGammaHold();
        else if(videoPlaying&&Curves.VideoHoldSeconds is >0 and <=60){
            holdDisplay=DisplayKey;
            holdProtectedVideo=adaptiveVideoRisk||rtxVideoEligible&&Preferences.SuspendGammaForRtxVideo;
            gammaHoldUntil=now+Curves.VideoHoldSeconds*1000L;
            UpdateGammaCountdown(now);
            if(!smokeMode)gammaCountdownTimer.Start();
        }
        videoPlaying=playing;
    }
    void UpdateGammaCountdown(long now){
        if(now>=gammaHoldUntil||closing||paused||!AdaptiveDesktop||holdDisplay!=DisplayKey){
            EndGammaHold();
            return;
        }
        GammaCountdown.Text=$"Returning in {(gammaHoldUntil-now+999)/1000} s";
    }
    void GammaDelayChanged(object sender,SelectionChangedEventArgs e){
        if(initializing||!AdaptiveDesktop||GammaDelay.SelectedIndex<0)return;
        int seconds=GammaDelays[GammaDelay.SelectedIndex];
        if(seconds==Curves.VideoHoldSeconds)return;
        EndGammaHold();
        SetCurves(Curves with{VideoHoldSeconds=seconds});
    }
    readonly List<(Slider Slider,TextBox Number,Canvas Graph,System.Windows.Controls.ComboBox Picker)> editors=[];

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int GetClassNameW(nint window,System.Text.StringBuilder name,int capacity);
    void UpdateContext(){
        if(gammaHoldUntil!=0)UpdateGammaCountdown(Environment.TickCount64);
        if(!AdaptiveDesktop||VideoContext)return;
        var foreground=PresentationWindow.GetForegroundWindow();
        if(foreground==0)return;
        var name=new System.Text.StringBuilder(64);
        if(GetClassNameW(foreground,name,name.Capacity)>0)
            desktopFocused=name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }
    void SelectCustom(double value)=>SetCurves(Curves with{Mode=DesktopMode.Custom,Custom=value});
    void SetCurves(DesktopCurves curves){
        if(display==null&&!smokeMode)return;
        Preferences.GammaProfiles[DisplayKey]=curves;
        Preferences.DisabledDesktopDisplays.Remove(DisplayKey);
        try{
            SyncDesktop();
            saveTone.Stop();
            if(!smokeMode)saveTone.Start();
            ApplyDesktop();
        }catch(Exception ex){Report(ex);}
    }
    void AddDesktopModes(){
        GammaDelay.ItemsSource=GammaDelays.Select(s=>s==0?"Immediate":s==60?"1 min":s+" s").ToArray();
        gammaCountdownTimer.Tick+=(_,_)=>{
            UpdateGammaCountdown(Environment.TickCount64);
            if(gammaHoldUntil==0&&!paused&&!closing){
                try{ApplyDesktop();}catch(Exception ex){Report(ex);}
            }
        };
        foreach(var mode in new[]{DesktopMode.Custom,DesktopMode.Adaptive}){
            var button=new Button{Content=mode.ToString(),Tag=mode};
            button.Click+=(_,_)=>SetCurves(Curves with{Mode=mode});
            DesktopButtons.Children.Add(button);
        }
        foreach(string name in new[]{"Desktop Screen","Video","App/browser"}){
            int index=editors.Count;
            var panel=new StackPanel{Margin=new Thickness(4)};
            var label=new TextBlock{Text=name,FontWeight=FontWeights.SemiBold};
            var number=new TextBox{Width=74,HorizontalAlignment=System.Windows.HorizontalAlignment.Left};
            var picker=new System.Windows.Controls.ComboBox{MinWidth=145,Margin=new Thickness(0,0,4,0)};
            System.Windows.Automation.AutomationProperties.SetName(picker,name+" gamma preset");
            foreach(double preset in ToneMapping.Presets)
                picker.Items.Add(preset==0?"Windows default":preset.ToString("0.0"));
            picker.Items.Add("Custom");
            var slider=new Slider{Minimum=DefaultPosition,Maximum=6,TickFrequency=.05,SmallChange=.05,LargeChange=.1,
                IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,Margin=new Thickness(0,6,0,10)};
            var graph=new Canvas{Height=94,ClipToBounds=true,Background=DesktopCurve.Background};
            graph.SizeChanged+=DesktopSizeChanged;
            System.Windows.Automation.AutomationProperties.SetName(number,name+" gamma");
            System.Windows.Automation.AutomationProperties.SetName(slider,name+" gamma slider");
            panel.Children.Add(label);
            var row=new WrapPanel();
            row.Children.Add(picker);
            row.Children.Add(number);
            panel.Children.Add(row);
            panel.Children.Add(slider);
            panel.Children.Add(graph);
            editors.Add((slider,number,graph,picker));
            ContextCurves.Children.Add(panel);
            BindNumber(number,slider,allowDefault:true);
            picker.SelectionChanged+=(_,_)=>{
                if(initializing||!AdaptiveDesktop||picker.SelectedIndex<0)return;
                if(picker.SelectedIndex==ToneMapping.Presets.Length){
                    if(slider.Value==DefaultPosition)slider.Value=2.2;
                    number.Focus();
                    number.SelectAll();
                    return;
                }
                slider.Value=Math.Max(DefaultPosition,ToneMapping.Presets[picker.SelectedIndex]);
            };
            slider.ValueChanged+=(_,e)=>{
                if(initializing||!AdaptiveDesktop)return;
                double value=CurveGamma(e.NewValue);
                SetCurves(index switch{
                    0=>Curves with{Desktop=value},
                    1=>Curves with{Video=value},
                    _=>Curves with{App=value}
                });
            };
        }
    }
    // One extra tick below 1.00 selects Windows calibration. Persist zero for identity.
    const double DefaultPosition=.95;
    static double CurveGamma(double position)=>position<1-.001?0:Math.Round(position,2);
    void SyncCurves(){
        var curves=Curves;
        ContextCurves.Visibility=AdaptiveDesktop?Visibility.Visible:Visibility.Collapsed;
        GammaDelayPanel.Visibility=ContextCurves.Visibility;
        if(!AdaptiveDesktop||holdDisplay!=DisplayKey)EndGammaHold();
        GammaDelay.SelectedIndex=Array.IndexOf(GammaDelays,curves.VideoHoldSeconds);
        FixedDesktop.IsEnabled=!AdaptiveDesktop;
        FixedDesktop.Visibility=DesktopCurve.Visibility=CurveLabel.Visibility=AdaptiveDesktop?Visibility.Collapsed:Visibility.Visible;
        if(!AdaptiveDesktop)return;
        double[] values=[curves.Desktop,curves.Video,curves.App];
        for(int i=0;i<editors.Count;i++){
            var editor=editors[i];
            int preset=Array.IndexOf(ToneMapping.Presets,values[i]);
            editor.Picker.SelectedIndex=preset<0?ToneMapping.Presets.Length:preset;
            editor.Slider.Value=Math.Max(DefaultPosition,values[i]);
            editor.Number.Text=values[i]==0?"":values[i].ToString("0.00");
        }
        ColorHelp.Text="Video takes priority over the foreground app. Each curve applies to the whole display."+
            (values.Max()>3?" Gamma above 3 can hide shadow detail.":"");
    }
}
