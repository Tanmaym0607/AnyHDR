using System.Text.Json;

namespace LumaForge.Core;

// Compatibility with a rendering add-on is independent of the source's dynamic range.
public enum IntegrationStatus { Unknown, Protected, UnverifiedBuild, MissingAddon, Ready, CaptureBlocked, StoryModeChoice }
public enum GameOutput { Unknown, Sdr, Pq, ScRgb }

public readonly record struct GameEvidence(
    IntegrationStatus Status, bool ExternalHdr=false, bool HdrConfigured=false,
    bool SourceUnavailable=false, string? Build=null, bool Pq=false)
{
    public bool CanEnable => Status==IntegrationStatus.Ready && !ExternalHdr && HdrConfigured && Pq &&
                             !SourceUnavailable && Build==GameCompatibility.CyberpunkBuild;
    public bool CanRequest(GameProfile? profile)=>CanEnable && profile is {ConversionAllowed:true}
        && profile.Source is not (SourceStatus.WindowsAutoHdr or SourceStatus.NvidiaRtxHdr or SourceStatus.OtherHdr)
        && profile.Mode is not (ConversionMode.Disabled or ConversionMode.GammaOnly or ConversionMode.NativeHdrPassthrough);
    public bool Requested(GameProfile? profile)=>CanRequest(profile)&&profile!=null&&
        (profile.AdvancedHdrBuild!=null?profile.AdvancedHdrBuild==Build:
         profile.PreferAdvancedHdr&&Path.GetFileName(profile.Executable).Equals("Cyberpunk2077.exe",StringComparison.OrdinalIgnoreCase));
    public bool ProtectHdr=>ExternalHdr||HdrConfigured||SourceUnavailable;

    public ProcessingPath Capture(GameProfile? profile,bool manual=false){
        if(Status==IntegrationStatus.CaptureBlocked||ExternalHdr||SourceUnavailable||Requested(profile))
            return ProcessingPath.Bypass;
        var path=ProfilePolicy.Resolve(profile,manual);
        if(HdrConfigured&&path==ProcessingPath.ReconstructSdr)return ProcessingPath.Bypass;
        return path;
    }

    public string Reason {
        get {
            if(Status==IntegrationStatus.CaptureBlocked)return "Window capture is unavailable. The original game is preserved.";
            if(Status==IntegrationStatus.Protected)return "Anti-cheat risk · In-game processing is blocked. Unauthorised add-ons can lead to an account ban. Use external capture only where permitted.";
            if(ExternalHdr)return "RenoDX is present. AnyHDR will leave the game output untouched to prevent double processing.";
            if(SourceUnavailable)return "Game HDR settings could not be verified. Conversion is paused to prevent double processing.";
            if(Status==IntegrationStatus.StoryModeChoice)return "No GTA V scene renderer is available. AnyHDR cannot distinguish Story Mode from GTA Online.";
            return Status switch {
                IntegrationStatus.UnverifiedBuild=>"No compatible renderer for this game build.",
                IntegrationStatus.MissingAddon=>"Cyberpunk 2077 · Requires the optional AnyHDR.Cyberpunk.addon64 and ReShade 6.8.0 with add-on support in the game folder.",
                IntegrationStatus.Ready when !Pq=>"Select HDR10 PQ in Cyberpunk and restart the game to use the add-on.",
                IntegrationStatus.Ready=>"Cyberpunk 2077 · HDR10 PQ. Enable to use scene colour before the final game output. Restart after installing the add-on.",
                _=>"Compatibility unverified. No matching in-game renderer. For SDR conversion, turn off Auto HDR and RTX HDR first."
            };
        }
    }
}
public static class GameCompatibility {
    public const string CyberpunkBuild="D9E567071CF23B4D7BA2CC6C2E9C2333DA43292ABA3A5A5405C4752B90D299B2";
    // Conservative title restrictions, including titles sharing an online and offline executable.
    // Absence from this set never authorises an integration.
    static readonly HashSet<string> Restricted=new(StringComparer.OrdinalIgnoreCase){
        "RobloxPlayerBeta","TslGame","GTA5_Enhanced_BE","GTA5_BE","FortniteClient-Win64-Shipping",
        "VALORANT-Win64-Shipping","destiny2","r5apex","RainbowSix","cs2","League of Legends","Overwatch"
    };
    public static bool ProtectedTitle(string exe)=>Restricted.Contains(Path.GetFileNameWithoutExtension(exe));
    public static bool OffersStoryMode(string exe)=>Path.GetFileNameWithoutExtension(exe).ToUpperInvariant() is "GTA5" or "GTA5_ENHANCED";
    public static GameOutput CyberpunkHdr(JsonElement node){
        if(node.ValueKind==JsonValueKind.Object){
            if(node.TryGetProperty("name",out var name)&&name.ValueKind==JsonValueKind.String&&name.GetString()=="HDRModes"
               &&node.TryGetProperty("value",out var value)&&value.ValueKind==JsonValueKind.String)
                return value.GetString() switch { "HDR10_PQ"=>GameOutput.Pq, "HDR10_scRGB" or "HDR10_SCRGB"=>GameOutput.ScRgb,
                    "Off" or "None" or "SDR"=>GameOutput.Sdr, _=>GameOutput.Unknown };
            foreach(var property in node.EnumerateObject()){
                var found=CyberpunkHdr(property.Value);
                if(found!=GameOutput.Unknown)return found;
            }
        }else if(node.ValueKind==JsonValueKind.Array){
            foreach(var item in node.EnumerateArray()){
                var found=CyberpunkHdr(item);
                if(found!=GameOutput.Unknown)return found;
            }
        }
        return GameOutput.Unknown;
    }
}
