using System.Windows;

namespace LumaForge.App;

public partial class MainWindow
{
    void ShellSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Pages != null) Pages.Tag = e.NewSize.Width < 1000 ? "Compact" : null;
    }

    void ResetBlackStrength(object sender, RoutedEventArgs e) => BlackSlider.Value = 30;
}
