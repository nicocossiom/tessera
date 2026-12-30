using System.Runtime.InteropServices.JavaScript;
using Avalonia;
using Avalonia.Browser;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using Tessera.Canvas;
using Tessera.Core;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("browser")]

namespace Tessera.Web;

public sealed partial class App : Application
{
    public static Task Main() => AppBuilder.Configure<App>().WithInterFont().StartBrowserAppAsync("app");

    [JSImport("globalThis.tessera.open")]
    private static partial Task<string> Open();
    [JSImport("globalThis.tessera.download")]
    private static partial void Download(string filename, string content, string mime);
    [JSImport("globalThis.tessera.dirty")]
    private static partial void Dirty(bool value);
    [JSImport("globalThis.confirm")]
    private static partial bool Confirm(string message);

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime browser)
        {
            var board = new Board();
            var view = new BoardView(board);
            var root = new DockPanel();
            var tools = new WrapPanel { Margin = new(8) };
            var status = new TextBlock { Margin = new(12, 4), Text = "Tessera · Web preview" };
            DockPanel.SetDock(tools, Dock.Top);
            DockPanel.SetDock(status, Dock.Bottom);
            root.Children.Add(tools);
            root.Children.Add(status);
            root.Children.Add(view);
            board.Changed += () => Dirty(board.Modified);
            void Button(string caption, Action run)
            {
                var button = new Button { Content = caption, Margin = new(2), CornerRadius = new(6) };
                button.Click += (_, _) => { view.Finish(); run(); view.Focus(); };
                tools.Children.Add(button);
            }
            void Replace(Board next)
            {
                view.Finish();
                if (board.Modified && !Confirm("Discard changes to this diagram?")) return;
                root.Children.Remove(view);
                board = next;
                board.Changed += () => Dirty(board.Modified);
                view = new BoardView(board);
                root.Children.Add(view);
                view.Loaded += (_, _) => { view.Fit(); view.Focus(); };
                Dirty(false);
                status.Text = board.Cards.Any(c => c.Type == "file") ? "Linked files are unavailable in this preview." : "Tessera · Web preview";
            }
            Button("New", () => Replace(new Board()));
            Button("Open", async () =>
            {
                try
                {
                    var json = await Open();
                    if (json.Length != 0) Replace(Board.Parse(json));
                }
                catch (Exception) { status.Text = "Could not read the file. Choose a valid JSON Canvas diagram."; }
            });
            Button("Download", () => { Download("diagram.canvas", board.Serialize(), "application/json"); board.MarkSaved(); });
            Button("SVG", () => Download("diagram.svg", board.Svg(), "image/svg+xml"));
            Button("Undo", () => board.Undo());
            Button("Redo", () => board.Redo());
            Button("Fit", () => view.Fit());
            foreach (var tool in new[] { Tool.Select, Tool.Pan, Tool.Rectangle, Tool.Ellipse, Tool.Text, Tool.Connect, Tool.Ink, Tool.Eraser })
                Button(tool.ToString(), () => { view.Tool = tool; status.Text = $"Tool · {tool}"; });
            browser.MainView = root;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
