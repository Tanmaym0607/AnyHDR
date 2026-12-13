namespace LumaForge.Platform;
public static class Log
{
    static readonly object Gate=new();
    static readonly Dictionary<string,DateTime> Last=[];
    public static string Folder {get;set;}=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaForge","HDR");
    public static void Info(string message){lock(Gate){try{Directory.CreateDirectory(Folder);string file=Path.Combine(Folder,"diagnostics.log");if(File.Exists(file)&&new FileInfo(file).Length>2_000_000)File.Move(file,file+".old",true);File.AppendAllText(file,$"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");}catch(IOException){ }catch(UnauthorizedAccessException){ }}}
    public static void Error(string message)=>Info("ERROR "+message);
    public static void DebugRateLimited(string key,string message,TimeSpan interval){lock(Gate){if(Last.TryGetValue(key,out var t)&&DateTime.UtcNow-t<interval)return;Last[key]=DateTime.UtcNow;Info(message);}}
}
