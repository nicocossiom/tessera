using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Media.Imaging;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Tessera.Exchange;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tessera.App;
using Tessera.Canvas;
using Tessera.Editor;

static class DesktopChecks
{
    static void Click(Window window, string name)
    {
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    static void Shot(Window window, string name)
    {
        using var frame = window.CaptureRenderedFrame() ?? throw new Exception(name);
        Capture(frame, name);
    }

    static void Capture(Bitmap frame, string name)
    {
        if (Environment.GetEnvironmentVariable("TESSERA_DESKTOP_FRAMES") is string directory)
            frame.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }

    static void Answer(Window owner, string caption)
    {
        Dispatcher.UIThread.RunJobs();
        var dialog = owner.OwnedWindows.Single();
        if (caption == "Cancel")
        {
            using var frame = dialog.CaptureRenderedFrame() ?? throw new Exception("No dialog frame");
            Capture(frame, "unsaved");
        }
        var button = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == caption);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    static void CheckViewport()
    {
        var board = new Board();
        var view = new BoardView(board) { ShowGrid = false };
        view.SetAccent(Avalonia.Media.Colors.Lime);
        var map = view.CreateMap();
        map.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        map.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom;
        var host = new Window { Width = 800, Height = 500, Content = new Panel { Children = { view, map } } };
        host.Show();
        try
        {
            // Use the green channel to measure overlays independently of the paper and pixel order.
            int[] Green(int y, int left, int width)
            {
                using var frame = host.CaptureRenderedFrame()!;
                using var data = frame.Lock();
                var row = new byte[width * 4];
                System.Runtime.InteropServices.Marshal.Copy(data.Address + y * data.RowBytes + left * 4, row, 0, row.Length);
                return Enumerable.Range(0, width).Where(i => row[i*4+1] - row[i*4] > 100).ToArray();
            }
            int MapWidth()
            {
                var pixels = Green(450, 636, 164);
                return pixels.Last() - pixels.First();
            }
            int initial = MapWidth();
            foreach (var direction in new[] { -1, 1 })
            {
                var delta = new Vector(direction * 1800, direction * 1200);
                view.Pan(delta);
                if (Math.Abs(MapWidth() - initial) > 1) throw new Exception("Panning changed minimap scale");
                view.Pan(-delta);
            }
            foreach (double zoom in new[] { .25, 1, 4 })
            {
                view.ScaleAt(view.ViewCenter, zoom / view.Zoom);
                host.MouseDown(new Point(120, 110), MouseButton.Left);
                host.MouseMove(new Point(440, 300), RawInputModifiers.LeftMouseButton);
                var thickness = Green(200, 100, 40).Length;
                host.MouseUp(new Point(440, 300), MouseButton.Left);
                if (thickness != 2) throw new Exception($"Selection thickness at {zoom} was {thickness}");
            }
            if (MapWidth() >= initial) throw new Exception("Zoom should change minimap scale");
        }
        finally { host.Close(); }
    }

    static void CheckClipboard(HomeWindow home)
    {
        var window = home.NewBoard();
        Dispatcher.UIThread.RunJobs();
        var canvas = window.GetVisualDescendants().OfType<BoardView>().Single();
        var clipboard = window.Clipboard!;
        var command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        void Press(Key key, RawInputModifiers extra = RawInputModifiers.None)
        {
            canvas.Focus();
            window.KeyPress(key, command | extra, key == Key.V ? PhysicalKey.V : PhysicalKey.C, null);
            Dispatcher.UIThread.RunJobs();
            if (window.OwnedWindows.Any()) throw new Exception("Clipboard command opened an error dialog");
        }
        canvas.Insert(Card.Create(new Rect(0, 0, 200, 80), "Excluded"));
        canvas.Insert(Card.Create(new Rect(320, 0, 160, 90), "Alpha", "diamond"));
        var original = canvas.Selection!;
        canvas.SelectRows([original], locate: true);
        foreach (var target in new[] { "Excalidraw", "tldraw" })
        {
            var menu = canvas.ContextMenu!;
            var at = canvas.TranslatePoint(canvas.Screen(original.Box.Center), window)!.Value;
            window.MouseDown(at, MouseButton.Right);
            window.MouseUp(at, MouseButton.Right);
            Dispatcher.UIThread.RunJobs();
            var commandItem = menu.Items.OfType<MenuItem>().Single(i => i.Header as string == "Copy for " + target);
            commandItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Close();
            Dispatcher.UIThread.RunJobs();
            var text = clipboard.TryGetTextAsync().GetAwaiter().GetResult()!;
            if (target == "tldraw")
            {
                var format = DataFormat.CreateBytesPlatformFormat(OperatingSystem.IsWindows() ? "HTML Format" :
                    OperatingSystem.IsMacOS() ? "public.html" : "text/html");
                var html = clipboard.TryGetValueAsync(format).GetAwaiter().GetResult();
                if (html == null || !System.Text.Encoding.UTF8.GetString(html).Contains(text))
                    throw new Exception("Missing tldraw HTML clipboard format");
            }
            var imported = target == "tldraw" ? DrawingExchange.ReadTldraw(text) : DrawingExchange.ReadExcalidraw(text);
            if (!imported.Cards.Any(c => c.Text == "Alpha") || imported.Cards.Any(c => c.Text == "Excluded"))
                throw new Exception("External clipboard selection failed for " + target);
        }
        Press(Key.C);
        if (!string.IsNullOrEmpty(clipboard.TryGetTextAsync().GetAwaiter().GetResult())) throw new Exception("Native copy leaked text");
        Press(Key.V);
        if (canvas.Selection is not { Text: "Alpha", Shape: "diamond" } pasted || pasted.Id == original.Id || pasted.Box == original.Box)
            throw new Exception("Native selection paste failed");
        Press(Key.C, RawInputModifiers.Alt);
        var svg = clipboard.TryGetTextAsync().GetAwaiter().GetResult();
        if (svg == null || !svg.Contains("Alpha") || svg.Contains("Excluded") ||
            System.Xml.Linq.XElement.Parse(svg).Name.LocalName != "svg") throw new Exception("SVG selection copy failed: " + (svg ?? "null"));
        var svgFormat = DataFormat.CreateBytesPlatformFormat(OperatingSystem.IsMacOS() ? "public.svg-image" : "image/svg+xml");
        var vector = clipboard.TryGetValueAsync(svgFormat).GetAwaiter().GetResult();
        if (vector == null || System.Text.Encoding.UTF8.GetString(vector) != svg) throw new Exception("SVG format missing");
        Press(Key.C, RawInputModifiers.Shift);
        var image = clipboard.TryGetBitmapAsync().GetAwaiter().GetResult();
        if (image == null || image.PixelSize.Width < 100) throw new Exception("Bitmap missing after PNG copy");
        Press(Key.V);
        if (canvas.Selection is not { Type: "file" } || !canvas.ExportSvg(true).Contains("data:image/png;base64,"))
            throw new Exception("PNG paste failed");
        Press(Key.C, RawInputModifiers.Shift);
        var pngFormat = DataFormat.CreateBytesPlatformFormat(OperatingSystem.IsWindows() ? "PNG" : OperatingSystem.IsMacOS() ? "public.png" : "image/png");
        var png = clipboard.TryGetValueAsync(pngFormat).GetAwaiter().GetResult();
        using var decoded = SkiaSharp.SKBitmap.Decode(png!);
        if (decoded == null || !decoded.Pixels.Any(pixel => pixel.Alpha > 128))
            throw new Exception("Copied image was blank");
        Press(Key.C);
        // Simulate crossing a process boundary without the in-memory Board reference.
        var native = DataFormat.CreateStringApplicationFormat("studio-canvas");
        var assets = DataFormat.CreateBytesApplicationFormat("tessera-images");
        var serialized = new DataTransferItem();
        serialized.Set(native, clipboard.TryGetValueAsync(native).GetAwaiter().GetResult()!);
        serialized.Set(assets, clipboard.TryGetValueAsync(assets).GetAwaiter().GetResult()!);
        var transfer = new DataTransfer();
        transfer.Add(serialized);
        clipboard.SetDataAsync(transfer).GetAwaiter().GetResult();
        var destination = home.NewBoard();
        Dispatcher.UIThread.RunJobs();
        var other = destination.GetVisualDescendants().OfType<BoardView>().Single();
        other.Focus();
        destination.KeyPress(Key.V, command, PhysicalKey.V, null);
        Dispatcher.UIThread.RunJobs();
        if (other.Selection is not { Type: "file" } || !other.ExportSvg(true).Contains("data:image/png;base64,"))
            throw new Exception("Cross-document image paste failed");
        destination.Close();
        Answer(destination, "Discard");
        window.Close();
        Answer(window, "Discard");
    }

    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("tessera-");
        EditorDefaults.DataDirectory = temp.FullName;
        try
        {
            EditorDefaults.Language = "en";
            var home = new HomeWindow();
            home.Show();
            Dispatcher.UIThread.RunJobs();
            using var frame = home.CaptureRenderedFrame() ?? throw new Exception("No home frame");
            Capture(frame, "welcome");
            static void CheckChrome(Window window, bool fixedSize)
            {
                var roles = window.GetVisualDescendants().OfType<Button>()
                    .Select(b => WindowDecorationProperties.GetElementRole(b)).ToArray();
                if (window.CanResize == fixedSize || window.CanMinimize == fixedSize || window.CanMaximize == fixedSize ||
                    roles.Contains(WindowDecorationsElementRole.MinimizeButton) == fixedSize ||
                    roles.Contains(WindowDecorationsElementRole.MaximizeButton) == fixedSize ||
                    !roles.Contains(WindowDecorationsElementRole.CloseButton))
                    throw new Exception("Unexpected window controls");
            }
            CheckChrome(home, true);
            CheckViewport();
            CheckClipboard(home);
            if (home.MinWidth != home.MaxWidth || home.MinHeight != home.MaxHeight)
                throw new Exception("Welcome window should have a fixed size");
            var path = Path.Combine(temp.FullName, "Example.canvas");
            var editor = home.OpenBoard(path, true) ?? throw new Exception("Create failed");
            Dispatcher.UIThread.RunJobs();
            using var drawing = editor.CaptureRenderedFrame() ?? throw new Exception("No board frame");
            Capture(drawing, "light-editor");
            CheckChrome(editor, false);
            var view = editor.GetVisualDescendants().OfType<BoardView>().Single();
            var title = editor.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "DocumentName");
            var mark = editor.GetVisualDescendants().OfType<Image>().Single(i => i.Name == "TitleIcon");
            if (title.Text != "Example.canvas" || Math.Abs(title.TranslatePoint(new Point(title.Bounds.Width / 2, 0), editor)!.Value.X - editor.Bounds.Width / 2) > 1 ||
                view.Bounds.Top != 30 || mark.Width != 36) throw new Exception("Title layout");
            var tools = editor.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "DrawingTools");
            var zoomPanel = editor.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "ZoomPanel");
            if (tools.Bounds.Bottom != zoomPanel.Bounds.Bottom || zoomPanel.Bounds.Width > 172)
                throw new Exception("Bottom toolbar alignment");
            var before = view.Screen(default);
            void Press(string name) => Click(editor, name);
            Press("BoardFocus");
            if (!view.ShowGrid || view.Bounds.Top != 0 || view.Screen(default).Y != before.Y + 30 || title.IsEffectivelyVisible ||
                editor.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible).Name != "BoardExitFocus")
                throw new Exception("Focus mode should leave only the exit button");
            Press("BoardExitFocus");
            if (!title.IsEffectivelyVisible || view.Bounds.Top != 30 || view.Screen(default) != before)
                throw new Exception("Focus button did not restore layout");
            editor.KeyPress(Key.F, RawInputModifiers.None, PhysicalKey.F, null);
            Dispatcher.UIThread.RunJobs();
            if (title.IsEffectivelyVisible) throw new Exception("F did not enter focus");
            editor.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            if (!title.IsEffectivelyVisible) throw new Exception("Escape did not leave focus");
            editor.Width = editor.MinWidth;
            editor.Height = editor.MinHeight;
            foreach (var name in new[] { "BoardMenu", "BoardAppearance" })
            {
                editor.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            var appearance = editor.OwnedWindows.Single();
            Click(appearance, "ThemeSolarizedLight");
            Shot(appearance, "menu");
            var rounded = appearance.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Name == "RoundedCorner");
            var size = appearance.GetVisualDescendants().OfType<Slider>().Single(c => c.Name == "IconSize");
            var surface = editor.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "TitleDrag");
            foreach (var pixels in Enumerable.Range(24, 25))
            {
                size.Value = pixels;
                editor.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                if (surface.Bounds.Height != Math.Max(42, pixels + 10) || mark.Width != pixels) throw new Exception("Icon resizing");
            }
            var bar = appearance.GetVisualDescendants().OfType<Slider>().Single(c => c.Name == "BarHeight");
            var headerButtons = editor.GetVisualDescendants().Single(v => v.Name == "EditorTitleBar")
                .GetVisualDescendants().OfType<Button>().ToArray();
            var commands = headerButtons.Where(b => b.Content is Viewbox).ToArray();
            var captions = headerButtons.Select(b => b.Content).OfType<PathIcon>().ToArray();
            var captionSizes = captions.Select(c => (c.Width, c.Height)).ToArray();
            if (!commands.Select(b => b.Name).SequenceEqual(new[] { "BoardMenu", "BoardLibrary", "BoardObjects", "BoardUndo", "BoardRedo", "BoardFocus" }) || captions.Length != 3) throw new Exception("Unexpected title bar controls");
            foreach (var height in Enumerable.Range(28, 17))
            {
                bar.Value = height;
                editor.UpdateLayout();
                foreach (var button in commands)
                {
                    var icon = (Viewbox)button.Content!;
                    var target = (button.Name switch { "BoardMenu" => 23, "BoardFocus" => 17, "BoardUndo" or "BoardRedo" => 19, _ => 21 }) * height / 30d;
                    if (Math.Abs(icon.Width - target) > .5 || icon.Height != icon.Width || button.Width < icon.Width)
                        throw new Exception("Title bar command scaling");
                }
                if (!captionSizes.SequenceEqual(captions.Select(c => (c.Width, c.Height))))
                    throw new Exception("Window glyphs changed size");
            }
            size.Value = 24;
            bar.Value = 40;
            editor.UpdateLayout();
            Shot(editor, "small-icon");
            if (view.Bounds.Top != 40 || surface.Bounds.Height != 52) throw new Exception("Bar height");
            bar.Value = 30;
            size.Value = 48;
            Click(appearance, "Accent875BE8");
            if (editor.Resources["Action"]?.ToString() != "#ff875be8") throw new Exception("Accent override");
            Click(appearance, "FollowAccent");
            rounded.IsChecked = false;
            if (size.IsEnabled || mark.Width != 21) throw new Exception("Flush icon mode");
            rounded.IsChecked = true;
            if (mark.Width != 48) throw new Exception("Rounded size lost");
            Click(appearance, "ThemeBlack");
            if (view.Paper != "#000000") throw new Exception("Black theme paper");
            var original = editor.Icon;
            Click(appearance, "IconT");
            if (editor.Icon == original || editor.Icon == null) throw new Exception("Window icon did not update");
            Shot(editor, "black");
            Click(appearance, "IconMosaic");
            Click(appearance, "Paper242424");
            if (view.Paper != "#242424") throw new Exception("Custom canvas");
            Click(appearance, "BoardFollowTheme");
            if (view.Paper != "#000000") throw new Exception("Reset canvas");
            rounded.IsChecked = false;
            appearance.Close();
            Dispatcher.UIThread.RunJobs();
            if (home.OpenBoard(path) != editor || home.OpenBoard(path, true) != null)
                throw new Exception("Duplicate open or overwrite");
            Click(editor, "BoardMenu");
            Click(editor, "BoardAppearance");
            var palette = editor.OwnedWindows.Single();
            Click(palette, "ThemeSolarizedDark");
            palette.Close();
            Dispatcher.UIThread.RunJobs();
            Press("BoardObjects");
            editor.MouseDown(new Point(355, 240), MouseButton.Left);
            editor.MouseUp(new Point(355, 240), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            editor.KeyPress(Key.I, RawInputModifiers.None, PhysicalKey.I, null);
            Dispatcher.UIThread.RunJobs();
            Press("PinProperties");
            editor.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Shot(editor, "panels");
            var grip = editor.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "LayersDrag");
            var layers = editor.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "LayersPanel");
            void MovePanel(Point to)
            {
                var start = grip.TranslatePoint(new Point(18, 12), editor)!.Value;
                editor.MouseDown(start, MouseButton.Left);
                editor.MouseMove(to, RawInputModifiers.LeftMouseButton);
                editor.MouseUp(to, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                editor.UpdateLayout();
            }
            editor.Width = 1100;
            editor.Height = 720;
            Dispatcher.UIThread.RunJobs();
            Shot(editor, "wide-panels");
            if (tools.Bounds.Bottom != zoomPanel.Bounds.Bottom || tools.Bounds.Left <= zoomPanel.Bounds.Right)
                throw new Exception("Compact toolbar alignment");
            MovePanel(new Point(1080, 700));
            if (layers.TranslatePoint(default, editor)!.Value.X < 750) throw new Exception("Layers drag failed");
            editor.Width = editor.MinWidth;
            editor.Height = editor.MinHeight;
            Dispatcher.UIThread.RunJobs();
            Shot(editor, "moved-layers");
            var corner = layers.TranslatePoint(new Point(layers.Bounds.Width, layers.Bounds.Height), editor)!.Value;
            if (corner.X < 600 || corner.X > editor.Bounds.Width || corner.Y > editor.Bounds.Height - 187)
                throw new Exception("Layers drag bounds");
            MovePanel(new Point(0, 0));
            if (!layers.IsEffectivelyVisible || editor.GetVisualDescendants().Any(v => v.Name == "PinLayers"))
                throw new Exception("Layers should stay open without a pin");
            Press("CloseLayers");
            if (layers.IsVisible) throw new Exception("Layers close button failed");
            Press("PinProperties");
            editor.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Press("BoardLibrary");
            var library = editor.OwnedWindows.Single();
            Shot(library, "library");
            var selector = library.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "LibrarySelector");
            var center = selector.TranslatePoint(new Point(selector.Bounds.Width / 2, selector.Bounds.Height / 2), library);
            if (center == null || center.Value.Y > 20 || Math.Abs(center.Value.X - library.Bounds.Width / 2) > 1)
                throw new Exception("Library selector should be centered in the caption");
            Click(library, "BoardSymbols");
            var symbols = library.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "SymbolScroll");
            Shot(library, "all-symbols");
            if (symbols.Extent.Height < 1200) throw new Exception("Symbol catalog truncated");
            symbols.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            Shot(library, "last-symbols");
            if (symbols.Offset.Y < 1000 || !symbols.GetVisualDescendants().OfType<Button>().Any(b => b.Name?.StartsWith("Symbol_") == true))
                throw new Exception("End of symbol catalog unreachable");
            Click(library, "SymbolGroup2");
            Shot(library, "symbols");
            Click(library, "BoardDiagrams");
            Click(library, "LibraryCustomize");
            Shot(library, "customize");
            if (selector.IsVisible) throw new Exception("Selector visible while customizing");
            var node = library.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "TemplateNode0");
            node.Text = "New start";
            Dispatcher.UIThread.RunJobs();
            Click(library, "TemplateBack");
            Answer(library, "Keep editing");
            if (node.Text != "New start" || !node.IsEffectivelyVisible) throw new Exception("Draft lost on cancel");
            Click(library, "TemplateBack");
            Answer(library, "Discard");
            if (!library.GetVisualDescendants().Any(v => v.Name == "LibraryPreview")) throw new Exception("Missing library preview");
            Click(library, "LibraryCustomize");
            Click(library, "TemplateBack");
            if (library.OwnedWindows.Any()) throw new Exception("Clean draft prompted on Back");
            Click(library, "LibraryCustomize");
            library.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "TemplateNode0").Text = "Custom entry";
            Dispatcher.UIThread.RunJobs();
            Click(library, "InsertTemplate");
            if (editor.OwnedWindows.Any() || view.SelectionCount != 3 || !view.SelectionBoard().Cards.Any(c => c.Text == "Custom entry"))
                throw new Exception("Template insertion failed");
            editor.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, null);
            Dispatcher.UIThread.RunJobs();
            Press("BoardLibrary");
            library = editor.OwnedWindows.Single();
            Click(library, "BoardSymbols");
            library.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "SymbolSearch").Text = "server";
            Dispatcher.UIThread.RunJobs();
            Click(library, "Symbol_server");
            if (view.Selection?.Shape != "symbol") throw new Exception("Standalone symbol insertion");
            var zoom = view.Zoom;
            view.Pan(new Vector(2000, 1000));
            Press("BoardCenter");
            if (view.Zoom != zoom || !view.Bounds.Contains(view.Screen(view.Selection.Box.Center))) throw new Exception("Center diagram");
            editor.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, null);
            Dispatcher.UIThread.RunJobs();
            Click(editor, "BoardMenu");
            Click(editor, "BoardAppearance");
            palette = editor.OwnedWindows.Single();
            Click(palette, "ThemeBlack");
            palette.Close();
            Dispatcher.UIThread.RunJobs();
            view.Insert(Card.Create(new Rect(0, 0, 200, 80), "Saved on close"));
            editor.Close();
            if (!File.ReadAllText(path + ".svg").Contains("Saved on close") ||
                Board.Parse(File.ReadAllText(path)).Cards.Single().Text != "Saved on close")
                throw new Exception("Source and preview mismatch");
            File.Delete(path + ".svg");
            var reopened = home.OpenBoard(path) ?? throw new Exception("Open without preview failed");
            reopened.Close();
            Click(home, "HomeMenu");
            var settings = home.OwnedWindows.Single();
            if (settings.GetVisualDescendants().Any(v => v.Name == "IconSize")) throw new Exception("Editor-only icon size");
            Click(settings, "ThemeDark");
            Shot(settings, "home-settings");
            settings.Close();
            var draft = home.NewBoard();
            Click(draft, "BoardMenu");
            Shot(draft, "document-menu");
            Click(draft, "BoardAppearance");
            settings = draft.OwnedWindows.Single();
            Click(settings, "ThemeDracula");
            var canvas = draft.GetVisualDescendants().OfType<BoardView>().Single();
            if (canvas.Paper != "#282A36") throw new Exception("Live theme change");
            Click(settings, "ThemeDark");
            settings.Close();
            canvas.Insert(Card.Create(new Rect(0, 0, 200, 80), "Keep this"));
            Dispatcher.UIThread.RunJobs();
            draft.KeyPress(Key.F, RawInputModifiers.None, PhysicalKey.F, null);
            Dispatcher.UIThread.RunJobs();
            using var focus = draft.CaptureRenderedFrame() ?? throw new Exception("No focus frame");
            Capture(focus, "focus");
            draft.KeyPress(Key.F, RawInputModifiers.None, PhysicalKey.F, null);
            Dispatcher.UIThread.RunJobs();
            using var themed = draft.CaptureRenderedFrame() ?? throw new Exception("No draft frame");
            Capture(themed, "draft");
            if (canvas.Paper != "#1E1E1E") throw new Exception("Theme paper");
            if (!canvas.TileGrid) throw new Exception("Missing tile grid");
            Click(home, "HomeMenu");
            settings = home.OwnedWindows.Single();
            Click(settings, "GridDots");
            settings.Close();
            if (canvas.TileGrid)
                throw new Exception("Grid selection did not sync");
            draft.Close();
            Answer(draft, "Cancel");
            if (!draft.IsVisible || !draft.Title!.Contains("Untitled")) throw new Exception("Close cancellation");
            draft.ChooseDestination = () => Task.FromResult<string?>(null);
            var quit = home.QuitAsync();
            Answer(draft, "Save");
            if (!quit.IsCompletedSuccessfully || quit.Result || !draft.IsVisible) throw new Exception("Picker cancellation");
            draft.ChooseDestination = () => Task.FromResult<string?>(path);
            draft.Close();
            Answer(draft, "Save");
            Answer(draft, "Close");
            if (!draft.IsVisible || !draft.Title.StartsWith('*')) throw new Exception("Failed save lost edits");
            var first = Path.Combine(temp.FullName, "First.canvas");
            draft.ChooseDestination = () => Task.FromResult<string?>(first);
            draft.KeyPress(Key.S, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control, PhysicalKey.S, null);
            Dispatcher.UIThread.RunJobs();
            if (home.OpenBoard(first) != draft || draft.Title.Contains("Untitled") ||
                !File.ReadAllText(first + ".svg").Contains("Keep this")) throw new Exception("First save");
            canvas.Insert(Card.Create(new Rect(100, 100, 160, 80), "Next edit"));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            draft.PropertyChanged += (_, e) =>
            {
                if (e.Property == Window.TitleProperty && !draft.Title!.StartsWith('*')) timeout.Cancel();
            };
            Dispatcher.UIThread.MainLoop(timeout.Token);
            if (draft.Title.StartsWith('*') || !File.ReadAllText(first + ".svg").Contains("Next edit"))
                throw new Exception("Timed autosave failed");
            draft.Close();
            if (!File.ReadAllText(first + ".svg").Contains("Next edit")) throw new Exception("First save did not enable persistence");
            var empty = home.NewBoard();
            empty.Close();
            if (empty.IsVisible) throw new Exception("Clean draft prompted");
            var discard = home.NewBoard();
            discard.GetVisualDescendants().OfType<BoardView>().Single().Insert(Card.Create(new Rect(0, 0, 70, 50), "Discard"));
            var other = home.NewBoard();
            other.GetVisualDescendants().OfType<BoardView>().Single().Insert(Card.Create(new Rect(0, 0, 70, 50), "Other"));
            var canceled = home.QuitAsync();
            var firstPrompt = discard.OwnedWindows.Count > 0 ? discard : other;
            var secondPrompt = firstPrompt == discard ? other : discard;
            Answer(firstPrompt, "Discard");
            Answer(secondPrompt, "Cancel");
            if (!canceled.IsCompletedSuccessfully || canceled.Result || !discard.IsVisible || !other.IsVisible)
                throw new Exception("Partial quit lost a draft");
            other.Close();
            Answer(other, "Discard");
            var exit = home.QuitAsync();
            Answer(discard, "Discard");
            if (!exit.IsCompletedSuccessfully || !exit.Result || discard.IsVisible) throw new Exception("Quit discard");
            var restored = new HomeWindow();
            restored.Show();
            Dispatcher.UIThread.RunJobs();
            if (!restored.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "First"))
                throw new Exception("Recents did not persist");
            var restoredBoard = restored.NewBoard();
            Click(restoredBoard, "BoardMenu");
            Click(restoredBoard, "BoardAppearance");
            var restoredSize = restoredBoard.OwnedWindows.Single().GetVisualDescendants().OfType<Slider>().Single(c => c.Name == "IconSize");
            if (restoredSize.IsEnabled || restoredSize.Value != 48 || restoredBoard.TileGrid ||
                restoredBoard.GetVisualDescendants().OfType<BoardView>().Single().Paper != "#1E1E1E")
                throw new Exception("Appearance preferences were not persisted");
            restoredBoard.OwnedWindows.Single().Close();
            restoredBoard.Close();
            using var recent = restored.CaptureRenderedFrame() ?? throw new Exception("No recent frame");
            Capture(recent, "recent");
            restored.Close();
            var images = new BoardFiles();
            var imagePath = Path.Combine(temp.FullName, "picture.png");
            frame.Save(imagePath, PngBitmapEncoderOptions.Default);
            var asset = images.ImportImage(imagePath) ?? throw new Exception("Import before saving");
            var stored = images.StoreImage("data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(imagePath)))!;
            images.Board.Add(Card.Create(new Rect(0, 0, 200, 120), asset.Path, "file"));
            if (images.Image(asset.Path) == null || images.Image(stored) == null) throw new Exception("Missing staged image");
            try { images.SaveFirst(first); throw new Exception("Overwrote pair"); } catch (IOException) { }
            var withImages = Path.Combine(temp.FullName, "Images.canvas");
            images.SaveFirst(withImages);
            var loaded = new BoardFiles(temp.FullName, withImages + ".svg");
            if (loaded.Image(asset.Path) == null || loaded.Image(stored) == null ||
                !File.ReadAllText(withImages + ".svg").Contains("data:image/png")) throw new Exception("Image pairing");
            Console.WriteLine("Tessera desktop checks passed");
        }
        finally { temp.Delete(true); }
    }
}
