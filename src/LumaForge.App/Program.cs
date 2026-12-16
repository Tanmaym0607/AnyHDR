using System.IO;
using System.Numerics;
using System.Threading;
using LumaForge.Core;
using LumaForge.Engine;
using LumaForge.Platform;
namespace LumaForge.App;
public static class Program
{
    [STAThread]public static int Main(string[] args){
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        try{
            if(args.Contains("--gpu-test")){string result=GpuTest()+Environment.NewLine+GpuPipeline.ValidateHdr();if(args.Length>1)File.WriteAllText(args[1],result);Console.WriteLine(result);return 0;}
            if(args.Contains("--color-benchmark")){File.WriteAllText(args[1],GpuPipeline.Benchmark(null));return 0;}
            if(args.Contains("--profile-gpu")){File.WriteAllText(args[1],GpuPipeline.Benchmark(args[2]));return 0;}
            if(args.Contains("--export-test")){
                using var gpu=new GpuPipeline(0,8,1,offscreen:true);
                Vector3[] chart=[new(0),new(2),new(.5f,.2f,.1f),new(1,0,0),new(0,1,0),new(0,0,1),new(.005f),new(2.5f)];
                gpu.TestPixels(chart,new ToneSettings(),true,limit:250);var pair=gpu.Snapshot();
                for(int i=0;i<chart.Length;i++){
                    if(pair.Source[i*4]!=(Half)chart[i].X)throw new IOException("Source readback mismatch");
                    var expected=ToneMapping.Map(chart[i],pair.Tone,true,pair.SourceWhite);
                    if(Math.Abs((double)pair.Converted[i*4]-expected.X)>.02)throw new IOException("Converted readback mismatch");
                }
                FrameExport.Write(args[1],pair);return 0;
            }
            if(args.Contains("--scan-test")){var list=GameLibrary.Scan();File.WriteAllText(args[1],"Roblox profile candidates: "+list.Count(g=>GameLibrary.ProfilePath(g.Executable)=="RobloxPlayerBeta.exe")+" · "+string.Join(", ",list.GroupBy(g=>g.Store).Select(g=>$"{g.Key}: {g.Count()}")));return 0;}
            if(args.Contains("--display-probe")){var monitors=new MonitorManager().EnumerateMonitors();File.WriteAllText(args[1],System.Text.Json.JsonSerializer.Serialize(monitors.Select(m=>new{m.DeviceName,m.FriendlyName,m.IsHdrCapable,m.IsHdrActive,m.HdrPeakNits,m.HdrMaxFullFrameNits,m.HdrMinNits,m.SdrWhiteLevel,Adapter=m.AdapterLuid.ToString(),HMonitor=m.HMonitor.ToInt64()}),SettingsStore.Json));return 0;}
            if(args.Contains("--native-test")){
                using var timeout=new System.Threading.Timer(_=>Environment.Exit(124),null,20000,Timeout.Infinite);
                File.WriteAllText(args[1],args.Contains("--fast")?CaptureTest.FastSource(args.Contains("--single")):CaptureTest.Run(true,args.Contains("--waitable"),args.Contains("--single")));return 0;
            }
            if(args.Contains("--recording-test")){RecordingTest.Run(args[1],args.Contains("--pq"));return 0;}
            if(args.Contains("--capture-test")){string result=CaptureTest.Run();File.WriteAllText(args[1],result);return 0;}
            if(args.Contains("--hdr-source-test")){File.WriteAllText(args[1],CaptureTest.HdrSource(args.Contains("--pq")));return 0;}
            if(args.Contains("--bridge-test")){string result=BridgeTest.Run(args[2]).GetAwaiter().GetResult();File.WriteAllText(args[1],result);return 0;}
            if(args.Contains("--startup-test")){File.WriteAllText(args[1],StartupRegistration.TestRoundTrip());return 0;}
            using var mutex=new Mutex(true,@"Local\LumaForge.Hdr",out bool first);if(!first&&!args.Any(x=>x is "--smoke" or "--controls-test" or "--ui-snapshot"))return 2;
            if(args.Contains("--ramp-test")){
                if(CrashRecovery.Pending)throw new IOException("An existing display recovery journal prevents the ramp check");
                var monitor=new MonitorManager().EnumerateMonitors().Single(m=>m.IsHdrActive);
                if(!NativeGammaRamp.TryRead(monitor.DeviceName,out var r,out var g,out var b))throw new IOException("Ramp unavailable");
                var report=new List<string>();using(var desktop=new DesktopGamma()){
                    foreach(double gamma in new[]{2.2,2.4,2.6}){
                        desktop.Apply(monitor,gamma,monitor.SdrWhiteLevel);
                        report.Add($"{gamma}: {desktop.Status}");
                    }
                }
                if(!NativeGammaRamp.TryRead(monitor.DeviceName,out var rr,out var gg,out var bb)||!rr.SequenceEqual(r)||!gg.SequenceEqual(g)||!bb.SequenceEqual(b)||CrashRecovery.Pending)throw new IOException("Restoration not verified");
                report.Add("Original RGB ramps restored and verified by readback.");File.WriteAllLines(args[1],report);return 0;
            }
            bool colorLab=args.Contains("--color-lab");
            if(colorLab&&CrashRecovery.Pending)throw new IOException("Resolve existing display recovery first.");
            bool lab=args.Contains("--browser-lab"),videoTest=lab||args.Contains("--video-test"),colorTest=args.Contains("--color-surface-test");
            var app=new System.Windows.Application();var window=new MainWindow(args.Contains("--smoke")||args.Contains("--ui-snapshot")||args.Contains("--controls-test")||args.Contains("--shortcut-test")||args.Contains("--hdr-cycle-test")||videoTest||colorTest,colorLab);
            if(args.Contains("--hdr-cycle-test")||videoTest||colorTest){
                app.ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown;
                app.Dispatcher.InvokeAsync(async ()=>{try{File.WriteAllText(args[1],lab?await window.CheckBrowser(args[1],args[2],args.Contains("--smart")):colorTest?await window.CheckColorSurface():videoTest?await window.CheckVideo(args[2]):await window.CheckHdrCycles());app.Shutdown(0);}catch(Exception e){File.WriteAllText(args[1],e.ToString());app.Shutdown(1);}});return app.Run();
            }
            if(args.Contains("--shortcut-test")){File.WriteAllText(args[1],window.CheckShortcuts());window.Close();return 0;}
            if(args.Contains("--controls-test")){File.WriteAllText(args[1],window.TestControls());window.Close();return 0;}
            if(args.Contains("--ui-snapshot")){
                window.Pages.SelectedItem=args.Skip(2).FirstOrDefault() switch{
                    "--profiles"=>window.ProfilesPage,
                    "--desktop"=>window.DesktopPage,
                    "--video"=>window.VideoPage,
                    "--recording"=>window.RecordingPage,
                    "--settings"=>window.SettingsPage,
                    "--support"=>window.SupportPage,
                    _=>window.GamePage
                };
                bool compact=args.Contains("--compact");
                if(args.Contains("--browser-advanced"))window.BrowserAdvanced.IsExpanded=true;
                int width=compact?850:1080, height=compact?600:args.Contains("--browser-advanced")?960:820;
                int dpi=args.Contains("--175")?168:args.Contains("--150")?144:args.Contains("--125")?120:96;
                window.Pages.Tag=compact?"Compact":null;
                var root=(System.Windows.FrameworkElement)window.Content;
                root.Measure(new(width,height));
                root.Arrange(new(0,0,width,height));
                root.UpdateLayout();
                var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(width*dpi/96,height*dpi/96,dpi,dpi,System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(root);
                var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
                png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                using(var file=File.Create(args[1]))png.Save(file);
                window.Close();
                return 0;
            }
            if(args.Contains("--smoke")){window.Measure(new System.Windows.Size(1080,820));window.Close();return 0;}
            app.DispatcherUnhandledException+=(_,e)=>{Log.Error(e.Exception.ToString());window.FailSafe();e.Handled=true;};
            if(args.Contains("--tray")||window.Preferences.StartMinimized){
                window.ShowActivated=false;
                window.WindowState=System.Windows.WindowState.Minimized;
                // The Windows launcher may override the initial show state.
                window.Loaded+=(_,_)=>{
                    window.WindowState=System.Windows.WindowState.Minimized;
                    if(window.Preferences.MinimizeToTray)window.Hide();
                };
            }
            return app.Run(window);
        }catch(Exception ex){Log.Error(ex.ToString());if(args.Length>1&&args[0].StartsWith("--"))File.WriteAllText(args[1],ex.ToString());Console.Error.WriteLine(ex);return 1;}
    }
    public static string GpuTest(){
        using var gpu=new GpuPipeline(0,32,1,offscreen:true);
        var input=Enumerable.Range(0,32).Select(i=>new Vector3(i/31f)).Concat([new Vector3(1,0,0),new Vector3(0,1,0),new Vector3(0,0,1),new Vector3(.02f,.4f,.9f)]).ToArray();
        int count=0;double worst=0;
        foreach(double gamma in ToneMapping.Presets.Concat(Enumerable.Range(0,25).Select(i=>1.8+i*.05)).Distinct())foreach(bool linear in new[]{false,true})foreach(var mode in Enum.GetValues<Comparison>()){
            var s=new ToneSettings{Gamma=gamma,Comparison=mode};
            var pixels=linear?input.Select(v=>new Vector3((float)ToneMapping.Decode(v.X),(float)ToneMapping.Decode(v.Y),(float)ToneMapping.Decode(v.Z))*2.5f).ToArray():input;
            var actual=gpu.TestPixels(pixels,s,linear);
            for(int i=0;i<input.Length;i++){
                // CPU reference receives the same FP16-quantized capture/test samples.
                var q=new Vector3((float)(Half)pixels[i].X,(float)(Half)pixels[i].Y,(float)(Half)pixels[i].Z);
                var expected=ToneMapping.Map(q,s,linear,200);var error=Vector3.Abs(actual[i]-expected)*80;double delta=Math.Max(error.X,Math.Max(error.Y,error.Z));worst=Math.Max(worst,delta);
                if(!float.IsFinite(actual[i].X)||!float.IsFinite(actual[i].Y)||!float.IsFinite(actual[i].Z)||delta>2)throw new InvalidDataException($"GPU mismatch gamma={gamma}, mode={mode}, linear={linear}, sample={i}, error={delta} nits, actual={actual}, expected={expected}");
                count++;
            }
        }
        var ramp=Enumerable.Range(0,257).Select(i=>new Vector3(i/256f)).ToArray();
        gpu.TestPixels(ramp,new ToneSettings());
        foreach(double c in new[]{.5,1,2})foreach(double shadow in new[]{.5,1,2})foreach(double mid in new[]{.5,1,2})foreach(double roll in new[]{.5,1,3}){
            var tone=new ToneSettings{Contrast=c,Shadow=shadow,Midtone=mid,RollOff=roll,Expansion=1,PaperWhite=180,PeakNits=1500};
            gpu.Update(tone,160);var output=gpu.ReadTestPixels();double prior=-1;
            for(int i=0;i<output.Length;i++){
                double n=output[i].X*80,expected=ToneMapping.Map(ramp[i],tone,false,160).X*80,delta=Math.Abs(n-expected);
                if(!double.IsFinite(n)||delta>2||n<prior||i==0&&n!=0||i==256&&Math.Abs(n-1500)>1)throw new InvalidDataException($"Tone sweep failure at {i}: {n} vs {expected}");
                worst=Math.Max(worst,delta);prior=n;count++;
            }
        }
        foreach(var mode in new[]{Comparison.Original,Comparison.GammaOnly}){
            gpu.Update(new(){Comparison=mode,PaperWhite=320,PeakNits=1200,BlackLift=4},160);
            if(gpu.ReadTestPixels()[^1].X!=2)throw new InvalidDataException("Comparison did not preserve 160-nit source white");
        }
        return $"PASS: {count} GPU/CPU pixel comparisons on {gpu.Adapter}; worst channel error {worst:F4} nits (tolerance 2 nits for FP16). Offscreen numerical validation only; physical HDR output and gameplay remain unverified.";
    }
}
