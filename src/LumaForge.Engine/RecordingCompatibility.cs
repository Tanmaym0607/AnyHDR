using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LumaForge.Engine;

// External capture reads the existing flip chain through Windows. No encoder or master sink.
public sealed partial class PresentationWindow {
    public const string OutputTitle="AnyHDR · Processed HDR";
    const int ExStyle=-20,ToolWindow=0x80;
    public uint? CaptureAffinity=>GetWindowDisplayAffinity(Handle,out var value)?value:null;
    public bool ListedForCapture=>(GetWindowLong(Handle,ExStyle)&ToolWindow)==0;

    public void ConfigureRecording(bool enabled,bool desktopOnly=false){
        // Restore exclusion before hiding the window from pickers. Expose only after style setup.
        if(!enabled)ExcludeCapture();
        int style=GetWindowLong(Handle,ExStyle);
        int next=enabled&&!desktopOnly?style&~ToolWindow:style|ToolWindow;
        if(style!=next){
            if(SetWindowLong(Handle,ExStyle,next)==0&&Marshal.GetLastWin32Error()!=0)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            // Frame changed, no move, size, z-order, activation or owner changes.
            if(!SetWindowPos(Handle,0,0,0,0,0,0x237))throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        if(enabled)ExcludeCapture(false);
    }
    [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(nint hwnd,out uint affinity);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetWindowLong(nint hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW",SetLastError=true)]static extern int SetWindowLong(nint hwnd,int index,int value);
}

public sealed class RecordingCompatibility {
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    public static bool IsRecorder(string name)=>name.ToLowerInvariant() is
        "obs64" or "obs32" or "obs" or "streamlabs obs" or "nvidia overlay" or "nvidia share" or "nvidia app" or "gamebar" or "snippingtool" or "anyhdr" or "lumaforge.hdr";
    public static void RequireGame(nint window){
        if(window==0||GetWindowThreadProcessId(window,out uint pid)==0||pid==Environment.ProcessId)
            throw new InvalidOperationException("Capture requires a separate game window.");
        using var app=Process.GetProcessById((int)pid);
        if(IsRecorder(app.ProcessName))throw new InvalidOperationException("Recorder and AnyHDR windows cannot be game sources.");
    }

    nint lastForeground;
    bool keepVisible,lastDesktopOnly;
    long checkedAt;
    // OBS must be able to enumerate the visible output while its source picker has focus.
    // Leave the surface directly above the game, below OBS and external overlays.
    public bool IsCaptureTool(nint foreground,bool desktopOnly){
        if(foreground==0)return false;
        long now=Environment.TickCount64;
        if(lastForeground==foreground&&lastDesktopOnly==desktopOnly&&now-checkedAt<500)return keepVisible;
        checkedAt=now;lastDesktopOnly=desktopOnly;lastForeground=foreground;keepVisible=false;
        if(GetWindowThreadProcessId(foreground,out var pid)==0)return false;
        try{
            using var app=Process.GetProcessById((int)pid);
            var name=app.ProcessName.ToLowerInvariant();
            keepVisible=name is "nvidia overlay" or "nvidia share" or "gamebar" or "gamebarftserver"||
                !desktopOnly&&name is "snippingtool" or "screenclippinghost"||
                !desktopOnly&&name is "obs64" or "obs32" or "obs";
        }catch(Exception ex)when(ex is ArgumentException or InvalidOperationException or Win32Exception){}
        return keepVisible;
    }
}
