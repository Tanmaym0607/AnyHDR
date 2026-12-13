using System.Diagnostics;
using System.Runtime.InteropServices;
using LumaForge.Core;
internal static class ParentBrowser
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Entry{
        public uint Size,Usage,ProcessId;public nuint DefaultHeap;public uint ModuleId,Threads,ParentId;public int Priority;public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string Executable;
    }
    [DllImport("kernel32.dll")]static extern nint CreateToolhelp32Snapshot(uint flags,uint process);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool Process32FirstW(nint snapshot,ref Entry entry);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool Process32NextW(nint snapshot,ref Entry entry);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(nint handle);
    public static string Identify(){
        nint snapshot=CreateToolhelp32Snapshot(2,0);if(snapshot==-1)return "Unknown";
        try{
            var entry=new Entry{Size=(uint)Marshal.SizeOf<Entry>(),Executable=""};if(!Process32FirstW(snapshot,ref entry))return "Unknown";
            // Some Chromium versions launch native messaging through cmd.exe.
            var processes=new Dictionary<uint,(uint Parent,string File)>();
            do{processes[entry.ProcessId]=(entry.ParentId,entry.Executable);}while(Process32NextW(snapshot,ref entry));
            uint id=(uint)Environment.ProcessId;
            for(int depth=0;depth<3&&processes.TryGetValue(id,out var child)&&processes.TryGetValue(child.Parent,out var parent);depth++){
                if(BrowserPolicy.Identify(parent.File) is {} browser)return browser;
                if(!parent.File.Equals("cmd.exe",StringComparison.OrdinalIgnoreCase))break;
                id=child.Parent;
            }
        }catch(ArgumentException){ }catch(System.ComponentModel.Win32Exception){ }finally{CloseHandle(snapshot);}
        return "Unknown";
    }
}
