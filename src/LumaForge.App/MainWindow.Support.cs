using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
namespace LumaForge.App;

public partial class MainWindow
{
    private void LoadSupportLinks()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "support-links.json");
        Dictionary<string,string>? links = null;
        try
        {
            if (File.Exists(path))
                links = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Debug.WriteLine(ex.Message);
        }

        links ??= new();
        var repository = BuildValue("AnyHdrRepository");
        if (string.IsNullOrWhiteSpace(links.GetValueOrDefault("repository")) &&
            repository?.StartsWith("Tanmaym0607/", StringComparison.OrdinalIgnoreCase) == true)
            links["repository"] = "https://github.com/" + repository;

        object Option(string key, string host, string icon, string title, string description)
        {
            bool available = Uri.TryCreate(links?.GetValueOrDefault(key), UriKind.Absolute, out var url)
                && url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.UserInfo.Length == 0
                && (url.Host == host || url.Host == "www." + host) && url.AbsolutePath.Length > 1;
            if (key == "repository" && (!available || url!.Segments.Length != 3 ||
                !url.Segments[1].Equals("Tanmaym0607/", StringComparison.OrdinalIgnoreCase)))
            {
                title = "GitHub profile";
                description = "Visit @Tanmaym0607 on GitHub.";
                url = new Uri("https://github.com/Tanmaym0607");
                available = true;
            }
            return new { Icon = icon, Title = title, Description = description, Available = available,
                Url = available ? url : null, Action = "↗" };
        }
        SupportLinks.ItemsSource = new[] {
            Option("repository", "github.com", "☆", "Star on GitHub", "Support the project for free."),
            Option("sponsors", "github.com", "♡", "GitHub Sponsors", "Sponsor ongoing development."),
            Option("coffee", "buymeacoffee.com", "☕", "Buy Me a Coffee", "Make a one-time contribution.")
        };
    }

    private void OpenSupportLink(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: Uri url }) return;
        try { Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception)
        {
            System.Windows.MessageBox.Show(this, $"Could not open your browser.\n{url}", "Support AnyHDR");
        }
    }
}
