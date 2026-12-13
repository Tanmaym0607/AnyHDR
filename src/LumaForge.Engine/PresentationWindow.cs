using System.Runtime.InteropServices;
namespace LumaForge.Engine;
public sealed partial class PresentationWindow:System.Windows.Forms.Form
{
    public PresentationWindow(){Text=OutputTitle;FormBorderStyle=System.Windows.Forms.FormBorderStyle.None;ShowInTaskbar=false;BackColor=System.Drawing.Color.Black;}
    protected override bool ShowWithoutActivation=>true;
    // Layered + transparent lets Windows route pointer input across process boundaries.
    // HTTRANSPARENT alone only searches other windows on the same thread.
    protected override System.Windows.Forms.CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80|0x20|0x80000;return p;}}
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);
        if(!SetLayeredWindowAttributes(Handle,0,255,2))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
    protected override void WndProc(ref System.Windows.Forms.Message m){if(m.Msg==0x84){m.Result=-1;return;}if(m.Msg==0x21){m.Result=3;return;}base.WndProc(ref m);}
    public void ExcludeCapture(bool exclude=true){if(!SetWindowDisplayAffinity(Handle,exclude?0x11u:0u))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),"Cannot set capture preference for HDR output");}
    // Some statistics providers lose display events when the source is completely covered.
    // Leave only one physical pixel of its *client* visible. Never change game styles,
    // global opacity, swap-chain timing or display affinity for telemetry.
    public bool KeepGameVisible {get;set;}
    (nint Target,Rect Bounds,bool Enabled) layout;
    void UpdateCoverage(nint target,Rect r){
        var next=(target,r,KeepGameVisible);
        if(layout.Equals(next))return;
        if(!KeepGameVisible){Region=null;layout=next;return;}
        int w=r.Right-r.Left,h=r.Bottom-r.Top;
        if(w<8||h<8||!GetClientRect(target,out var client)||client.Right<4||client.Bottom<4)return;
        var corner=new System.Drawing.Point(client.Right-2,client.Bottom-2);
        if(!ClientToScreen(target,ref corner))return;
        corner.Offset(-r.Left,-r.Top);
        if(corner.X<0||corner.X>=w||corner.Y<0||corner.Y>=h)return;
        var shape=new System.Drawing.Region(new System.Drawing.Rectangle(0,0,w,h));
        shape.Exclude(new System.Drawing.Rectangle(corner.X,corner.Y,1,1));
        Region=shape;layout=next;
    }
    [DllImport("user32.dll")]static extern bool GetClientRect(nint hwnd,out Rect r);
    [DllImport("user32.dll")]static extern bool ClientToScreen(nint hwnd,ref System.Drawing.Point point);
    public void Place(nint target,bool visible){
        if(!visible||!IsWindow(target)||IsIconic(target)){Hide();return;}
        if(DwmGetWindowAttribute(target,9,out Rect r,Marshal.SizeOf<Rect>())!=0&&!GetWindowRect(target,out r)){Hide();return;}
        UpdateCoverage(target,r);
        nint above=GetWindow(target,3); // GW_HWNDPREV, including external overlays
        bool inPlace=above==Handle;
        if(Visible&&inPlace&&GetWindowRect(Handle,out Rect current)&&current.Equals(r))return;
        if(!Visible)Show();
        SetWindowPos(Handle,inPlace?0:above,r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top,0x10|0x40|(inPlace?0x4u:0u));
    }
    [StructLayout(LayoutKind.Sequential)]public struct Rect{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetWindowDisplayAffinity(nint hwnd,uint affinity);
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetLayeredWindowAttributes(nint hwnd,uint color,byte alpha,uint flags);
    [DllImport("user32.dll")]static extern nint GetWindow(nint hwnd,uint relation);
    [DllImport("user32.dll")]public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")]static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")]static extern bool GetWindowRect(nint hwnd,out Rect r);
    [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(nint hwnd,int attribute,out Rect rect,int size);
    [DllImport("user32.dll")]public static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")]public static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")]public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]public static extern nint MonitorFromWindow(nint hwnd,uint flags);
}
