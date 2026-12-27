using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using LumaForge.Core;
using LumaForge.Engine;

namespace LumaForge.App;
public partial class MainWindow
{
    // Exercises the actual WPF event handlers against a hardware GPU target.
    // Smoke mode prevents preferences, registry and physical display changes.
    internal string TestControls()
    {
        if(!smokeMode)throw new InvalidOperationException("Isolated controls test required");
        int checks=0;double worst=0;
        void Check(bool value,string message){checks++;if(!value)throw new InvalidDataException(message);}
        var protectedGame=inspector.Check("VALORANT-Win64-Shipping.exe",true);
        Check(protectedGame.Status==IntegrationStatus.Protected&&!protectedGame.CanEnable&&
            protectedGame.Reason.Contains("Anti-cheat"),"Protected game must warn and block integration");
        var control=new AdvancedSession();
        try{
            control.Start(Environment.ProcessId);
            using var mapping=System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(@"Local\AnyHDR.CP2077.v1."+Environment.ProcessId);
            using var peer=mapping.CreateViewAccessor();
            control.Publish(1);
            Check(!control.Active(Environment.ProcessId)&&peer.ReadInt32(8)==1,"Requested add-on is not active before acknowledgement");
            peer.Write(16,Environment.TickCount64);
            Check(control.Active(Environment.ProcessId)&&!control.Active(Environment.ProcessId+1),"Acknowledgement is process specific");
            control.Publish(0);
            Check(!control.Active(Environment.ProcessId)&&peer.ReadInt32(8)==0,"Original comparison revokes the active variant");
            control.Publish(1);
            peer.Write(16,Environment.TickCount64-3000);
            Check(!control.Active(Environment.ProcessId),"Stale acknowledgement");
            control.Stop();
            Check(peer.ReadInt64(0)==0,"Stop immediately clears permission");
        }finally{control.Stop();}
        for(int step=20;step<=120;step++){
            double previous=0;
            for(int i=0;i<256;i++){
                double code=LumaForge.Platform.DesktopGamma.RequestedCode(i/255d,step/20d,160);
                Check(code>=previous&&code<=1&& (i!=0||code==0),"Desktop gamma monotonicity and black");
                previous=code;
            }
        }
        Preferences.AutomaticManagement=false;AutomationEnabled.IsChecked=false;
        SyncVideoState();
        Check(VideoResume.Visibility==Visibility.Visible&&VideoState.Text.Contains("off"),"Disabled master visible");
        ResumeVideo(this,new());
        Check(Preferences.AutomaticManagement&&AutomationEnabled.IsChecked==true,"Enable shared HDR management from video section");
        var film=new BrowserSignal(Guid.NewGuid().ToString("N"),"video",1,"brave",true,false,true,false,"sdr");
        var power=new VideoPower(true,false,88,true);
        Preferences.LocalVideo=Preferences.GlobalVideo=BrowserMode.Smart;
        Preferences.YouTubeCompanion=Preferences.RtxConfigured=true;
        feeds[film.Session]=(film,DateTimeOffset.UtcNow);
        var originalBrowser=SetupBrowser.SelectedIndex;
        for(int i=0;i<SetupBrowser.Items.Count;i++){
            SetupBrowser.SelectedIndex=i;
            ShowBrowserStatus();
            Check(ConnectionStatus.Text.Contains("Connected to Brave")&&PlaybackStatus.Text.Contains("SDR"),"Setup selection does not filter Brave playback");
            Check((InstallButton.Content.ToString()=="Repair connection")==(SelectedBrowser.Id=="brave"),"Repair applies to selected browser");
        }
        SetupBrowser.SelectedIndex=originalBrowser;
        feeds[film.Session]=(film,DateTimeOffset.UtcNow.AddSeconds(-91));
        UpdateVideos(power);ShowBrowserStatus();
        Check(feeds.Count==0&&!BrowserHdrRequested()&&InstallButton.Content.ToString()=="Install extension","Expire stale companion and HDR owner");
        feeds[film.Session]=(film,DateTimeOffset.UtcNow);
        UpdateVideos(power);Check(requests.Owners.Contains("rtx-eligible"),"Smart tab eligible on AC");
        HoldCurrentVideo();UpdateVideos(power);
        Check(videoHeld&&!BrowserHdrRequested(),"Do not restart a manually suppressed video");
        UpdateVideos(power with{OnAc=false});UpdateVideos(power);
        Check(!BrowserHdrRequested(),"Power change cannot cancel manual video stop");
        feeds.Clear();UpdateVideos(power);videoIdleAt=DateTimeOffset.UtcNow.AddSeconds(-3);
        feeds[film.Session]=(film,DateTimeOffset.UtcNow);UpdateVideos(power);
        Check(!videoHeld&&BrowserHdrRequested(),"Fresh playback after manual stop");
        localHasVideo=localPlaying=localOpen=true;localTransfer=VideoTransfer.Sdr;
        UpdateVideos(power);Check(requests.Owners.Contains("local-video")&&BrowserHdrRequested(),"Independent media owners");
        UpdateVideos(power with{OnAc=false});Check(!BrowserHdrRequested()&&!requests.Owners.Contains("local-video"),"Discharge release");
        UpdateVideos(power);Check(BrowserHdrRequested()&&requests.Owners.Contains("local-video"),"Replug refresh");
        feeds.Clear();localHasVideo=localPlaying=localOpen=false;UpdateVideos(power);
        Check(requests.Owners.Length==0,"No playback after release");
        Preferences.LocalVideo=Preferences.GlobalVideo=BrowserMode.Manual;
        Preferences.YouTubeCompanion=Preferences.RtxConfigured=false;
        Pages.SelectedItem=RecordingPage;
        ExternalCapture.IsChecked=true;CaptureChanged(ExternalCapture,new());
        CaptureMethod.SelectedIndex=1;CaptureAdvanced.IsExpanded=true;
        Check(Preferences.ExternalCapture&&Preferences.DesktopCaptureOnly&&CaptureDetails.Text.Contains("Desktop capture"),"Recording options");
        CaptureMethod.SelectedIndex=0;ExternalCapture.IsChecked=false;CaptureChanged(ExternalCapture,new());
        Check(!Preferences.ExternalCapture&&!Preferences.DesktopCaptureOnly&&!CaptureMethod.IsEnabled,"Capture exclusion preference");
        Pages.SelectedItem=GamePage;
        ImageControls.IsExpanded=true;
        var root=(FrameworkElement)Content;root.Measure(new(1080,1100));root.Arrange(new(0,0,1080,1100));root.UpdateLayout();
        var samples=Enumerable.Range(0,64).Select(i=>new Vector3(i/63f)).Concat([new Vector3(.2f,.5f,.8f)]).ToArray();
        var baseline=new ToneSettings();renderSourceWhite=200;
        using var gpu=new GpuPipeline(0,(uint)samples.Length,1,offscreen:true);
        engine=gpu;gpu.TestPixels(samples,baseline);
        void Verify(string name){
            var actual=gpu.ReadTestPixels();var tone=CurrentTone();
            // Adaptive presets use GPU scene statistics absent from the static CPU curve.
            using var reference=tone.Adaptive?new GpuPipeline(0,(uint)samples.Length,1,offscreen:true):null;
            var adaptive=reference?.TestPixels(samples,tone);
            for(int i=0;i<samples.Length;i++){
                var q=new Vector3((float)(Half)samples[i].X,(float)(Half)samples[i].Y,(float)(Half)samples[i].Z);
                var expected=adaptive?[i]??ToneMapping.Map(q,tone,false,200);var error=Vector3.Abs(actual[i]-expected)*80;
                double delta=Math.Max(error.X,Math.Max(error.Y,error.Z));worst=Math.Max(worst,delta);
                Check(double.IsFinite(delta)&&delta<2,$"{name}: UI → GPU mismatch at sample {i}: {delta} nits");
            }
        }
        try{
            SetTone(TonePresets.Choices["Punchy HDR"]);ApplyTone();
            CyclePreset(NextPreset,new());Verify("Vibrant cycle");
            Check(engine==gpu&&CurrentTone()==TonePresets.Choices["Vibrant"],"preset changed session");
            CyclePreset(NextPreset,new());Verify("Natural wrap");
            Check(CurrentTone()==TonePresets.Natural,"preset wrap");
            SetTone(baseline with{Contrast=1.17});ApplyTone();
            Check(PresetPicker.SelectedItem as string=="Custom","custom tone selection");
            Check(Grade.Visibility==Visibility.Visible&&AdaptScene.Visibility==Visibility.Visible,"Custom correction controls missing");
            SetTone(TonePresets.Reference);
            Check(CurrentTone()==TonePresets.Reference&&Spatial.IsChecked==true,"Reference preset did not round-trip");
            SetTone(baseline with{Contrast=1.17});
            CyclePreset(NextPreset,new());Verify("cycle from custom tone");
            Check(PresetPicker.SelectedIndex==0&&CurrentTone()==TonePresets.Natural,"cycling from Custom did not skip editor entry");
            NewLook(this,new());
            CyclePreset(NextPreset,new());
            Check(PresetPicker.SelectedIndex==0,"draft matching first preset trapped cycle");
            startingWindow=targetWindow=123;
            ConversionToggle.IsEnabled=false;
            CyclePreset(this,new());
            ConversionToggle.IsEnabled=true;
            FinishPresetCycle();
            Check(PresetPicker.SelectedIndex==1,"queued startup cycle");
            targetWindow=0;
            cameraActive=true;
            Check(ColorBlock()=="Camera open"&&!CanRequestDisplay,"camera protection");
            cameraActive=false;
            foreach(var (name,value) in new[]{("Paper white",300d),("Peak nits",1600d),("Highlight expansion",.4),("Highlight threshold",.4),("Highlight roll-off",2d),("Midtone brightness",1.5),("Shadow detail",1.8),("Contrast",1.4),("Saturation",.3),("Black lift (nits)",2d)}){
                SetTone(baseline);ApplyTone();var before=gpu.ReadTestPixels();
                var graphBefore=((Polyline)CurveCanvas.Children[^1]).Points.ToArray();
                sliders[name].Value=value;Verify(name);var after=gpu.ReadTestPixels();
                Check(before.Zip(after).Any(p=>Vector3.Distance(p.First,p.Second)>.001f),name+" had no live GPU effect");
                if(name!="Saturation")Check(!graphBefore.SequenceEqual(((Polyline)CurveCanvas.Children[^1]).Points),name+" did not update output curve");
                Check(sliders[name].SmallChange==sliders[name].TickFrequency,name+" keyboard step mismatch");
            }
            SetTone(baseline);ApplyTone();GammaSlider.Value=2.85;Verify("custom gamma");Check(Math.Abs(CurrentTone().Gamma-2.85)<.001,"custom gamma did not update");
            foreach(System.Windows.Controls.Button button in GammaButtons.Children){button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));Verify("gamma preset");Check(CurrentTone().Gamma==(double)button.Tag,"preset gamma mismatch");}
            Compare.SelectedItem=Comparison.Original;Verify("original comparison");Check(!GammaSlider.IsEnabled&&sliders.Values.All(s=>!s.IsEnabled),"original comparison controls misleading");
            Compare.SelectedItem=Comparison.GammaOnly;Verify("gamma only");Check(GammaSlider.IsEnabled&&!sliders["Paper white"].IsEnabled&&!sliders["Contrast"].IsEnabled,"gamma-only controls misleading");
            Compare.SelectedItem=Comparison.FullHdr;Verify("full HDR");Check(sliders["HDR intensity"].IsEnabled&&!sliders["Correction strength"].IsEnabled,"HDR controls not scoped");
            SetTone(new(){Correction=true});ApplyTone();
            foreach(var (name,value) in new[]{("HDR intensity",.5),("Correction strength",.7),("Gamut expansion",.5),("Black floor (nits)",.15),("Highlight desaturation",.4)}){
                sliders[name].Value=value;Verify(name);
                Check(numbers[name].Text==value.ToString("0.00"),"new parameter text");
            }
            sessionPath=ProcessingPath.CorrectHdr;
            var native=new ToneSettings{Correction=true,HdrReference=200,PaperWhite=200};
            SetTone(native);gpu.TestPixels([new(2.5f),new(12.5f)],native,true,sessionPath);
            sliders["HDR input white"].Value=250;
            Check(!GammaSlider.IsEnabled&&!AdaptScene.IsEnabled&&sliders["HDR input white"].IsEnabled,"Native controls");
            Check(Math.Abs(gpu.ReadTestPixels()[0].X-2)<.01,"Native reference white did not reach GPU");
            Grade.IsChecked=false;GradeChanged(this,new());
            Check(gpu.ReadTestPixels()[1].X==12.5f,"Native grade bypass");
            sessionPath=ProcessingPath.ReconstructSdr;
            SetTone(baseline);ApplyTone();
            foreach(var b in DesktopButtons.Children.OfType<System.Windows.Controls.Button>().Where(b=>b.Tag is double)){
                b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));double v=(double)b.Tag;
                Check(SelectedDesktop==v&&(v<=0||DesktopCustom.Value==v),"desktop preset synchronization");
            }
            DesktopCustom.Value=2.25;Check(SelectedDesktop==2.25&&DesktopNumber.Text==2.25.ToString("0.00"),"desktop custom synchronization");
            foreach(var button in DesktopButtons.Children.OfType<System.Windows.Controls.Button>()){
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Check(DesktopButtons.Children.OfType<System.Windows.Controls.Button>().Single(b=>b.FontWeight==FontWeights.Bold)==button,"Exclusive desktop preset");
                Check(DesktopCurve.Children.OfType<Polyline>().Single().Points.Count==256,"Desktop curve samples");
                Check(FixedDesktop.IsEnabled==(button.Tag is not DesktopMode.Adaptive),"Manual gamma enabled in wrong mode");
                if(button.Tag is DesktopMode.Adaptive){
                    editors[0].Slider.Value=3;
                    editors[1].Slider.Value=2.2;
                    editors[2].Slider.Value=2.4;
                    Check(Curves.Select(0,false,true)==3&&Curves.Select(0,true,true)==2.2&&
                        Curves.Select(0,false,false)==2.4,"Adaptive gamma isolation");
                    var videoEditor=editors[1];
                    videoEditor.Picker.SelectedIndex=0;
                    Check(Curves.Video==0&&Curves.App==2.4&&Curves.Desktop==3,"Windows default leaked across curves");
                    videoEditor.Slider.Value=1;
                    Check(Curves.Video==1,"Lost numeric gamma minimum");
                    videoEditor.Slider.Value=videoEditor.Slider.Minimum;
                    Check(Curves.Video==0&&videoEditor.Picker.SelectedIndex==0&&videoEditor.Number.Text=="","Left endpoint");
                    videoEditor.Picker.SelectedIndex=2;
                    Check(Curves.Video==2.2,"Restore video gamma");
                    Check(Curves.VideoHoldSeconds==5,"Default gamma delay");
                    ObserveGammaPlayback(true,100);
                    ObserveGammaPlayback(false,200);
                    ObserveGammaPlayback(false,3000);
                    UpdateGammaCountdown(5199);
                    Check(SelectedDesktop==2.2&&GammaCountdown.Text.Contains("1 s"),"Pause delay was lost or restarted");
                    ObserveGammaPlayback(true,5200);
                    Check(gammaHoldUntil==0&&SelectedDesktop==2.2,"Resume did not cancel countdown");
                    ObserveGammaPlayback(false,5300);
                    UpdateGammaCountdown(10300);
                    desktopFocused=false;
                    Check(SelectedDesktop==2.4,"App gamma did not resume");
                    GammaDelay.SelectedIndex=0;
                    ObserveGammaPlayback(true,10400);
                    ObserveGammaPlayback(false,10500);
                    Check(!VideoContext&&Curves.VideoHoldSeconds==0,"Immediate return");
                    Check(editors.All(editor=>editor.Graph.Children.OfType<Polyline>().Single().Points.Count==256),"Adaptive gamma graphs");
                }
                if(button.Tag is ColorMethod method)Check(PanelTarget.Method==method&&SelectedDesktop==2.8,"Saved gamma lost");
            }
            SelectDesktop(2.2);
            foreach(double value in new[]{1d,3.05,6,2.8}){
                DesktopCustom.Value=value;
                Check(SelectedDesktop==value,"Extended desktop gamma");
            }
            ChangeColor(ColorMethod.Adaptive);
            Check(SelectedDesktop==2.8&&FixedDesktop.IsEnabled,"Independent game color");
            BlackSlider.Value=76;
            ResetBlack.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(PanelTarget.BlackRestoration==30&&PanelTarget.Method==ColorMethod.Adaptive,"Adaptive reset scope");
            BlackSlider.Value=76;
            var priorTarget=PanelTarget;
            foreach(var choice in new[]{2,1,0}){
                SdrColors.SelectedIndex=choice;
                Check((int)PanelTarget.SdrColors==choice&&PanelTarget.Method==ColorMethod.Adaptive,"Display color choice must survive UI refresh");
            }
            ResetDesktop(this,new());
            Check(PanelTarget.BlackRestoration==76&&PanelTarget.Method==ColorMethod.Adaptive&&SelectedDesktop==0,"Desktop reset scope");
            Check(priorTarget.BlackRestoration==76&&PanelTarget.PreferHdr10==priorTarget.PreferHdr10,"Panel profile preserved");
            var calibration=Enumerable.Range(0,256).Select(i=>(ushort)(i*220)).ToArray();
            var adjusted=LumaForge.Platform.DesktopGamma.Compose(calibration,2.6,160);
            Check(adjusted[24]<calibration[24]/65535d&&adjusted[200]==calibration[200]/65535d,"Per-channel ramp composition");
            byte[] icc=new byte[184];
            void Big(int n,uint v)=>System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(n),v);
            Big(0,184);"mntrRGB "u8.CopyTo(icc.AsSpan(12));"acsp"u8.CopyTo(icc.AsSpan(36));Big(128,3);
            for(int i=0;i<3;i++){
                Big(132+12*i,new uint[]{0x72545243,0x67545243,0x62545243}[i]);
                Big(136+12*i,168);Big(140+12*i,14);
            }
            "curv"u8.CopyTo(icc.AsSpan(168));Big(176,1);icc[180]=2;icc[181]=64;
            Check(LumaForge.Platform.SdrReference.Power(icc)==2.25,"ICC neutral exponent");
            icc[180]=icc[181]=0;
            Check(LumaForge.Platform.SdrReference.Power(icc)==null,"Invalid gamma cannot signal sRGB");
            Array.Resize(ref icc,208);Big(0,208);
            "para"u8.CopyTo(icc.AsSpan(168));
            var coefficients=new[]{2.4,1/1.055,.055/1.055,1/12.92,.04045,0,0};
            for(int i=0;i<7;i++)Big(180+4*i,(uint)Math.Round(65536*coefficients[i]));
            foreach(int type in new[]{3,4}){
                Big(176,(uint)type<<16);
                for(int i=0;i<3;i++)Big(140+12*i,type==3?32u:40u);
                Check(LumaForge.Platform.SdrReference.Power(icc)==0,"ICC sRGB piecewise transfer");
            }
            Big(204,300);
            Check(LumaForge.Platform.SdrReference.Power(icc)==null,"Reject non-sRGB parametric offsets");
            Big(204,0);
            Big(136,uint.MaxValue);
            Check(LumaForge.Platform.SdrReference.Power(icc)==null,"Invalid ICC bounds");
            engine=null;
            var profile=new GameProfile{Name="Synthetic",Executable="Synthetic.exe",Tone=new(){Gamma=2.2}};Preferences.Profiles.Add(profile);
            var app=new RunningApp(42,"Synthetic.exe","Synthetic","Control test");RunningApps.ItemsSource=new[]{app};RunningApps.SelectedItem=app;
            Check(CurrentTone().Gamma==2.2,"game selection did not load profile");
            GammaSlider.Value=2.8;PrepareToneForStart(profile,true);Check(CurrentTone().Gamma==2.8,"manual start discarded edited tone");
            RunningApps.ItemsSource=new[]{app};RunningApps.SelectedItem=app;Check(CurrentTone().Gamma==2.8,"refresh discarded edited tone");
            PrepareToneForStart(profile,false);Check(CurrentTone().Gamma==2.8,"automatic start silently replaced latest profile edits");
            var savedProfileTone=profile.SavedTone;var beforeDesktop=SelectedDesktop;var beforeBrowser=Preferences.GlobalVideo;
            ResetTone(this,new());Check(profile.SavedTone==savedProfileTone&&SelectedDesktop==beforeDesktop&&Preferences.GlobalVideo==beforeBrowser,"game reset changed another scope");Check(CurrentTone()==TonePresets.Natural,"factory reset");ReloadTone(this,new());Check(CurrentTone().Gamma==2.2,"saved custom profile reload after reset");
            targetSession=42;engine=gpu;ConversionToggle.Content="SDR";StartConversion(this,new());
            Check(engine==null&&Equals(ConversionToggle.Content,"HDR")&&stoppedSessions.Contains(42),"single toggle did not stop and pause conversion");
            RefreshProfileList();SelectProfile(profile);
            Check(AdvancedEngine.IsEnabled&&EngineReason.Text.Contains("unverified"),"Unknown game preference unavailable");
            AdvancedEngine.IsChecked=true;AdvancedEngineChanged(this,new());
            Check(AdvancedWarning.Visibility==Visibility.Visible&&!profile.PreferAdvancedHdr,"Consent required");
            CancelAdvanced(this,new());
            Check(AdvancedEngine.IsChecked==false&&!profile.PreferAdvancedHdr,"Cancelled preference");
            AdvancedEngine.IsChecked=true;AdvancedEngineChanged(this,new());ConfirmAdvanced(this,new());
            Check(AdvancedEngine.IsChecked==true&&profile.PreferAdvancedHdr&&!ProfileEvidence(profile).Requested(profile),"Unsupported preference must stay inactive");
            AdvancedEngine.IsChecked=false;AdvancedEngineChanged(this,new());
            Check(!profile.PreferAdvancedHdr&&profile.AdvancedHdrBuild==null,"Preference revoked");
            foreach(string exe in new[]{"GTA5.exe","GTA5_Enhanced.exe"}){
                var gta=new GameProfile{Name="Story Mode",Executable=exe,Tone=TonePresets.Natural};
                Preferences.Profiles.Add(gta);RefreshProfileList();SelectProfile(gta);
                Check(StoryHdr.Visibility==Visibility.Visible&&AdvancedEngine.IsEnabled,"Missing Story Mode choice");
                AdvancedEngine.IsChecked=true;AdvancedEngineChanged(this,new());ConfirmAdvanced(this,new());
                Check(gta.PreferAdvancedHdr&&AdvancedEngine.IsChecked==true&&!ProfileEvidence(gta).Requested(gta),"Story preference without a game renderer");
                ContinueStoryHdr(this,new());
                Check(gta.AutoActivate&&gta.Source==SourceStatus.Unknown,"No selection must leave profile untouched");
                StorySource.SelectedIndex=1;ContinueStoryHdr(this,new());
                Check(!gta.AutoActivate&&gta.Tone==TonePresets.Reference&&gta.SavedTone==TonePresets.Natural&&
                    ProfileEvidence(gta).Capture(gta,true)==ProcessingPath.ReconstructSdr,"Manual Story Mode SDR");
                StorySource.SelectedIndex=2;ContinueStoryHdr(this,new());
                Check(!gta.AutoActivate&&!ProfileEvidence(gta).CanEnable&&gta.AdvancedHdrBuild==null&&
                    ProfileEvidence(gta).Capture(gta,true)==ProcessingPath.CorrectHdr,"Manual Story Mode native HDR");
                Preferences.Profiles.Remove(gta);
            }
            RefreshProfileList();SelectProfile(profile);
            Check(StoryHdr.Visibility==Visibility.Collapsed,"Story mode option must follow the selected game");
            foreach(string exe in new[]{"TslGame.exe","RobloxPlayerBeta.exe","GTA5_Enhanced_BE.exe","GTA5_BE.exe"})
                Check(inspector.Check(exe).Status==IntegrationStatus.Protected,"Protected executable must remain locked");
            Preferences.SyncWindows=true;profile.Source=SourceStatus.ConfirmedSdr;
            ProfileAuto.IsChecked=false;ProfileAutoChanged(this,new());
            Check(!profile.AutoActivate&&profile.WindowsHdrOnLaunch==true,"Auto conversion must be independent");
            ProfileMode.SelectedItem=ConversionMode.GammaOnly;
            Check(profile.Mode==ConversionMode.GammaOnly&&CurrentTone().Comparison==Comparison.GammaOnly,"Immediate gamma-only mode");
            SourceOverride.SelectedIndex=1;
            ProfileMode.SelectedItem=ConversionMode.NativeHdrCorrection;
            UpdateProfile(this,new());
            Check(ProfilePolicy.Resolve(profile)==ProcessingPath.CorrectHdr&&Grade.IsChecked==true,"native profile activation");
            ProfileMode.SelectedItem=ConversionMode.NativeHdrPassthrough;
            UpdateProfile(this,new());
            Check(ProfilePolicy.Resolve(profile,true)==ProcessingPath.Bypass,$"passthrough wins over grade · {profile.Mode} {ProfileMode.SelectedItem} {SelectedProfile} {Profiles.Items.Count} {Status.Text}");
            ProfileMode.SelectedItem=ConversionMode.ForceSdrToHdr;
            UpdateProfile(this,new());
            Check(ProfilePolicy.Resolve(profile,true)==ProcessingPath.Bypass,"explicit native source blocks force");
            SourceOverride.SelectedIndex=0;
            ProfileMode.SelectedItem=ConversionMode.ForceSdrToHdr;
            UpdateProfile(this,new());
            Check(ProfilePolicy.Resolve(profile)==ProcessingPath.ReconstructSdr,"return to SDR processing");
            Check(SourceOverride.Items.Count==2,"Exactly two game source choices");
            foreach(var saved in Enum.GetValues<SourceStatus>())
            {
                profile.Source=saved;
                RefreshGameSource(profile);
                int expectedIndex=ProfilePolicy.IsHdr(saved)?1:0;
                Check(SourceOverride.SelectedIndex==expectedIndex,"Source selection for "+saved);
                ProfileName.Text="Renamed fixture";
                UpdateProfile(this,new());
                Check(profile.Source==saved,"Unrelated edit changed "+saved);
                Check((ProfilePolicy.Resolve(profile)==ProcessingPath.ReconstructSdr)==(!ProfilePolicy.IsHdr(saved)),
                    "Unexpected automatic SDR conversion for "+saved);
            }
            foreach(int index in new[]{0,1,0})
            {
                SourceOverride.SelectedIndex=index;
                UpdateProfile(this,new());
                var expected=index==0?SourceStatus.ConfirmedSdr:SourceStatus.ConfirmedNativeHdr;
                string json=System.Text.Json.JsonSerializer.Serialize(Preferences,SettingsStore.Json);
                var reloaded=System.Text.Json.JsonSerializer.Deserialize<Settings>(json)!;
                reloaded.Validate();
                Check(profile.Source==expected&&reloaded.Profiles.Single(p=>p.Executable==profile.Executable).Source==expected,
                    "Game source round trip failed");
            }
            Pages.SelectedItem=ProfilesPage;
            root.Measure(new(1080,1100));
            root.Arrange(new(0,0,1080,1100));
            root.UpdateLayout();
            var sourceControl=SourceOverride.Visibility==Visibility.Visible?SourceOverride:SourceOverrideIdle;
            var modeControl=ProfileMode.Visibility==Visibility.Visible?ProfileMode:ProfileModeIdle;
            var sourcePosition=sourceControl.TranslatePoint(new(0,0),root);
            var modePosition=modeControl.TranslatePoint(new(0,0),root);
            Check(sourceControl.ActualWidth>0&&modeControl.ActualWidth>0&&
                Math.Abs(sourcePosition.Y-modePosition.Y)<1&&
                sourcePosition.X+sourceControl.ActualWidth<modePosition.X,
                "Game source and processing mode should share a row");
            return $"PASS: {checks} WPF/live-GPU assertions across SDR and HDR tuning, gamma, bypass, profile selection and session controls. Worst SDR error {worst:F4} nits. No display state or user preferences changed.";
        }finally{engine=null;saveTone.Stop();}
    }
}
