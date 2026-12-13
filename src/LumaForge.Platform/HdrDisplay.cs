// Adapted from the previous Windows HDR Manager; see licenses/Gloam-MIT.txt.
using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Text;



namespace LumaForge.Platform;

public static class HdrDisplay
{
    [StructLayout(LayoutKind.Sequential)]
    struct Packet
    {
        public int type, size;
        public Dxgi.LUID adapter;
        public uint target, flags, encoding, bits, mode;
    }
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref Packet p);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref Packet p);
    static Packet Query(MonitorInfo m)
    {
        if (!DisplayConfig.TryGetPathForGdiName(m.DeviceName, out var adapter, out _, out uint target))
            throw new IOException("Display disconnected. Refresh the display list.");
        var p = new Packet { type = 15, size = 36, adapter = adapter, target = target };
        if (DisplayConfigGetDeviceInfo(ref p) != 0)
        {
            p.type = 9;
            p.size = 32;
            if (DisplayConfigGetDeviceInfo(ref p) != 0 || !m.IsHdrCapable || (p.flags & 1) == 0)
                throw new IOException("Windows could not confirm HDR support.");
        }
        else if ((p.flags & 16) == 0) throw new IOException("HDR unavailable on this display.");
        if ((p.flags & 8) != 0) throw new IOException("Windows has restricted HDR on this display.");
        return p;
    }
    public static bool Supported(MonitorInfo m){
        try{var p=Query(m);return p.type==15||(p.flags&1)!=0&&m.IsHdrCapable;}catch(IOException){return false;}
    }
    public static bool Active(MonitorInfo m)
    {
        var p = Query(m);
        return p.type == 15 ? p.mode == 2 : (p.flags & 2) != 0;
    }
    public static void Set(MonitorInfo m, bool on)
    {
        var p = Query(m);
        p.type = p.type == 15 ? 16 : 10;
        p.size = 24;
        p.flags = on ? 1u : 0u;
        int error = DisplayConfigSetDeviceInfo(ref p);
        if (error != 0) throw new System.ComponentModel.Win32Exception(error);
    }

}
