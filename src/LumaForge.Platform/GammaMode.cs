// Adapted from halideworks/gloam; MIT license in licenses/Gloam-MIT.txt.
namespace LumaForge.Platform
{
    public enum GammaMode
    {
        Gamma22,        // 2.2 - general PC use
        Gamma24,        // 2.4 - BT.1886 dark room
        WindowsDefault, // Identity / bypass (preserve persisted value 2)
        Gamma26 = 3,   // 2.6 - deeper shadows for dark-room viewing
        Gamma20 = 4,
        Gamma23 = 5
    }
}

