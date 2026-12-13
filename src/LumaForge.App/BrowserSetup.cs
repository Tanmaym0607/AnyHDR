using System.Diagnostics;
using System.IO;
using LumaForge.Core;
using LumaForge.Platform;
using System.Reflection;
using System.Windows;

namespace LumaForge.App;

public partial class MainWindow
{
    static string? BuildValue(string key) => typeof(MainWindow).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value;

    void OpenPlaybackGuide(object sender,RoutedEventArgs e)
    {
        try {
            var repo=BuildValue("AnyHdrRepository");
            if(!string.IsNullOrWhiteSpace(repo))
                Process.Start(new ProcessStartInfo($"https://github.com/{repo}/blob/HEAD/BROWSER_SETUP.md"){UseShellExecute=true});
            else {
                var guide=new Window{Owner=this,Title="Browser installation guide",Width=650,Height=560,
                    WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground};
                guide.Content=new System.Windows.Controls.ScrollViewer{Content=new System.Windows.Controls.TextBlock{
                    Text=string.Join("\n",File.ReadLines(Path.Combine(AppContext.BaseDirectory,"BROWSER_SETUP.md"))
                        .Where(line=>!line.StartsWith("![")).Select(line=>line.TrimStart('#',' '))),
                    TextWrapping=TextWrapping.Wrap,Margin=new Thickness(22),FontSize=15,Foreground=System.Windows.Media.Brushes.White}};
                guide.ShowDialog();
            }
        } catch(Exception ex){SetupSteps.Text=ex.Message;}
    }

