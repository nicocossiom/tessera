using Avalonia.Controls.ApplicationLifetimes;
using Velopack;
using Velopack.Sources;

namespace Tessera.App;

public sealed partial class HomeWindow
{
    internal async void CheckForUpdates(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        using var stop = new CancellationTokenSource();
        void Cancel(object? sender, ControlledApplicationLifetimeExitEventArgs args) => stop.Cancel();
        lifetime.Exit += Cancel;
        try
        {
            var source = new GithubSource("https://github.com/nicocossiom/tessera", null, false);
            var manager = new UpdateManager(source);
            if (!manager.IsInstalled) return;
            var update = await manager.CheckForUpdatesAsync();
            if (update == null || stop.IsCancellationRequested) return;
            await manager.DownloadUpdatesAsync(update, null, stop.Token);
            if (stop.IsCancellationRequested) return;
            // Exit runs only after every document has accepted shutdown.
            lifetime.Exit += (_, _) =>
            {
                try { manager.WaitExitThenApplyUpdates(update.TargetFullRelease, true, false); }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex.GetType().Name); }
            };
            status.Text = $"Tessera {update.TargetFullRelease.Version} will install when you quit.";
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"Update check: {ex.GetType().Name}"); }
        finally { lifetime.Exit -= Cancel; }
    }
}
