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
    readonly List<(Slider Slider,TextBox Number,Canvas Graph)> editors=[];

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
            var slider=new Slider{Minimum=1,Maximum=6,TickFrequency=.05,SmallChange=.05,LargeChange=.1,
                IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,Margin=new Thickness(0,6,0,10)};
            var graph=new Canvas{Height=94,ClipToBounds=true,Background=DesktopCurve.Background};
            graph.SizeChanged+=DesktopSizeChanged;
            System.Windows.Automation.AutomationProperties.SetName(number,name+" gamma");
            System.Windows.Automation.AutomationProperties.SetName(slider,name+" gamma slider");
            panel.Children.Add(label);
            panel.Children.Add(number);
            panel.Children.Add(slider);
            panel.Children.Add(graph);
            editors.Add((slider,number,graph));
            ContextCurves.Children.Add(panel);
            BindNumber(number,slider);
            slider.ValueChanged+=(_,e)=>{
                if(initializing||!AdaptiveDesktop)return;
                double value=Math.Round(e.NewValue,2);
                SetCurves(index switch{
                    0=>Curves with{Desktop=value},
                    1=>Curves with{Video=value},
                    _=>Curves with{App=value}
                });
            };
        }
    }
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
            editor.Slider.Value=values[i];
            editor.Number.Text=values[i].ToString("0.00");
        }
        ColorHelp.Text="Video takes priority over the foreground app. Each curve applies to the whole display."+
            (values.Max()>3?" Gamma above 3 can hide shadow detail.":"");
    }
}