    record BrowserChoice(string Id,string Title,string Page,string[] Vendors,string? Exe=null,bool Default=false)
    {
        public override string ToString()=>Title+(Default?" (Default browser)":"");
    }
    static readonly BrowserChoice[] choices=[
        new("brave","Brave","brave://extensions",[@"BraveSoftware\Brave-Browser",@"Google\Chrome"]),
        new("chrome","Chrome","chrome://extensions",[@"Google\Chrome"]),
        new("msedge","Edge","edge://extensions",[@"Microsoft\Edge"]),
        new("firefox","Firefox","about:debugging#/runtime/this-firefox",["Mozilla"]),
        new("other","Other Chromium","chrome://extensions",[@"Google\Chrome"])
    ];
    BrowserChoice SelectedBrowser=>SetupBrowser.SelectedItem as BrowserChoice??choices[^1];
    string CompanionFolder=>Path.Combine(AppContext.BaseDirectory,SelectedBrowser.Id=="firefox"?"browser-extension-firefox":"browser-extension");
    const string HostId="com.lumaforge.hdr";
    static string HostKey(string vendor)=>$@"Software\{vendor}\NativeMessagingHosts\{HostId}";
    static string? ReadKey(string key,string name=""){
        try{return Microsoft.Win32.Registry.GetValue(key,name,null) as string;}catch{return null;}
    }
    void LoadBrowsers(bool repair){
        var prog=ReadKey(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice","ProgId")??"";
        foreach(var b in choices){
            var exe=new[]{"HKEY_CURRENT_USER","HKEY_LOCAL_MACHINE"}.Select(root=>
                ReadKey(root+@"\Software\Microsoft\Windows\CurrentVersion\App Paths\"+b.Id+".exe")?.Trim('"'))
                .FirstOrDefault(File.Exists);
            if(b.Id!="other"&&exe==null)continue;
            var prefix=b.Id=="msedge"?"MSEdge":b.Id;
            var item=b with{Exe=exe,Default=prog.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)};
            SetupBrowser.Items.Add(item);
            if(item.Default)SetupBrowser.SelectedItem=item;
            if(repair&&Preferences.YouTubeCompanion&&File.Exists(RegistrationFlag(b))){
                try{RegisterHost(b);}catch(Exception ex){SetupSteps.Text="Host repair failed. "+ex.Message;}
            }
        }
        if(SetupBrowser.SelectedIndex<0)SetupBrowser.SelectedIndex=0;
        ShowBrowserStatus();
    }
    static string RegistrationFlag(BrowserChoice b)=>Path.Combine(Log.Folder,"BrowserHost",b.Id+".enabled");
    static void RegisterHost(BrowserChoice b){
        var host=Path.Combine(AppContext.BaseDirectory,"BrowserHost","LumaForge.BrowserHost.exe");
        if(!File.Exists(host))throw new FileNotFoundException("The browser host is missing. Install the full AnyHDR package.");
        bool firefox=b.Id=="firefox";
        var config=new Dictionary<string,object>{
            ["name"]=HostId,["description"]="AnyHDR local HDR companion",["type"]="stdio",["path"]=host,
            [firefox?"allowed_extensions":"allowed_origins"]=new[]{firefox?"anyhdr@anyhdr.local":"chrome-extension://nkhanmaligjpihoflagacomnfcpnodlh/"}
        };
        var dir=Directory.CreateDirectory(Path.Combine(Log.Folder,"BrowserHost"));
        var file=Path.Combine(dir.FullName,firefox?"firefox.json":"chromium.json");
        var content=System.Text.Json.JsonSerializer.Serialize(config);
        if(!File.Exists(file)||File.ReadAllText(file)!=content)File.WriteAllText(file,content);
        foreach(var vendor in b.Vendors){
            if(ReadKey(@"HKEY_CURRENT_USER\"+HostKey(vendor))==file)continue;
            using var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(HostKey(vendor));
            key.SetValue("",file);
        }
    }
    bool markerActive;
    string? installing;
    void SetupBrowserChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e){
        installing=null;
        if(SetupSteps!=null){SetupSteps.Text="";ShowBrowserStatus();}
    }
    void SetupCompanion(object sender,RoutedEventArgs e){
        try{
            var b=SelectedBrowser;
            bool firefox=b.Id=="firefox";
            var manifest=Path.Combine(CompanionFolder,"manifest.json");
            if(!File.Exists(manifest))throw new FileNotFoundException("Extension files missing. Install the full AnyHDR package.");
            RegisterHost(b);
            File.WriteAllText(RegistrationFlag(b),"");
            Companion.IsChecked=Preferences.YouTubeCompanion=true;
            Save();
            var store=BuildValue(firefox?"FirefoxListing":b.Id=="msedge"?"EdgeListing":"ChromeListing");
            bool listed=Uri.TryCreate(store,UriKind.Absolute,out var link)&&link.Scheme=="https"&&
                link.Host is "chromewebstore.google.com" or "microsoftedge.microsoft.com" or "addons.mozilla.org";
            if(!listed)System.Windows.Clipboard.SetText(firefox?manifest:CompanionFolder);
            installing=b.Id;
            SetupSteps.Text=listed?"Confirm installation in your browser, then reload the video.":
                $"Open {b.Page}. "+(firefox?"Choose This Firefox → Load Temporary Add-on and paste the manifest path. Repeat after restart.":
                "Enable Developer mode → Load unpacked. Paste the copied folder path. If installed, click Reload.")+" Reload your video tab.";
            if(b.Exe!=null){
                var start=new ProcessStartInfo(b.Exe){UseShellExecute=false};
                start.ArgumentList.Add(listed?store!:b.Page);
                Process.Start(start);
            }else if(listed)Process.Start(new ProcessStartInfo(store!){UseShellExecute=true});
            SyncVideoState();
        }catch(Exception ex){SetupSteps.Text=ex.Message;}
    }
    void ShowBrowserStatus(){
        if(ConnectionStatus==null)return;
        var live=feeds.Values.Where(f=>DateTimeOffset.UtcNow-f.At<TimeSpan.FromSeconds(90)).Select(f=>f.Signal).ToArray();
        var names=live.Select(v=>choices.FirstOrDefault(b=>b.Id==BrowserPolicy.Identify(v.Browser))?.Title??"Chromium").Distinct();
        var connected=live.Any(v=>(BrowserPolicy.Identify(v.Browser)??"other")==SelectedBrowser.Id);
        if(connected&&installing==SelectedBrowser.Id){installing=null;SetupSteps.Text="";}
        InstallButton.Content=connected?"Repair connection":"Install extension";
        ConnectionStatus.Text=!Preferences.YouTubeCompanion?"Disabled · enable under Advanced browser settings":
            paused||!Preferences.AutomaticManagement?"Automation paused":live.Length>0?"● Connected to "+string.Join(", ",names):
            SelectedBrowser.Id=="other"?"Manual setup · compatibility depends on browser support":"○ Not connected";
        var videos=live.SelectMany(v=>v.Expand()).Where(v=>v.Playing&&!v.Skip).ToArray();
        var formats=videos.Select(v=>v.Transfer switch{"pq"=>"Native HDR (PQ)","hlg"=>"Native HDR (HLG)","sdr"=>"SDR",_=>"Unknown transfer"}+(v.NativeHdrAvailable?" · HDR format available":"")).Distinct();
        var details=new List<string>();
        if(markerActive&&Preferences.VideoMarkers&&!paused)details.Add("Userscript detected");
        if(Preferences.GlobalVideo==BrowserMode.Manual)details.Add("Browser HDR off");
        if(videos.Length>0)details.Add("Playing · "+string.Join(", ",formats));
        else if(live.Length>0)details.Add("Waiting for playback");
        if(live.Length>0)details.Add("Windows HDR "+(lastHdrObserved switch{true=>"on",false=>"off",_=>"unknown"}));
        PlaybackStatus.Text=string.Join("   |   ",details);
        PlaybackStatus.Visibility=details.Count==0?Visibility.Collapsed:Visibility.Visible;
    }
}
