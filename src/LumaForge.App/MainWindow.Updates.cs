using System.Reflection;
using System.Threading;
using System.Windows;
using Velopack;
using Velopack.Sources;

namespace LumaForge.App;

public partial class MainWindow
{
    UpdateManager? updater;
    CancellationTokenSource? updateLoop;
    readonly SemaphoreSlim updateLock = new(1,1);

    void InitializeUpdates(bool normalSession)
    {
        AutoUpdate.IsChecked = Preferences.AutomaticUpdates;
        UpdateStatus.Text = "Automatic updates require the GitHub release installer.";
        if (!normalSession) return;

        var repo = typeof(MainWindow).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "AnyHdrRepository")?.Value;
        if (string.IsNullOrEmpty(repo)) return;
        try
        {
            var manager = new UpdateManager(new GithubSource("https://github.com/" + repo, null, false));
            if (!manager.IsInstalled) return;
            updater = manager;
            Loaded += (_,_) => { if (updateLoop == null) ScheduleUpdates(); };
            Closed += (_,_) =>
            {
                updateLoop?.Cancel();
                if (!Preferences.AutomaticUpdates || !updateLock.Wait(0)) return;
                try
                {
                    if (manager.UpdatePendingRestart is {} ready)
                        manager.WaitExitThenApplyUpdates(ready, silent:true, restart:false);
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                finally { updateLock.Release(); }
            };
        }
        catch (Exception) { UpdateStatus.Text = "Could not initialize the updater."; }
    }

    void ChangeUpdates(object sender, RoutedEventArgs e)
    {
        Preferences.AutomaticUpdates = AutoUpdate.IsChecked == true;
        Save();
        ScheduleUpdates();
    }

    async void ScheduleUpdates()
    {
        updateLoop?.Cancel();
        updateLoop = null;
        if (!Preferences.AutomaticUpdates) { UpdateStatus.Text = "Automatic updates off."; return; }
        if (updater is not {} manager)
        {
            UpdateStatus.Text = "Automatic updates require the GitHub release installer.";
            return;
        }
        using var loop = new CancellationTokenSource();
        updateLoop = loop;
        var token = loop.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                bool retry=false;
                await updateLock.WaitAsync(token);
                try
                {
                    UpdateStatus.Text = "Checking for updates…";
                    // Always check for a newer release, even when an older update is staged.
                    {
                        var release = await manager.CheckForUpdatesAsync();
                        token.ThrowIfCancellationRequested();
                        if (release != null && manager.UpdatePendingRestart?.Version != release.TargetFullRelease.Version)
                        {
                            UpdateStatus.Text = "Downloading update…";
                            await manager.DownloadUpdatesAsync(release, cancelToken:token);
                        }
                    }
                    token.ThrowIfCancellationRequested();
                    if (manager.UpdatePendingRestart is {} ready)
                    {
                        UpdateStatus.Text = $"Version {ready.Version} will install when you exit AnyHDR.";
                        return;
                    }
                    UpdateStatus.Text = $"Up to date · {manager.CurrentVersion}";
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    UpdateStatus.Text = "Update check or download failed. Retrying in 30 minutes.";
                    retry=true;
                }
                finally { updateLock.Release(); }
                await Task.Delay(retry?TimeSpan.FromMinutes(30):TimeSpan.FromDays(1),token);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        finally { if (updateLoop == loop) updateLoop = null; }
    }
}
