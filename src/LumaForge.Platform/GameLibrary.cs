using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
namespace LumaForge.Platform;
public sealed record LibraryGame(string Name,string Executable,string Store){public string[] Variants {get;init;}=[]; public bool Includes(string path)=>Executable.Equals(path,StringComparison.OrdinalIgnoreCase)||Variants.Contains(path,StringComparer.OrdinalIgnoreCase);public string Label=>$"{Name} · {Path.GetFileName(Executable)} · {Store} · HDR status unknown";}
public static class GameLibrary
{
    public static string ProfilePath(string exe)=>Path.GetFileName(exe).Equals("RobloxPlayerBeta.exe",StringComparison.OrdinalIgnoreCase)?"RobloxPlayerBeta.exe":exe;
    static bool Eligible(string path){
        string name=Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        string[] helpers=["launcher","setup","unins","crash","anticheat","redist","helper","server","benchmarktool","vc_redist","unitycrash","dotnet","installscript","systeminfo","cefsubprocess","easyanticheat","updater","dxsetup","prereq","reporter","diagnostic"];
        return !helpers.Any(name.Contains)&&!path.Split(Path.DirectorySeparatorChar).Any(segment=>segment.Equals("_CommonRedist",StringComparison.OrdinalIgnoreCase));
    }
    static string VariantKey(string path)=>Regex.Replace(RankName(Path.GetFileNameWithoutExtension(path)), "(dx11|dx12|d3d11|d3d12|vulkan|win64shipping|win64|x64)$","");
    static string RankName(string name)=>new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    public static IReadOnlyList<LibraryGame> Scan(){
        var result=new List<LibraryGame>();
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roblox=Path.Combine(local,"Roblox","Versions");
        if(Directory.Exists(roblox))foreach(string version in Directory.EnumerateDirectories(roblox)){
            string exe=Path.Combine(version,"RobloxPlayerBeta.exe");if(File.Exists(exe))result.Add(new("Roblox",exe,"Roblox"));
        }
        using var steamKey=Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        if(steamKey?.GetValue("SteamPath") is string steam){
            var libraries=new HashSet<string>(StringComparer.OrdinalIgnoreCase){steam};
            string folders=Path.Combine(steam,"steamapps","libraryfolders.vdf");
            if(File.Exists(folders))foreach(Match match in Regex.Matches(File.ReadAllText(folders),"\"path\"\\s*\"([^\"]+)\""))libraries.Add(match.Groups[1].Value.Replace("\\\\","\\"));
            foreach(string library in libraries){
                string apps=Path.Combine(library,"steamapps");if(!Directory.Exists(apps))continue;
                foreach(string file in Directory.EnumerateFiles(apps,"appmanifest_*.acf"))try{
                    string text=File.ReadAllText(file);
                    string Field(string key)=>Regex.Match(text,"\""+key+"\"\\s*\"([^\"]+)\"").Groups[1].Value;
                    string install=Field("installdir"),name=Field("name");if(install.Length==0||Path.IsPathRooted(install)||install.Contains(".."))continue;
                    if(new[]{"redistributable","bonus content","ubisoft connect services","wallpaper engine","lossless scaling"}.Any(t=>name.Contains(t,StringComparison.OrdinalIgnoreCase)))continue;
                    string root=Path.Combine(apps,"common",install);if(!Directory.Exists(root))continue;
                    var options=new EnumerationOptions{RecurseSubdirectories=true,MaxRecursionDepth=3,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
                    var choices=Directory.EnumerateFiles(root,"*.exe",options).Take(200).Where(Eligible)
                        .OrderByDescending(exe=>RankName(Path.GetFileNameWithoutExtension(exe))==RankName(name))
                        .ThenByDescending(exe=>new FileInfo(exe).Length).Take(12).ToArray();
                    if(choices.Length>0)result.Add(new(name,choices[0],"Steam"){Variants=choices.Skip(1).Where(p=>VariantKey(p)==VariantKey(choices[0])).ToArray()});
                }catch(IOException ex){Log.Info("Library manifest: "+ex.Message);}catch(UnauthorizedAccessException){ }
            }
        }
        string epic=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"Epic","EpicGamesLauncher","Data","Manifests");
        if(Directory.Exists(epic))foreach(string file in Directory.EnumerateFiles(epic,"*.item"))try{
            using var doc=JsonDocument.Parse(File.ReadAllText(file));var r=doc.RootElement;
            if(r.TryGetProperty("InstallLocation",out var install)&&r.TryGetProperty("LaunchExecutable",out var launch)&&r.TryGetProperty("DisplayName",out var name)){
                string exe=Path.GetFullPath(Path.Combine(install.GetString()??"",launch.GetString()??""));
                if(File.Exists(exe)&&exe.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&Eligible(exe))result.Add(new(name.GetString()??"Game",exe,"Epic"));
            }
        }catch(Exception ex)when(ex is IOException or JsonException or ArgumentException){Log.Info("Epic manifest: "+ex.Message);}
        foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64})
        foreach(var (store,keyName) in new[]{("GOG",@"SOFTWARE\GOG.com\Games"),("Ubisoft",@"SOFTWARE\Ubisoft\Launcher\Installs"),("EA",@"SOFTWARE\EA Games")})try{
            using var hive=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view);using var root=hive.OpenSubKey(keyName);if(root==null)continue;
            foreach(string id in root.GetSubKeyNames().Take(500)){
                using var game=root.OpenSubKey(id);
                string? folder=(game?.GetValue("path")??game?.GetValue("InstallDir")??game?.GetValue("Install Dir")) as string;
                if(folder==null||!Path.IsPathFullyQualified(folder)||!Directory.Exists(folder))continue;
                string name=game?.GetValue("gameName") as string??new DirectoryInfo(folder).Name;
                string? exe=game?.GetValue("exe") as string;
                if(exe!=null)exe=Path.Combine(folder,exe);
                if(!File.Exists(exe))exe=Directory.EnumerateFiles(folder,"*.exe",new EnumerationOptions{RecurseSubdirectories=true,MaxRecursionDepth=3,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint}).Take(100).Where(Eligible).OrderByDescending(f=>new FileInfo(f).Length).FirstOrDefault();
                if(exe!=null&&Eligible(exe))result.Add(new(name,exe,store));
            }
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException){Log.Info(store+" scan: "+ex.Message);}
        foreach(var drive in DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed)){
            string root=Path.Combine(drive.Name,"XboxGames");if(!Directory.Exists(root))continue;
            foreach(var folder in Directory.EnumerateDirectories(root,"*",new EnumerationOptions{IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint}).Take(500))try{
                var content=Path.Combine(folder,"Content");var config=Path.Combine(content,"MicrosoftGame.Config");
                if(!File.Exists(config)||new FileInfo(config).Length>1024*1024)continue;
                foreach(var node in System.Xml.Linq.XDocument.Load(config).Descendants()){
                    string? rel=node.Attribute("Executable")?.Value;if(rel==null||Path.IsPathRooted(rel)||rel.Contains(".."))continue;
                    var exe=Path.Combine(content,rel);if(File.Exists(exe)&&Eligible(exe))result.Add(new(Path.GetFileName(folder),exe,"Xbox"));
                }
            }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Xml.XmlException){Log.Info("Xbox scan: "+ex.Message);}
        }
        return result.Where(g=>g.Executable.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&Eligible(g.Executable)).Select(g=>g with{Executable=Path.GetFullPath(g.Executable),Variants=g.Variants.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()}).DistinctBy(x=>ProfilePath(x.Executable),StringComparer.OrdinalIgnoreCase).OrderBy(x=>x.Name).ToArray();
    }
}
