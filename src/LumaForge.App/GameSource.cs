using System.Windows.Controls;
using LumaForge.Core;

namespace LumaForge.App;

public partial class MainWindow
{
    static int GameSourceIndex(SourceStatus source) => ProfilePolicy.IsHdr(source)?1:0;

    SourceStatus EditedGameSource(SourceStatus saved) =>
        SourceOverride.SelectedIndex==GameSourceIndex(saved)?saved:
        SourceOverride.SelectedIndex==1?SourceStatus.ConfirmedNativeHdr:SourceStatus.ConfirmedSdr;

    void RefreshGameSource(GameProfile? profile)
    {
        var running = profile != null && Profiles.SelectedItem is Choice { App: not null };
        SourceOverride.Visibility = ProfileMode.Visibility = running ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        SourceOverrideIdle.Visibility = ProfileModeIdle.Visibility = running ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        GameSourceStatus.Visibility = SourceOverride.Visibility;
        SourceOverride.IsEnabled = running;
        SourceOverride.SelectedIndex = GameSourceIndex(profile?.Source ?? SourceStatus.Unknown);
        ShowGameSourceStatus(profile);
    }

    void GameSourceChanged(object sender, SelectionChangedEventArgs e) =>
        ShowGameSourceStatus(SelectedProfile);

    void ShowGameSourceStatus(GameProfile? profile)
    {
        if (GameSourceStatus == null) return;

        const string guidance = "Use HDR for games already enhanced by Windows Auto HDR or RTX HDR.";
        string evidence = profile == null ? "" : EditedGameSource(profile.Source) switch
        {
            SourceStatus.ProbableSdr => "Settings hint: likely SDR. ",
            SourceStatus.ProbableHdr => "Settings hint: likely HDR. ",
            SourceStatus.WindowsAutoHdr => "Saved source: Windows Auto HDR. ",
            SourceStatus.NvidiaRtxHdr => "Saved source: NVIDIA RTX HDR. ",
            SourceStatus.OtherHdr => "Saved source: other HDR processing. ",
            _ => ""
        };
        GameSourceStatus.Text = evidence + guidance;
    }
}
