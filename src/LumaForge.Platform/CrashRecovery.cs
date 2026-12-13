using System.Text.Json;
namespace LumaForge.Platform;
public static class CrashRecovery
{
    sealed record GammaSnapshot(string Device,ushort[] Red,ushort[] Green,ushort[] Blue);
    static string GammaPath=>Path.Combine(Log.Folder,"gamma-recovery.json");
    static string HdrPath=>Path.Combine(Log.Folder,"hdr-recovery.json");
    public static bool Pending=>File.Exists(GammaPath)||File.Exists(HdrPath);
    // Captured once per process before any new ownership journal is written.
    public static bool Interrupted {get;private set;}
    static CrashRecovery(){Interrupted=Pending;}
    static void Write(string path,object value){Directory.CreateDirectory(Log.Folder);File.WriteAllText(path+".tmp",JsonSerializer.Serialize(value));File.Move(path+".tmp",path,true);}
    public static void SaveGamma(string device,Gdi32.GammaRamp ramp)=>Write(GammaPath,new GammaSnapshot(device,ramp.Red,ramp.Green,ramp.Blue));
    public static void ClearGamma()=>File.Delete(GammaPath);
    public static void SaveHdr(string displayPath,bool original=false)=>Write(HdrPath,new{Display=displayPath,Original=original});
    public static void ClearHdr()=>File.Delete(HdrPath);
    public static void RestoreRamp(string id,Gdi32.GammaRamp ramp){
        var monitor=new MonitorManager().EnumerateMonitors().FirstOrDefault(m=>!string.IsNullOrWhiteSpace(id)&&m.MonitorDevicePath==id)??throw new IOException("Original display unavailable. Gamma recovery retained.");
        string name=monitor.DeviceName;var dc=Gdi32.CreateDC(name,name,null,0);
        try{if(dc==0||!Gdi32.SetDeviceGammaRamp(dc,ref ramp)||!NativeGammaRamp.TryRead(name,out var r,out var g,out var b)||!r.SequenceEqual(ramp.Red)||!g.SequenceEqual(ramp.Green)||!b.SequenceEqual(ramp.Blue))throw new IOException("Gamma restoration could not be verified. Recovery retained.");}finally{if(dc!=0)Gdi32.DeleteDC(dc);}
    }
    public static void Recover(bool keepCurrentHdr=false,bool deferHdrSwitch=false){
        if(!Interrupted)return;
        var errors=new List<Exception>();
        try{if(File.Exists(GammaPath)){
            var s=JsonSerializer.Deserialize<GammaSnapshot>(File.ReadAllText(GammaPath))??throw new InvalidDataException("Invalid recovery file");
            if(s.Red?.Length!=256||s.Green?.Length!=256||s.Blue?.Length!=256)throw new InvalidDataException("Invalid recovery ramp");
            RestoreRamp(s.Device,new(){Red=s.Red,Green=s.Green,Blue=s.Blue});ClearGamma();
        }}catch(Exception e){errors.Add(e);}
        try{if(errors.Count==0&&File.Exists(HdrPath)){
            using var journal=JsonDocument.Parse(File.ReadAllText(HdrPath));var root=journal.RootElement;
            bool original=root.ValueKind!=JsonValueKind.String&&root.GetProperty("Original").GetBoolean();
            string? id=root.ValueKind==JsonValueKind.String?root.GetString():root.GetProperty("Display").GetString();
            var display=new MonitorManager().EnumerateMonitors().FirstOrDefault(m=>!string.IsNullOrWhiteSpace(id)&&m.MonitorDevicePath==id)??throw new IOException("Recovery display disconnected");
            if(keepCurrentHdr||HdrDisplay.Active(display)==original)ClearHdr();
            else if(!deferHdrSwitch){
                HdrDisplay.Set(display,original);
                if(HdrDisplay.Active(display)!=original)throw new IOException("HDR restoration pending");
                ClearHdr();
            }
        }}catch(Exception e){errors.Add(e);}
        Interrupted=Pending;if(errors.Count>0)throw new AggregateException(errors);
    }
}
