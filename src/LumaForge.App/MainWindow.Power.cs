using System.IO;
using System.Diagnostics;
using System.Windows;
using LumaForge.Core;
using LumaForge.Platform;

namespace LumaForge.App;

public partial class MainWindow
{
    PowerPolicy powerPolicy = new();
    bool NativeBatteryException => Preferences.NativeBattery && requests.Owners.Contains("native-video") &&
        ReadVideoPower() is { OnAc: false, Saver: false };
    bool PowerBlocked => powerPolicy.Restricted && !NativeBatteryException ||
        PowerPolicy.Blocks(Preferences, ReadVideoPower(), NativeBatteryException);

    void LoadPower()
    {
        BatteryOff.IsChecked = Preferences.DisableHdrOnBattery;
        AcRestore.IsChecked = Preferences.RestoreHdrOnAc;
        BatteryPause.IsChecked = Preferences.PauseConversionOnBattery;
        SaverOff.IsChecked = Preferences.DisableHdrInSaver;
        ShowPower(ReadVideoPower());
    }

    void ShowPower(VideoPower power)
    {
        AcRestore.IsEnabled = Preferences.DisableHdrOnBattery;
        string source = power.OnAc switch { true => "AC power", false => "Battery", _ => "Unknown" };
        string saver = power.OnAc == null ? "unknown" : power.Saver ? "on" : "off";
        string state = paused ? "Automation paused" : batteryDisplayBlocked ? "Windows disabled HDR" :
            PowerPolicy.Blocks(Preferences,power,NativeBatteryException) ? "Automatic HDR paused" :
            PowerPolicy.Pauses(Preferences,power) ? "Game conversion paused" : "";
        PowerSource.Text = $"Current power source · {source}   |   Energy Saver {saver}" +
            (state.Length == 0 ? "" : $"   |   {state}");
    }

    void ChangePower(object sender, RoutedEventArgs e)
    {
        Preferences.DisableHdrOnBattery = BatteryOff.IsChecked == true;
        Preferences.RestoreHdrOnAc = AcRestore.IsChecked == true;
        Preferences.PauseConversionOnBattery = BatteryPause.IsChecked == true;
        Preferences.DisableHdrInSaver = SaverOff.IsChecked == true;
        ShowPower(ReadVideoPower());
        Save();
        if (!smokeMode) _ = Tick();
    }

    void OpenWindowsHdr(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:display"){ UseShellExecute=true }); }
        catch(Exception ex) { Report(ex); }
    }

    bool ApplyPower(VideoPower power, bool active)
    {
        if (display == null || cameraActive) return active;
        var action = powerPolicy.Observe(Preferences,power,active,hdrOwned,NativeBatteryException);
        if (action == PowerAction.Disable)
        {
            desktop.Restore();
            HdrDisplay.Set(display,false);
            active = HdrDisplay.Active(display);
            if (active) throw new IOException("Windows has not confirmed HDR shutdown. Check Windows HDR settings.");
            if (hdrOwned) CrashRecovery.ClearHdr();
            hdrOwned = false;
            lastHdrObserved = false;
        }
        else if (action == PowerAction.Restore && !manualSuppressed && !batteryDisplayBlocked)
        {
            HdrDisplay.Set(display,true);
            active = HdrDisplay.Active(display);
            if (!active) throw new IOException("Windows has not confirmed HDR restoration.");
            lastHdrObserved = true;
        }
        return active;
    }
}
