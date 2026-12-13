using System.Diagnostics;
using System.IO;
using System.Windows;
using LumaForge.Engine;

namespace LumaForge.App;
public partial class MainWindow
{
    static string? RecorderPath(string relative){
        foreach(var folder in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86}){
            var exe=Path.Combine(Environment.GetFolderPath(folder),relative);
            if(File.Exists(exe))return exe;
        }
        return null;
    }
    const string ObsPath=@"obs-studio\bin\64bit\obs64.exe", NvidiaPath=@"NVIDIA Corporation\NVIDIA app\CEF\NVIDIA App.exe";
    void FindRecorders(){
        bool obs=RecorderPath(ObsPath)!=null,nv=RecorderPath(NvidiaPath)!=null;
        OpenObs.Visibility=obs?Visibility.Visible:Visibility.Collapsed;
        OpenNv.Visibility=nv?Visibility.Visible:Visibility.Collapsed;
        ObsSummary.Text=(obs?"Installed":"Standard install not found")+"  ·  HDR recording and SDR streaming";
        NvSummary.Text=(nv?"NVIDIA App installed":"Standard install not found")+"  ·  ShadowPlay and Instant Replay unverified";
    }
    void OpenRecorder(object sender,RoutedEventArgs e){
        try{
            var path=RecorderPath(sender==OpenObs?ObsPath:NvidiaPath)??throw new IOException("Installation not found.");
            using var process=Process.Start(new ProcessStartInfo(path){WorkingDirectory=Path.GetDirectoryName(path)!,UseShellExecute=true});
        }catch(Exception ex){Report(ex);}
    }
    void OverlayChanged(object sender,RoutedEventArgs e){
        if(initializing)return;
        Preferences.OverlayCompatibility=OverlayCompatibility.IsChecked==true;
        if(output!=null&&!patternMode)output.KeepGameVisible=Preferences.OverlayCompatibility;
        try{Save();}catch(Exception ex){Report(ex);}
    }
    bool changingCapture;
    void CaptureChanged(object sender,RoutedEventArgs e){
        if(initializing||changingCapture)return;
        changingCapture=true;
        bool previous=Preferences.ExternalCapture,previousDesktop=Preferences.DesktopCaptureOnly;
        bool enabled=ExternalCapture.IsChecked==true,desktopOnly=CaptureMethod.SelectedIndex==1;
        try{
            output?.ConfigureRecording(enabled,desktopOnly);
            Preferences.ExternalCapture=enabled;Preferences.DesktopCaptureOnly=desktopOnly;
            Save();
        }catch(Exception ex){
            Preferences.ExternalCapture=previous;Preferences.DesktopCaptureOnly=previousDesktop;
            ExternalCapture.IsChecked=previous;CaptureMethod.SelectedIndex=previousDesktop?1:0;
            try{if(!enabled)Stop();else output?.ConfigureRecording(previous,previousDesktop);}
            catch{Stop();}
            Report(ex);
        }finally{changingCapture=false;RefreshRecording();}
    }
    void RefreshRecording(){
        bool option=Preferences.ExternalCapture,desktopOnly=Preferences.DesktopCaptureOnly;
        CaptureMethod.IsEnabled=option;
        var method=desktopOnly?"Desktop capture":"Window or display capture";
        string state=output==null||engine==null?"No processed output · start conversion or test patterns":
            !option?"Output excluded from Windows capture":
            output.CaptureAffinity!=0?"Capture permission unconfirmed":
            !output.Visible||!engine.HasFreshFrame?"Output hidden or waiting for frames":method+" available";
        CaptureState.Text=state+"  ·  "+(engine?.OutputDescription??"Format available during processing");
        if(!CaptureAdvanced.IsExpanded)return;
        string visibility=output==null?"No surface":$"Window listing {(output.ListedForCapture?"allowed":"hidden")} · affinity {output.CaptureAffinity?.ToString()??"unknown"} (0 exposed, 17 excluded)";
        CaptureDetails.Text=$"{(option?method:"Off")} · {visibility}\nGame HWND only · self and recorder sources blocked · no shared texture\nCompatibility adds no shader pass. Recorder cost and encoder drops are unavailable.\n"+
            (engine?.Metrics??"Start processing to see adapter, frame rates, drops and GPU timings.")+
            "\nA visible source cannot confirm what a recorder saves. Verify the file and compare highlights.";
    }
    void CaptureExpanded(object sender,RoutedEventArgs e){if(!initializing)RefreshRecording();}
}
