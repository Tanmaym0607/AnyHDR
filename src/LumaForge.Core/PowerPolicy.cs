namespace LumaForge.Core;

public enum PowerAction { None, Disable, Restore }

// One decision per restriction interval. A subsequent Windows change wins.
public sealed class PowerPolicy
{
    public bool Restricted { get; private set; }
    bool restore;
    bool batteryInterval;

    public static bool Blocks(Settings s, VideoPower p) =>
        p.OnAc.HasValue && ((s.DisableHdrOnBattery && p.OnAc == false) ||
                            (s.DisableHdrInSaver && p.Saver));

    public static bool Blocks(Settings s, VideoPower p, bool nativeVideo) =>
        p.OnAc.HasValue && ((s.DisableHdrOnBattery && p.OnAc == false &&
                             !(nativeVideo && s.NativeBattery)) ||
                            (s.DisableHdrInSaver && p.Saver));

    public static bool Pauses(Settings s, VideoPower p) =>
        Blocks(s,p) || (s.PauseConversionOnBattery && p.OnAc == false);

    public PowerAction Observe(Settings s, VideoPower p, bool active, bool owned, bool nativeVideo = false)
    {
        if (!p.OnAc.HasValue) return PowerAction.None;
        if (Blocks(s,p,nativeVideo))
        {
            batteryInterval |= s.DisableHdrOnBattery && p.OnAc == false;
            if (Restricted)
            {
                if (active) restore = false;
                return PowerAction.None;
            }
            Restricted = true;
            // Temporary game/video HDR must be reacquired through its live owner.
            restore = active && !owned;
            return active ? PowerAction.Disable : PowerAction.None;
        }
        bool resume = restore && !active && (!batteryInterval || !p.OnAc.Value || s.RestoreHdrOnAc);
        Restricted = restore = batteryInterval = false;
        return resume ? PowerAction.Restore : PowerAction.None;
    }
}
