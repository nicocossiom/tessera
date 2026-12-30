using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Tessera.Editor;

namespace Tessera.App;

public sealed partial class HomeWindow : Window
{
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Opacity = .8 };
    readonly StackPanel recent = new() { Spacing = 3 };
    readonly Preferences preferences = Preferences.Load();
    readonly HashSet<Window> windows = [];
    internal Border Artwork { get; } = new() { IsHitTestVisible = false };
    static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    readonly Dictionary<string, BoardWindow> boards = new(Paths);
    static readonly FilePickerFileType CanvasFile = new("JSON Canvas") { Patterns = ["*.canvas"] };
    bool quitting;

    static TextBlock Label(string text, int size, bool bold = false) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    public HomeWindow()
    {
        Title = "Tessera";
        Width = MinWidth = MaxWidth = 744;
        Height = MinHeight = MaxHeight = 606;
        CanResize = CanMinimize = CanMaximize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var root = new Panel();
        Content = root;
        root.Children.Add(Artwork);
        var logo = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 11, Margin = new(32, 32, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false, Children = { Chrome.Mark(this, 52), Label("Tessera", 29, true) }
        };
        root.Children.Add(logo);
        var tiles = new WrapPanel { Width = 24 };
        foreach (var color in new[] { "#298F92", "#E6A044", "#7180DA", "#A265AE" })
            tiles.Children.Add(new Border { Background = Brush.Parse(color), Width = 10, Height = 10, Margin = new(1), CornerRadius = new(2) });
        var menu = new Button
        {
            Name = "HomeMenu", Content = tiles, Classes = { "tool" },
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new(218, 38, 0, 0), Padding = new(8)
        };
        menu.Click += (_, _) => AppearanceDialog(this);
        AutomationProperties.SetName(menu, "Appearance");
        ToolTip.SetTip(menu, "Appearance");
        root.Children.Add(menu);
        var body = new Grid { Margin = new(32, 120, 32, 24), RowDefinitions = new("Auto,Auto,*,Auto") };
        root.Children.Add(body);
        var actions = new Grid { ColumnDefinitions = new("*,16,*") };
        body.Children.Add(actions);
        void ActionCard(int column, string title, string keys, string path, Action run)
        {
            var glyph = new PathIcon { Data = Geometry.Parse(path), Width = 22, Height = 22 };
            var shortcut = Label(keys, 12);
            shortcut.Opacity = .8;
            shortcut.HorizontalAlignment = HorizontalAlignment.Right;
            var content = new StackPanel { Spacing = 17, Children = { new Panel
            {
                Children = { glyph, shortcut }
            }, Label(title, 18, true) } };
            glyph.HorizontalAlignment = HorizontalAlignment.Left;
            var button = new Button
            {
                Content = content, CornerRadius = new(16), Padding = new(21, 19), BorderThickness = new(1),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(button, title);
            button.Bind(BackgroundProperty, this.GetResourceObservable(column == 0 ? "Action" : "Panel"));
            button.Bind(BorderBrushProperty, this.GetResourceObservable(column == 0 ? "Action" : "Line"));
            if (column == 0) button.Bind(ForegroundProperty, this.GetResourceObservable("OnAction"));
            button.Click += (_, _) => run();
            Grid.SetColumn(button, column);
            actions.Children.Add(button);
        }
        var modifier = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";
        ActionCard(0, "New diagram", modifier + "N", "M10 1H12V10H21V12H12V21H10V12H1V10H10Z", () => NewBoard());
        ActionCard(2, "Open diagram…", modifier + "O", "M0 3H9L12 6H22V20H0Z M2 5V18H20V8H11L8 5Z", () => _ = Pick());
        var heading = Label("Recent diagrams", 16, true);
        heading.Margin = new(0, 30, 0, 12);
        Grid.SetRow(heading, 1);
        body.Children.Add(heading);
        var list = new Border
        {
            Child = new ScrollViewer { Content = recent }, CornerRadius = new(14), Padding = new(7),
            BorderThickness = new(1), ClipToBounds = true
        };
        list.Bind(BackgroundProperty, this.GetResourceObservable("Panel"));
        list.Bind(BorderBrushProperty, this.GetResourceObservable("Line"));
        Grid.SetRow(list, 2);
        body.Children.Add(list);
        status.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) status.IsVisible = !string.IsNullOrEmpty(status.Text);
        };
        status.IsVisible = false;
        status.Margin = new(2, 14, 2, 0);
        Grid.SetRow(status, 3);
        body.Children.Add(status);
        if (!Palette.All.Any(p => p.Name == preferences.Theme)) preferences.Theme = "System";
        preferences.PropertyChanged += (_, e) =>
        {
            preferences.Save();
            foreach (var target in windows)
            {
                if (e.PropertyName is nameof(Preferences.Theme) or nameof(Preferences.Accent)) Palette.Apply(target, preferences.Theme, preferences.Accent);
                else if (e.PropertyName == nameof(Preferences.Icon)) Chrome.UpdateIcon(target, preferences.Icon);
                else if (e.PropertyName == nameof(Preferences.GridStyle) && target is BoardWindow editor) editor.TileGrid = preferences.GridStyle == "Mosaic";
            }
        };
        Install(this, root);
        RefreshRecent();
    }

    void Install(Window window, Panel root, EditorTitleBar? header = null)
    {
        windows.Add(window);
        if (window is BoardWindow editor)
        {
            editor.OpenDiagram = () => _ = Pick(editor);
            editor.ShowAppearance = settings => AppearanceDialog(editor, settings);
            editor.StyleLibrary = (dialog, selector) => Chrome.Dialog(dialog, preferences, selector);
            editor.StyleDialog = dialog => Chrome.Dialog(dialog, preferences);
            editor.TileGrid = preferences.GridStyle == "Mosaic";
        }
        Chrome.Install(window, root, header);
        Palette.Apply(window, preferences.Theme, preferences.Accent);
        Chrome.UpdateIcon(window, preferences.Icon);
        window.ActualThemeVariantChanged += (_, _) =>
        {
            Palette.Refresh(window, preferences.Theme, preferences.Accent);
            Chrome.UpdateIcon(window, preferences.Icon);
        };
        window.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control)) return;
            switch (e.Key)
            {
                case Key.N: NewBoard(); break;
                case Key.O: _ = Pick(window); break;
                case Key.W: window.Close(); break;
                case Key.Q: _ = QuitAsync(); break;
                default: return;
            }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    public async Task<bool> QuitAsync()
    {
        if (quitting) return false;
        quitting = true;
        try
        {
            if (!await BoardWindow.CloseAllAsync(windows.OfType<BoardWindow>())) return false;
            if (windows.OfType<BoardWindow>().Any()) return false;
            if (IsVisible) Close();
            return true;
        }
        finally { quitting = false; }
    }

    void RefreshRecent()
    {
        recent.Children.Clear();
        recent.VerticalAlignment = VerticalAlignment.Top;
        status.Text = null;
        if (preferences.Recent.Count == 0)
        {
            var empty = Label("Diagrams you open or save will appear here.", 14);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            recent.VerticalAlignment = VerticalAlignment.Center;
            empty.Opacity = .65;
            recent.Children.Add(empty);
        }
        foreach (var path in preferences.Recent)
        {
            var folder = Label(Path.GetDirectoryName(path) ?? "", 12);
            folder.Opacity = .68;
            var button = new Button
            {
                Classes = { "tool" }, CornerRadius = new(9), Padding = new(12, 8),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new StackPanel { Spacing = 3, Children = { Label(Path.GetFileNameWithoutExtension(path), 14, true), folder } }
            };
            ToolTip.SetTip(button, path);
            button.Click += (_, _) => OpenBoard(path);
            recent.Children.Add(button);
        }
    }

    async Task Pick(Window? owner = null)
    {
        try
        {
            var file = (await (owner ?? this).StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open diagram", FileTypeFilter = [CanvasFile]
            })).FirstOrDefault();
            if (file?.TryGetLocalPath() is string path && OpenBoard(path) == null && owner != null)
                await ShowOpenError(owner);
        }
        catch (Exception ex)
        {
            status.Text = ex.Message;
            if (owner != null) await ShowOpenError(owner);
        }
    }

    Task ShowOpenError(Window owner)
    {
        var close = new Button { Content = "Close", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        var dialog = new Window
        {
            Title = "Could not open diagram", WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 440, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
            RequestedThemeVariant = owner.ActualThemeVariant, Background = owner.Background,
            Content = new StackPanel
            {
                Margin = new(24), Spacing = 18,
                Children = { new TextBlock { Text = status.Text, TextWrapping = TextWrapping.Wrap }, close }
            }
        };
        close.Click += (_, _) => dialog.Close();
        Chrome.Dialog(dialog, preferences);
        return dialog.ShowDialog(owner);
    }

    public BoardWindow NewBoard() => ShowBoard(new BoardFiles());

    BoardWindow ShowBoard(BoardFiles files)
    {
        var header = new EditorTitleBar();
        var board = new BoardWindow(files, preferences, header.Slots)
        {
            FormatTitle = name => name + " · Tessera", WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Title = Path.GetFileNameWithoutExtension(files.SourcePath ?? "Untitled.canvas") + " · Tessera"
        };
        header.Attach(board, preferences);
        Install(board, (Panel)board.Content!, header);
        void Remember(string path)
        {
            boards[path] = board;
            preferences.Recent.RemoveAll(p => Paths.Equals(p, path));
            preferences.Recent.Insert(0, path);
            preferences.Recent = preferences.Recent.Take(12).ToList();
            preferences.Save();
            RefreshRecent();
        }
        board.FirstSaved += Remember;
        board.Closed += (_, _) =>
        {
            windows.Remove(board);
            if (files.SourcePath is string path) boards.Remove(path);
        };
        board.Show();
        if (files.SourcePath is string path) Remember(path);
        return board;
    }

    public BoardWindow? OpenBoard(string path, bool create = false)
    {
        try
        {
            path = Path.GetFullPath(path);
            if (!path.EndsWith(".canvas", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a .canvas file.");
            if (create && (Path.Exists(path) || Path.Exists(path + ".svg")))
                throw new IOException("That name is already in use. Choose a new name.");
            if (boards.TryGetValue(path, out var existing))
            {
                if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                existing.Activate();
                return existing;
            }
            var files = new BoardFiles(Path.GetDirectoryName(path)!, path + ".svg", create);
            if (create) files.Save();
            return ShowBoard(files);
        }
        catch (Exception ex) { status.Text = ex.Message; return null; }
    }
}
