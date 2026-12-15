using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;
using LumaForge.Platform;

namespace LumaForge.App;

public partial class MainWindow
{
    bool cameraActive;

    // Camera may be open before Windows reports a capture session.
    static bool CameraInUse()
    {
        foreach(var process in Process.GetProcessesByName("WindowsCamera")){
            using(process){
                try{if(process.MainWindowHandle!=0)return true;}
                catch(InvalidOperationException){}
            }
        }
        try{
            using var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam");
            return key!=null && ActiveSession(key,DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64).ToFileTimeUtc());
        }catch(Exception ex) when(ex is UnauthorizedAccessException or System.IO.IOException or System.Security.SecurityException){
            return false;
        }
    }

    // Best effort for browsers, packaged applications and desktop callers.
    static bool ActiveSession(RegistryKey parent,long boot)
    {
        foreach(string name in parent.GetSubKeyNames()){
            using var entry=parent.OpenSubKey(name);
            if(entry==null)continue;
            if(name=="NonPackaged" && ActiveSession(entry,boot))return true;
            if(entry.GetValue("LastUsedTimeStart") is long start && start>=boot &&
               entry.GetValue("LastUsedTimeStop") is 0L)return true;
        }
        return false;
    }

    void StartupHdrChanged(object sender,RoutedEventArgs e)
    {
        Preferences.HdrOnStartup=StartupHdr.IsChecked==true;
        try{Save();}catch(Exception ex){Report(ex);}
    }

    void ApplyStartupHdr()
    {
        if(!Environment.GetCommandLineArgs().Contains("--startup") || display==null ||
           !Preferences.StartupRequested || settingsReadFailed || paused || CrashRecovery.Interrupted)return;
        bool desired=Preferences.HdrOnStartup;
        if(desired && (cameraActive || PowerBlocked) || HdrDisplay.Active(display)==desired)return;
        try{
            desktop.Restore();
            HdrDisplay.Set(display,desired);
            desktop.Invalidate();
            gammaHdrState=null;
            lastHdrObserved=HdrDisplay.Active(display);
            if(lastHdrObserved!=desired)Status.Text="Windows has not confirmed the sign-in HDR setting.";
        }catch(Exception ex){Report(ex);}
    }
}
