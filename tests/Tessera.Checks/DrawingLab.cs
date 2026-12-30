using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Tessera.Canvas;
using Tessera.Exchange;

internal static class DrawingLab
{
    internal static void Run(string folder)
    {
        foreach (var path in Directory.GetFiles(folder, "*.canvas"))
        {
            var stem = Path.ChangeExtension(path, null);
            var board = Board.Parse(File.ReadAllText(path));
            var logo = File.ReadAllBytes(Path.Combine("..", "..", "docs", "whiteboard", "images", "telemetry-logo.png"));
            byte[]? Image(string path) => path == "images/telemetry-logo.png" ? logo : null;
            string? Save(string url) => url == "data:image/png;base64," + Convert.ToBase64String(logo) ? "images/telemetry-logo.png" : null;
            var view = new BoardView(board) { ResolvePng = Image };
            view.SetPaper(stem.EndsWith("Dark") ? "#171717" : "#FFFFFF");
            var window = new Window { Width = 840, Height = 480, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            view.Fit();
            if (stem.EndsWith("Telemetry")) view.ScaleAt(new Point(420, 240), 1.35);
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame()!;
            frame.Save(stem + ".png", Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            File.WriteAllText(stem + ".tldr", DrawingExchange.Tldraw(board, image: Image, symbol: DrawingExchange.SymbolPng, darkPaper: view.IsDarkPaper));
            File.WriteAllText(stem + ".excalidraw", DrawingExchange.Excalidraw(board, image: Image, symbol: DrawingExchange.SymbolPng, darkPaper: view.IsDarkPaper));
            File.WriteAllText(stem + ".clip", DrawingExchange.Tldraw(board, true, image: Image, symbol: DrawingExchange.SymbolPng, darkPaper: view.IsDarkPaper));
            if (stem.EndsWith("Telemetry")) File.WriteAllText(path + ".svg", board.Svg(Image, includeViewerData: true));
            window.Close();
            foreach (var kind in new[] { "tl", "ex" })
                foreach (var phase in new[] { ".saved", ".edited", ".recopied" })
                {
                    var saved = stem + "." + kind + phase;
                    if (!File.Exists(saved)) continue;
                    var json = File.ReadAllText(saved);
                    var result = kind == "tl" ? DrawingExchange.ReadTldraw(json, Save) : DrawingExchange.ReadExcalidraw(json, Save);
                    File.WriteAllText(saved + ".json", result.Serialize());
                }
        }
    }
}
