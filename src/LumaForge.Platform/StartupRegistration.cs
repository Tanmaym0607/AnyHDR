using Microsoft.Win32;
namespace LumaForge.Platform;
public static class StartupRegistration
{
    const string Key=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name="LumaForge.Hdr";
    public static string Command=>$"\"{Environment.ProcessPath}\" --tray";
    public static bool Enabled{get{using var key=Registry.CurrentUser.OpenSubKey(Key);return string.Equals(key?.GetValue(Name) as string,Command,StringComparison.OrdinalIgnoreCase);}}
    public static void Set(bool enabled){using var key=Registry.CurrentUser.CreateSubKey(Key);if(enabled)key.SetValue(Name,Command);else key.DeleteValue(Name,false);if(Enabled!=enabled)throw new IOException("Startup registration verification failed");}
    public static void RefreshLocationIfRequested(bool requested){using var key=Registry.CurrentUser.OpenSubKey(Key);if(requested&&key?.GetValue(Name) is string&&!Enabled)Set(true);}
    public static string TestRoundTrip(){
        using var key=Registry.CurrentUser.CreateSubKey(Key);object? original=key.GetValue(Name);var kind=original==null?RegistryValueKind.String:key.GetValueKind(Name);
        try{Set(true);if(!Enabled)throw new IOException("Startup enable failed");Set(false);if(Enabled)throw new IOException("Startup removal failed");return "PASS: per-user startup registration enable/read/remove. Original registration restored.";}
        finally{if(original==null)key.DeleteValue(Name,false);else key.SetValue(Name,original,kind);}
    }
}
