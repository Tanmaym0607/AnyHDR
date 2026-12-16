using System.Windows;
using System.Windows.Input;
using LumaForge.Core;

namespace LumaForge.App;

public partial class MainWindow {
    ProcessingPath sessionPath=ProcessingPath.ReconstructSdr;
    bool NativeView=>advancedSession.Pid!=0||(engine!=null?sessionPath==ProcessingPath.CorrectHdr:
        ProfilePolicy.ConfirmedHdr(ProfilePolicy.Classify(WorkingProfile)));
    DisplayTarget PanelTarget=>Preferences.DisplayTargets.GetValueOrDefault(DisplayKey)??new();
    double PanelLimit=>display==null?0:PanelTarget.Limit(display.IsHdrActive,display.HdrPeakNits,display.HdrMaxFullFrameNits);

    DisplayGamut PanelGamut(){
        if(!PanelTarget.UseReported||display?.IsHdrActive!=true||display.EdidColor is not {} c)return default;
        return DisplayGamut.FromXy(new((float)c.RedX,(float)c.RedY),new((float)c.GreenX,(float)c.GreenY),
            new((float)c.BlueX,(float)c.BlueY),new((float)c.WhiteX,(float)c.WhiteY));
    }
    readonly Dictionary<string,LumaForge.Platform.SdrReference> sdrReferences=[];
    LumaForge.Platform.SdrReference Reference{
        get{
            if(display==null||PanelTarget.Method==ColorMethod.Fixed)return LumaForge.Platform.SdrReference.Fallback;
            if(!sdrReferences.TryGetValue(DisplayKey,out var value))
                sdrReferences[DisplayKey]=value=LumaForge.Platform.SdrReference.Read(display);
            return value;
        }
    }
    ColorRequest RequestedColor{
        get{
            var target=PanelTarget;
            var gamut=target.SdrColors==SdrGamut.Automatic?Reference.Colors:target.SdrColors;
            double reported=display?.HdrPeakNits??0;
            double limit=target.Peak>0?target.Peak:reported is >=100 and <=10000?reported:0;
            return new(target.Method,target.SdrColors==SdrGamut.Srgb?0:Reference.Gamma,target.BlackRestoration,gamut,limit);
        }
    }
    ColorRequest WindowColor=>windowSafe&&!patternMode&&!paused
        &&activeProfile is {Mode:ConversionMode.GammaOnly,Source:SourceStatus.ConfirmedSdr}&&!videoRisk&&!nativeGame
        ?RequestedColor:default;
    void SendTone(ToneSettings tone){
        if(advancedSession.Pid!=0){PublishAdvanced(tone);return;}
        double full=PanelTarget.UseReported&&display?.IsHdrActive==true&&display.HdrMaxFullFrameNits<=PanelLimit?display.HdrMaxFullFrameNits:0;
        engine?.Update(tone,renderSourceWhite,sessionPath,patternMode?0:PanelLimit,ProfilePolicy.Classify(activeProfile),PanelGamut(),full,WindowColor);
    }
    void AddGradeControls(){
        AddSlider("HDR intensity",0,1,.05,ToneLeft);
        AddSlider("Gamut expansion",0,1,.05,ToneRight);
        AddSlider("Correction strength",0,1,.05,ToneLeft);
        AddSlider("Highlight desaturation",0,1,.05,ToneRight);
        AddSlider("Black floor (nits)",0,2,.01,ToneLeft);
        AddSlider("HDR input white",80,400,1,ToneRight);
    }
    void LoadGrade(ToneSettings tone){
        Grade.IsChecked=tone.Correction;
        AdaptScene.IsChecked=tone.Adaptive;
        Spatial.IsChecked=tone.SpatialHighlights;
        sliders["HDR intensity"].Value=tone.Intensity;
        sliders["Gamut expansion"].Value=tone.GamutExpansion;
        sliders["Correction strength"].Value=tone.Strength;
        sliders["Highlight desaturation"].Value=tone.HighlightDesaturation;
        sliders["Black floor (nits)"].Value=tone.FloorNits;
        sliders["HDR input white"].Value=tone.HdrReference;
    }
    void GradeChanged(object sender,RoutedEventArgs e){
        if(initializing)return;
        try{ApplyTone();}catch(Exception ex){Report(ex);}
    }
    static bool ParameterActive(string name,ToneSettings tone,bool native){
        if(tone.Comparison!=Comparison.FullHdr)return false;
        if(name=="Correction strength")return tone.Correction;
        if(name is "Black floor (nits)" or "Highlight desaturation")return tone.Correction&&tone.Strength>0;
        if(name=="HDR input white")return native&&tone.Correction&&tone.Strength>0;
        if(native)return tone.Correction&&tone.Strength>0&&name is not ("Black lift (nits)" or "Highlight expansion" or "Highlight threshold" or "HDR intensity");
        return true;
    }
    void RefreshPanel(){
        var p=PanelTarget;
        ReportedLimit.IsChecked=p.UseReported;
        PreferPq.IsChecked=p.PreferHdr10;
        if(!MeasuredLimit.IsKeyboardFocusWithin)MeasuredLimit.Text=p.Peak.ToString("0.##");
        string limit=PanelLimit>0?$"Highlight limit {PanelLimit:0.#} nits":p.UseReported?"Waiting for valid HDR brightness data":"Display limit off";
        string gamut=PanelLimit>0&&PanelGamut()!=default?" · using reported gamut bounds":"";
        PanelHint.Text=limit+gamut+" · Windows manages display profiles. Measured values take priority. Exports retain the untrimmed image.";
    }
    void PanelKey(object sender,System.Windows.Input.KeyEventArgs e){
        if(e.Key is not (Key.Enter or Key.Escape))return;
        if(e.Key==Key.Escape)MeasuredLimit.Text=PanelTarget.Peak.ToString("0.##");
        e.Handled=true;ReportedLimit.Focus();
    }
    void PanelChanged(object sender,RoutedEventArgs e){
        if(initializing||string.IsNullOrWhiteSpace(DisplayKey))return;
        try{
            if(!double.TryParse(MeasuredLimit.Text,out double n)||!double.IsFinite(n)||n!=0&&n is <100 or >10000)
                throw new ArgumentException("Enter a measured peak from 100 to 10,000 nits, or 0 to clear.");
            Preferences.DisplayTargets[DisplayKey]=PanelTarget with{UseReported=ReportedLimit.IsChecked==true,Peak=n,PreferHdr10=PreferPq.IsChecked==true};
            SendTone(CurrentTone());Save();
        }catch(Exception ex){Report(ex);}
        RefreshPanel();
    }
}
