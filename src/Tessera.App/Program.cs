using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Tessera.App;

public sealed partial class App : Application
{
    [STAThread]
    public static void Main(string[] args)
    {
        Velopack.VelopackApp.Build().Run();
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args);
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var home = new HomeWindow();
            desktop.MainWindow = home;
            home.Opened += (_, _) => home.CheckForUpdates(desktop);
            desktop.ShutdownRequested += (_, e) =>
            {
                if (e.Cancel || !desktop.Windows.OfType<Tessera.Editor.BoardWindow>().Any()) return;
                e.Cancel = true;
                Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
                {
                    if (await home.QuitAsync()) desktop.TryShutdown();
                });
            };
            if (desktop.Args is [var path, ..])
                home.Opened += (_, _) => home.OpenBoard(path);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
