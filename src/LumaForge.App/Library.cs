using System.IO;
using System.Windows;
using System.Windows.Controls;
using LumaForge.Core;
using LumaForge.Platform;
using Button=System.Windows.Controls.Button;
using ListBox=System.Windows.Controls.ListBox;
using TextBox=System.Windows.Controls.TextBox;
namespace LumaForge.App;
public partial class MainWindow {
    async void InspectSource(object sender,RoutedEventArgs e){
        if(SelectedProfile is not GameProfile profile){Status.Text="Choose a saved game profile first.";return;}
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Game settings|*.ini;*.cfg;*.json;*.txt"};
        if(dialog.ShowDialog()!=true)return;
        try{
            string file=dialog.FileName;
            if(new FileInfo(file).Length>2097152)throw new IOException("Select a settings file under 2 MB");
            var result=await Task.Run(()=>ProfilePolicy.InspectConfig(File.ReadLines(file)));
            if(!ReferenceEquals(SelectedProfile,profile)||closing)return;
            Evidence.Text=$"Config hint · {result} · runtime signal unknown";
            if(result==SourceStatus.ProbableHdr&&activeProfile==profile&&sessionPath==ProcessingPath.ReconstructSdr){
                BlockSession();Stop();
            }
            if(result!=SourceStatus.Unknown&&!ProfilePolicy.ConfirmedHdr(profile.Source)&&profile.Source!=SourceStatus.ConfirmedSdr){
                profile.Source=result;
                RefreshGameSource(profile);
                Save();
            }
        }catch(Exception ex){Report(ex);}
    }
    Task<IReadOnlyList<LibraryGame>>? scanning;
    async Task Discover(){
        try{scanning??=Task.Run(GameLibrary.Scan);library=await scanning;if(!closing)RefreshRunning(await Task.Run(EnumerateApps));}
        catch(Exception e){Report(e);}finally{scanning=null;}
    }
    sealed record Choice(string Name,string Path,string Store,RunningApp? App,GameProfile? Profile){
        // WPF indexes selection by hash. Editing a profile must not change that key.
        public bool Equals(Choice? other)=>other!=null&&Name==other.Name&&Path==other.Path&&Store==other.Store&&App==other.App&&ReferenceEquals(Profile,other.Profile);
        public override int GetHashCode()=>HashCode.Combine(Name,Path,Store,App);
        public System.Windows.Media.ImageSource? GameIcon => ReadIcon(Path);
        public static System.Windows.Media.ImageSource? ReadIcon(string path){
            try{
                if(!System.IO.Path.IsPathFullyQualified(path)||path.StartsWith(@"\\")||!File.Exists(path))return null;
                using var icon=System.Drawing.Icon.ExtractAssociatedIcon(path);
                if(icon==null)return null;
                var image=System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromWidthAndHeight(20,20));image.Freeze();return image;
            }catch(Exception){return null;}
        }
        public bool ConversionAllowed=>Profile?.ConversionAllowed==true;
        public string Description {
            get {
                string state=App!=null?"Running":Store=="Profile"?"Saved":$"Installed · {Store}";
                string source=ProfilePolicy.Classify(Profile) switch {
                    SourceStatus.ConfirmedNativeHdr=>"Native HDR", SourceStatus.ConfirmedSdr=>"SDR",
                    SourceStatus.WindowsAutoHdr=>"Windows Auto HDR",SourceStatus.NvidiaRtxHdr=>"NVIDIA RTX HDR",SourceStatus.OtherHdr=>"Other HDR",
                    SourceStatus.ProbableHdr=>"Likely HDR", SourceStatus.ProbableSdr=>"Likely SDR", _=>"Source unknown"
                };
                var preset=TonePresets.Choices.FirstOrDefault(pair=>pair.Value==Profile?.Tone).Key??"Custom";
                return $"{state} · {source} · {preset}";
            }
        }
        public string Label=>$"{(App==null?"Installed":"Running")} · {Name} · {Store} · {System.IO.Path.GetFileName(Path)} · {ProfilePolicy.Classify(Profile)}{(Profile!=null?" · saved":"")}";
    }
    async void ScanLibraries(object sender,RoutedEventArgs e){
        ScanGamesButton.IsEnabled=false;Status.Text="Scanning game libraries…";
        try{
            await Discover();var apps=await Task.Run(EnumerateApps);if(closing)return;
            var choices=new List<Choice>();
            foreach(var a in apps){
                var profile=ProfilePolicy.Select(Preferences.Profiles,a.Path,a.ProcessName);
                var game=library.FirstOrDefault(g=>g.Includes(a.Path));
                if(!ProfilePolicy.Eligible(a.ProcessName)&&profile==null)continue;
                choices.Add(new(profile?.Name??game?.Name??a.ProcessName,a.Path,game?.Store??"Window",a,profile));
            }
            foreach(var g in library.Concat(Preferences.Profiles.Select(p=>new LibraryGame(p.Name,p.Executable,"Profile")))){
                if(ProfilePolicy.IsWallpaper(g.Executable))continue;
                var p=ProfilePolicy.Select(Preferences.Profiles,g.Executable,System.IO.Path.GetFileNameWithoutExtension(g.Executable));
                if(!choices.Any(c=>c.Path.Equals(g.Executable,StringComparison.OrdinalIgnoreCase)||p!=null&&c.Profile==p))choices.Add(new(g.Name,g.Executable,g.Store,null,p));
            }
            choices=choices.OrderByDescending(c=>c.App!=null).ThenByDescending(c=>c.Profile?.LastUsed).ThenByDescending(c=>c.Store!="Window").ThenBy(c=>c.Name).ToList();
            var dialog=new Window{Owner=this,Title="AnyHDR · Games",Width=790,Height=515,MinWidth=480,MinHeight=320,Background=Background,Foreground=Foreground,Resources=Resources,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var panel=new DockPanel{Margin=new(18)};dialog.Content=panel;
            var search=new TextBox{ToolTip="Search game, store or executable"};var hint=new TextBlock{Text="Search running windows and installed games · Ctrl-click to add several"};
            var list=new ListBox{ItemTemplate=(DataTemplate)FindResource("GameChoice"),SelectionMode=System.Windows.Controls.SelectionMode.Extended,ItemsSource=choices};
            var add=new Button{Content="Add and select",IsDefault=true};
            DockPanel.SetDock(hint,Dock.Top);DockPanel.SetDock(search,Dock.Top);DockPanel.SetDock(add,Dock.Bottom);
            panel.Children.Add(hint);panel.Children.Add(search);panel.Children.Add(add);panel.Children.Add(list);
            search.TextChanged+=(_,_)=>list.ItemsSource=choices.Where(c=>c.Label.Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
            void Confirm(){
                if(list.SelectedItems.Count==0){hint.Text="Select a game first.";return;}
                RunningApp? running=null;GameProfile? last=null;
                foreach(Choice c in list.SelectedItems){
                    running??=c.App;
                    string path=GameLibrary.ProfilePath(c.Path);
                    last=ProfilePolicy.Select(Preferences.Profiles,c.Path,System.IO.Path.GetFileNameWithoutExtension(path));
                    if(last==null){var installed=library.FirstOrDefault(g=>g.Includes(c.Path));
                        last=new(){Name=c.Name,Executable=installed==null?path:GameLibrary.ProfilePath(installed.Executable),Tone=Preferences.Tone,AlternateExecutables=installed?.Variants.ToList()??[]};Preferences.Profiles.Add(last);}
                }
                RefreshProfileList();Save();dialog.Close();
                if(running!=null){if(engine!=null&&targetWindow!=running.Handle)Stop();RefreshRunning(apps);RunningApps.SelectedItem=RunningApps.Items.Cast<RunningApp>().FirstOrDefault(a=>a.Handle==running.Handle);Status.Text="Game selected. Press HDR for an SDR source.";}
                else{SelectProfile(last);Status.Text="Saved. Launch the game to select its running window.";}
            }
            add.Click+=(_,_)=>Confirm();list.MouseDoubleClick+=(_,_)=>{if(list.SelectedItem!=null)Confirm();};dialog.Loaded+=(_,_)=>search.Focus();
            Status.Text=$"{library.Count} installed candidates · {choices.Count(c=>c.App!=null)} running windows";dialog.ShowDialog();
        }catch(Exception ex){Report(ex);}finally{ScanGamesButton.IsEnabled=true;}
    }
}
