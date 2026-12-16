using System.Drawing;
using System.Runtime.InteropServices;
using LumaForge.Core;
using LumaForge.Engine;
using LumaForge.Platform;
using Forms=System.Windows.Forms;

namespace LumaForge.App;
public partial class MainWindow {
    // A short-lived no-activate notification. It owns no capture or game resources.
    sealed class HdrNotice:Forms.Form {
        protected override bool ShowWithoutActivation=>true;
        protected override Forms.CreateParams CreateParams{
            get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80|0x20|0x80000;return p;}
        }
        [DllImport("user32.dll")]static extern bool SetWindowDisplayAffinity(nint hwnd,uint value);
        public HdrNotice(string detail,MonitorInfo monitor){
            ShowInTaskbar=false;FormBorderStyle=Forms.FormBorderStyle.None;
            StartPosition=Forms.FormStartPosition.Manual;TopMost=true;
            BackColor=Color.FromArgb(20,45,54);Opacity=.97;
            var font=new Font("Segoe UI",11,System.Drawing.FontStyle.Bold);
            var text=new Forms.Label{Dock=Forms.DockStyle.Fill,Text="AnyHDR active   ·   "+detail,
                ForeColor=Color.FromArgb(146,227,234),TextAlign=ContentAlignment.MiddleCenter,UseMnemonic=false};
            text.Font=font;
            text.Disposed+=(_,_)=>font.Dispose();
            Controls.Add(text);
            var size=Forms.TextRenderer.MeasureText(text.Text,text.Font);
            ClientSize=new(size.Width+40,size.Height+26);
            Location=new(monitor.MonitorBounds.Right-Width-32,monitor.MonitorBounds.Top+40);
            SetWindowDisplayAffinity(Handle,17);
        }
    }
    HdrNotice? notice;
    bool announced;
    long passthroughSession;
    void DismissNotice(){notice?.Dispose();notice=null;}
    async void NotifyHdr(string detail){
        if(!Preferences.ShowHdrPopups||smokeMode||paused||closing||display==null)return;
        try{
            DismissNotice();
            var next=new HdrNotice(detail,display);
            notice=next;next.Show();
            await Task.Delay(2600);
            if(notice==next)DismissNotice();
        }catch(Exception ex){Log.DebugRateLimited("notification",ex.Message,TimeSpan.FromSeconds(30));}
    }
    void NotifyPassthrough(List<RunningApp> apps,RunningApp? foreground,GameProfile? p,bool active){
        if(!active||!apps.Any(a=>a.Session==passthroughSession))passthroughSession=0;
        if(!active||foreground==null||!OnDisplay(foreground)||p==null||passthroughSession==foreground.Session||
            !Preferences.AutomaticManagement||!p.ConversionAllowed||!p.AutoActivate||manualSuppressed)return;
        var info=inspector.Check(foreground.Path);
        if(info.Requested(p)||info.SourceUnavailable)return;
        if(!(info.ProtectHdr&&info.Capture(p)==ProcessingPath.Bypass)&&p.Mode!=ConversionMode.NativeHdrPassthrough&&!(p.Mode==ConversionMode.Automatic&&
            ProfilePolicy.ConfirmedHdr(p.Source)&&ProfilePolicy.Resolve(p)==ProcessingPath.Bypass))return;
        passthroughSession=foreground.Session;
        NotifyHdr("HDR passthrough");
    }
}
