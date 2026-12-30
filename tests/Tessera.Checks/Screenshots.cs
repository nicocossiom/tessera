using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tessera.App;
using Tessera.Canvas;
using Tessera.Editor;

static class Screenshots
{
    public static void Capture(string output)
    {
        Directory.CreateDirectory(output);
        var temp = Directory.CreateTempSubdirectory("tessera-docs-");
        try
        {
            EditorDefaults.Language = "en";
            EditorDefaults.DataDirectory = temp.FullName;
            var home = new HomeWindow();
            home.Show();
            foreach (var (title, name, theme) in new[]
            {
                ("ER · telemetry", "telemetry", ThemeVariant.Dark),
                ("Kubernetes services", "services", ThemeVariant.Light)
            })
            {
                Application.Current!.RequestedThemeVariant = theme;
                var template = BoardWindow.Templates().Single(t => t.Title == title);
                var board = new BoardWindow.DiagramDraft(template).Preview();
                var path = Path.Combine(temp.FullName, name + ".canvas");
                File.WriteAllText(path, board.Serialize());
                var window = home.OpenBoard(path) ?? throw new Exception("Could not open " + name);
                Dispatcher.UIThread.RunJobs();
                var view = window.GetVisualDescendants().OfType<BoardView>().Single();
                view.Fit();
                Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame() ?? throw new Exception("No rendered frame");
                frame.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
                window.Close();
            }
            home.Close();
        }
        finally { temp.Delete(true); }
    }
}
