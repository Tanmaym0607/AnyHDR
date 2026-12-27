using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using LumaForge.Core;
using LumaForge.Platform;
using Button=System.Windows.Controls.Button;
using Color=System.Windows.Media.Color;
namespace LumaForge.App;

public partial class MainWindow {
    bool windowSafe;
    ShadowState plotted;
    double curveWhite=200;
    void SdrColorsChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e){
        if(initializing||SdrColors.SelectedIndex<0||PanelTarget.Method==ColorMethod.Fixed)return;
        try{
            Preferences.DisplayTargets[DisplayKey]=PanelTarget with{SdrColors=(SdrGamut)SdrColors.SelectedIndex};
            sdrReferences.Remove(DisplayKey);SyncDesktop();ApplyDesktop();Save();
        }catch(Exception ex){Report(ex);}
    }
    void AddColorPresets(){
        AddDesktopModes();
        foreach(var method in Enum.GetValues<ColorMethod>()){
            var button=new Button{Tag=method,Content=method==ColorMethod.Fixed?"Off":method==ColorMethod.Match?"Match Windows SDR":"Adaptive"};
            button.Click+=(_,_)=>ChangeColor(method);
            GameColorButtons.Children.Add(button);
        }
    }
    void SelectDesktop(double gammaValue)=>ChangeColor(ColorMethod.Fixed,gammaValue);
    void ResetCustomGamma(object sender,RoutedEventArgs e)=>SelectCustom(2.2);
    void ChangeColor(ColorMethod method,double? value=null){
        if(display==null&&!smokeMode)return;
        try{
            if(value.HasValue){
                Preferences.GammaProfiles[DisplayKey]=Curves with{Mode=DesktopMode.Preset};
                Preferences.DisabledDesktopDisplays.Remove(DisplayKey);
                Preferences.DesktopGamma[DisplayKey]=value.Value;
            }else Preferences.DisplayTargets[DisplayKey]=PanelTarget with{Method=method};
            if(method!=ColorMethod.Fixed)sdrReferences.Remove(DisplayKey);
            desktop.Invalidate();SyncDesktop();ApplyDesktop();
            saveTone.Stop();if(!smokeMode)saveTone.Start();
        }catch(Exception e){DesktopState.Text="Correction failed · "+e.Message;Report(e);}
    }
    void BlackChanged(object sender,RoutedPropertyChangedEventArgs<double> e){
        if(initializing||PanelTarget.Method!=ColorMethod.Adaptive)return;
        try{
            Preferences.DisplayTargets[DisplayKey]=PanelTarget with{BlackRestoration=(int)Math.Round(e.NewValue)};
            BlackLabel.Text=$"{PanelTarget.BlackRestoration}%";
            ApplyDesktop();DrawColorCurve();saveTone.Stop();if(!smokeMode)saveTone.Start();
        }catch(Exception ex){Report(ex);}
    }
    void SyncDesktop(){
        var target=PanelTarget;bool special=target.Method!=ColorMethod.Fixed;
        bool was=initializing;initializing=true;
        try{
            DesktopEnabled.IsChecked=!Preferences.DisabledDesktopDisplays.Contains(DisplayKey)&&SelectedDesktop!=0;
            DesktopCustom.Value=SelectedDesktop>0?SelectedDesktop:2.2;DesktopNumber.Text=DesktopText;

            BlackControls.Visibility=target.Method==ColorMethod.Adaptive?Visibility.Visible:Visibility.Collapsed;
            SdrColors.SelectedIndex=(int)target.SdrColors;SdrColorOptions.Visibility=special?Visibility.Visible:Visibility.Collapsed;
            BlackSlider.Value=target.BlackRestoration;BlackLabel.Text=$"{target.BlackRestoration}%";
            foreach(Button b in DesktopButtons.Children.Cast<Button>().Concat(GameColorButtons.Children.Cast<Button>())){
                bool on=b.Tag switch{
                    double v=>Curves.Mode==DesktopMode.Preset&&Math.Abs(v-SelectedDesktop)<.001,
                    DesktopMode mode=>mode==Curves.Mode,
                    _=>b.Tag.Equals(target.Method)
                };
                b.FontWeight=on?FontWeights.Bold:FontWeights.Normal;
                b.Background=new SolidColorBrush(on?Color.FromRgb(52,104,112):Color.FromRgb(33,58,66));
                System.Windows.Automation.AutomationProperties.SetItemStatus(b,on?"Selected":"");
            }
            string colors=RequestedColor.Colors switch{SdrGamut.Srgb=>"sRGB",SdrGamut.P3=>"P3 primaries · D65 white",_=>"SDR gamut unknown · preserving scRGB"};
            GameColorHelp.Text=target.Method switch{
                ColorMethod.Match=>"Approximates normal SDR shadows and keeps Windows SDR white. "+(target.SdrColors==SdrGamut.Srgb?"sRGB transfer override":Reference.Description)+".",
                ColorMethod.Adaptive=>"Keeps true black, restores lifted shadows and brightens isolated highlights. At 0% the image is unchanged.",
                _=>"Game color correction off."
            };
            if(special)GameColorHelp.Text+=" "+colors+".";
            ColorHelp.Text=SelectedDesktop switch{
                0=>"Windows default uses your saved calibration.",
                >3=>"High gamma can hide shadow detail. Lower the value if dark shades merge.",
                _=>"Driver support varies. Check the effect on your display."
            };
            ColorProtection.Text="Pauses for game processing and detected HDR or video risks. Unreported HDR cannot be isolated.";
            SyncCurves();
            DrawColorCurve();
        }finally{initializing=was;}
    }
    void DesktopSizeChanged(object sender,SizeChangedEventArgs e)=>DrawColorCurve();
    void DrawColorCurve(){
        if(DesktopCurve==null||CurveLabel==null||DesktopButtons==null)return;
        var request=RequestedColor;
        if(AdaptiveDesktop){
            foreach(var editor in editors)Draw(true,editor.Graph,null,CurveGamma(editor.Slider.Value));
        }else Draw(true,DesktopCurve,CurveLabel,SelectedDesktop);
        GameColorCurve.Visibility=GameCurveLabel.Visibility=request.Method==ColorMethod.Fixed?Visibility.Collapsed:Visibility.Visible;
        if(request.Method!=ColorMethod.Fixed)Draw(false,GameColorCurve,GameCurveLabel);
        void Draw(bool fixedMode,System.Windows.Controls.Canvas canvas,System.Windows.Controls.TextBlock? caption,double curveGamma=0){
        bool adaptive=request.Method==ColorMethod.Adaptive;
        if(caption!=null)caption.Text=fixedMode?(SelectedDesktop<=0?"Requested response · identity":"Requested PQ code adjustment · before display calibration"):
            adaptive?(plotted.Samples==0?"Requested shadow curve":"Current shadow curve")+" · 0–5% of SDR white, excluding spatial highlights and gamut":"Requested luminance response · linear light, 0–25% of SDR white";
        double scale=adaptive?.05:.25;
        double w=canvas.ActualWidth,h=Math.Max(0,canvas.ActualHeight-2);
        canvas.Children.Clear();
        canvas.Children.Add(new Line{X1=0,Y1=h+1,X2=w,Y2=1,Stroke=System.Windows.Media.Brushes.SlateGray,StrokeThickness=1});
        var curve=new Polyline{Stroke=System.Windows.Media.Brushes.Turquoise,StrokeThickness=2};
        for(int i=0;i<=255;i++){
            double x=i/255d;
            double y=fixedMode?DesktopGamma.RequestedCode(x,curveGamma,curveWhite):request.Map(x*scale,plotted)/scale;
            curve.Points.Add(new(x*w,1+(1-y)*h));
        }
        canvas.Children.Add(curve);
        }
    }

    string? ColorBlock(){
        if(paused)return "Emergency pause";
        if(cameraActive)return "Camera open";
        if(CrashRecovery.Interrupted)return "Pending display recovery";
        if(display==null)return "No display selected";

        if(!HdrDisplay.Active(display))return "Windows HDR is off";
        if(gammaHdrState!=true||DateTime.UtcNow<gammaStableAt)return "Waiting for the HDR display to stabilize";
        if(nativeGame)return "Protected HDR game";
        if(AdaptiveDesktop&&holdProtectedVideo)return "Video protection during return delay";
        if(requests.Owners.Contains("local-video")&&localTransfer is VideoTransfer.Pq or VideoTransfer.Hlg)return "Native HDR local video";
        if(requests.Owners.Contains("native-video"))return "Native HDR video";
        if(rtxVideoEligible&&Preferences.SuspendGammaForRtxVideo)return "Eligible RTX Video HDR playback";
        bool usePlaybackEvidence=engine==null&&(AdaptiveDesktop||rtxVideoEligible);
        if(usePlaybackEvidence?adaptiveVideoRisk:videoRisk)return mediaUnavailable?"Video detection unavailable":"Protected or unclassified video";
        return null;
    }
    void ApplyDesktop(){
        UpdateContext();
        var method=PanelTarget.Method;
        string? reason=ColorBlock();
        windowSafe=reason==null&&method!=ColorMethod.Fixed;
        if(Preferences.DisabledDesktopDisplays.Contains(DisplayKey)||reason!=null||engine!=null||requests.Owners.Contains("conversion"))desktop.Restore();
        if(display!=null&&gammaHdrState==true){
            double white=SourceWhite();
            if(white!=curveWhite){curveWhite=white;DrawColorCurve();}
        }
        if(engine!=null&&!patternMode&&(method!=ColorMethod.Fixed||engine.Correction.Method!=ColorMethod.Fixed)){
            var tone=CurrentTone();
            var request=WindowColor;
            if(engine.Correction!=(request.Permitted(tone,sessionPath,ProfilePolicy.Classify(activeProfile))?request:default))SendTone(tone);
        }
        string label=method switch{ColorMethod.Match=>"Match Windows SDR",ColorMethod.Adaptive=>"Adaptive",_=>DesktopText};
        string result;
        var state=default(ShadowState);
        var gameReason=reason;
        if(reason==null&&SelectedDesktop>0&&!Preferences.DisabledDesktopDisplays.Contains(DisplayKey)&&!smokeMode&&WallpaperGammaProtection.MayBeHdr()){
            desktop.Restore();
            reason="Native or unconfirmed wallpaper output";
        }
        if(Preferences.DisabledDesktopDisplays.Contains(DisplayKey))reason??="Disabled on this display";
        {
            if(engine!=null||requests.Owners.Contains("conversion"))reason??="Game processing or HDR patterns";
            if(reason==null&&display!=null){
                desktop.Apply(display,SelectedDesktop,curveWhite);
                if(SelectedDesktop>0&&gammaRetries>0&&!desktop.ReadbackMatches){gammaRetries--;desktop.Invalidate();}
                else gammaRetries=0;
            }
            result=desktop.Status;
        }
        DesktopState.Text=(AdaptiveDesktop?CurrentContext+" · ":"")+DesktopText+" · "+(reason!=null?"Suspended · "+reason:result);
        reason=gameReason;
        result="Off";
        if(method!=ColorMethod.Fixed){
            if(engine==null)reason??="Waiting for a confirmed SDR window";
            else if(engine.Correction.Method!=method)reason??="Current source or processing mode is protected";
            else if(output?.Visible!=true||!engine.HasProcessedFrame)reason??="Waiting for visible SDR output";
            else state=engine.Shadows;
            result=method==ColorMethod.Match?"SDR reference curve enabled":
                PanelTarget.BlackRestoration==0?"Identity at 0%":state.Samples==0?"SDR profile active · waiting for shadow samples":
                state.Weight==0?"SDR profile active · no sustained black floor":$"Shadow adjustment {RequestedColor.Gain(state):P1}";
        }
        GameColorState.Text=method==ColorMethod.Fixed?"":label+" · "+(reason!=null?"Suspended · "+reason:result);
        if(plotted.Weight!=state.Weight||plotted.Floor!=state.Floor||(plotted.Samples==0)!=(state.Samples==0)){plotted=state;DrawColorCurve();}
        var samples=state.Samples==0?"No active shadow estimate":
            $"Tracked floor {(state.Floor>0?$"{state.Floor:P3} of white":"unknown")} · confidence {state.Confidence:P0} · effective reduction {RequestedColor.Gain(state):P1}";
        string gpu=engine?.ShaderMilliseconds is {} ms?$"{ms:F3} ms GPU draw (whole shader)":"GPU timing unavailable";
        GameDetails.Text=method==ColorMethod.Fixed?"":(method==ColorMethod.Adaptive?(PanelTarget.SdrColors==SdrGamut.Srgb?"sRGB transfer override":Reference.Description)+"\n":"")+$"{display?.FriendlyName??"No display"} · {(display==null||gammaHdrState!=true?"HDR reference white unavailable":$"SDR white {curveWhite:F1} nits")}\n"+
            $"Source {engine?.Evidence.ToString()??"No captured window"} · {gpu}\n{samples}\n"+
            "Display adjustment only";
        ColorDetails.Text=$"{display?.FriendlyName} · SDR white {curveWhite:F1} nits · "+
            (desktop.OwnsRestoration?desktop.Status:"No AnyHDR display ramp held")+" · physical response unverified";
    }
}
