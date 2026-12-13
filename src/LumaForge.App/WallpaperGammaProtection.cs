using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace LumaForge.App;

internal static class WallpaperGammaProtection
{
    [DllImport("user32", CharSet=CharSet.Unicode)]
    static extern nint FindWindow(string className,string? title);
    [DllImport("user32")]
    static extern uint GetWindowThreadProcessId(nint window,out uint pid);

    public static bool MayBeHdr(){
        var window=FindWindow("WPETrayWindow",null);
        if(window==0)window=FindWindow("WPEEventWindow",null);
        if(window==0)return false;
        try{
            GetWindowThreadProcessId(window,out uint pid);
            using var renderer=Process.GetProcessById((int)pid);
            var directory=Path.GetDirectoryName(renderer.MainModule?.FileName);
            if(directory==null)return true;
            using var stream=new FileStream(Path.Combine(directory,"config.json"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(stream.Length>16*1024*1024)return true;
            using var config=JsonDocument.Parse(stream);
            var general=config.RootElement.GetProperty(Environment.UserName).GetProperty("general");
            if(general.GetProperty("user").GetProperty("postprocessing").GetString() is not ("ultra" or "enabled" or "disabled"))return true;
            var selection=general.GetProperty("wallpaperconfig");
            if(selection.GetProperty("layout").GetInt32()!=0||System.Windows.Forms.Screen.AllScreens.Length!=1)return true;
            var path=selection.GetProperty("selectedwallpapers").GetProperty("Monitor0").GetProperty("file").GetString();
            // Known SDR scene settings are safe. Video and web output can carry HDR independently.
            return !string.Equals(Path.GetExtension(path),".pkg",StringComparison.OrdinalIgnoreCase);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or Win32Exception or JsonException
            or ArgumentException or InvalidOperationException or KeyNotFoundException){return true;}
    }
}
