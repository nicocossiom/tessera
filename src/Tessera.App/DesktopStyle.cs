using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Tessera.Editor;

namespace Tessera.App;

internal record Palette(string Name, bool Dark, string Paper, string Panel, string Raised, string Line,
    string Ink, string Muted, string Accent, string OnAccent)
{
    internal static readonly Palette[] All =
    [
        new("Light", false, "#F4F4F4", "#FFFFFF", "#EBEBEB", "#DEDEDE", "#191919", "#666666", "#000000", "#FFFFFF"),
        new("Dark", true, "#1E1E1E", "#252526", "#2D2D2D", "#3C3C3C", "#D4D4D4", "#9D9D9D", "#FFFFFF", "#000000"),
        new("Black", true, "#000000", "#000000", "#161616", "#1C1C1C", "#FFFFFF", "#8B8B8B", "#FFFFFF", "#000000"),
        new("Solarized Light", false, "#FDF6E3", "#FFFBEF", "#EEE8D5", "#E2DBC6", "#073642", "#657B83", "#00756E", "#FFFFFF"),
        new("Solarized Dark", true, "#002B36", "#073642", "#0B4150", "#124B5A", "#EEE8D5", "#93A1A1", "#48D1BB", "#000000"),
        new("Dracula", true, "#282A36", "#21222C", "#343746", "#44475A", "#F8F8F2", "#A4A9CC", "#BD93F9", "#000000"),
        new("Tokyo Night", true, "#1A1B26", "#16161E", "#24283B", "#292E42", "#C0CAF5", "#7A82AB", "#7AA2F7", "#000000"),
        new("Monokai", true, "#272822", "#1E1F1C", "#3E3D32", "#49483E", "#F8F8F2", "#A59F85", "#A6E22E", "#000000")
    ];

    internal static void Apply(Window window, string name, string? accent)
    {
        var selected = All.FirstOrDefault(p => p.Name == name);
        var variant = selected == null ? ThemeVariant.Default : selected.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        if (window is BoardWindow editor) editor.UseHostTheme(variant, selected?.Paper);
        else window.RequestedThemeVariant = variant;
        Refresh(window, name, accent);
    }

    internal static void Refresh(Window window, string name, string? accent)
    {
        var selected = All.FirstOrDefault(p => p.Name == name);
        var colors = selected != null && selected.Dark == (window.ActualThemeVariant == ThemeVariant.Dark)
            ? selected : All[window.ActualThemeVariant == ThemeVariant.Dark ? 1 : 0];
        if (window is HomeWindow home) home.Artwork.Background = Tessera.Canvas.MosaicPattern.Brush(colors.Dark, 1, .13);
        if (window is BoardWindow editor) editor.SetThemePaper(colors.Paper);
        var resources = window.Resources;
        var tint = Color.Parse(accent ?? colors.Accent);
        static double Linear(byte v) => v <= 10 ? v / 3294.6 : Math.Pow((v / 255d + .055) / 1.055, 2.4);
        var ink = .2126 * Linear(tint.R) + .7152 * Linear(tint.G) + .0722 * Linear(tint.B) > .179 ? Brushes.Black : Brushes.White;
        resources["OnAction"] = ink;
        resources["SelectedFill"] = new SolidColorBrush(tint, .16);
        resources["SelectedEdge"] = new SolidColorBrush(tint, .65);
        var action = new SolidColorBrush(tint);
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            foreach (var key in new[] { "SliderThumbBackground", "SliderTrackValueFill", "CheckBoxCheckBackgroundFillChecked",
                "CheckBoxCheckBackgroundStrokeChecked", "TextControlBorderBrushFocused" })
                resources[key + state] = action;
            resources["CheckBoxCheckGlyphForegroundChecked" + state] = ink;
        }
        if (window is BoardWindow board) board.SetAccent(tint);
        resources["TextControlBackground"] = resources["ComboBoxBackground"] = Brush.Parse(colors.Raised);
        resources["TextControlBackgroundFocused"] = resources["ComboBoxDropDownBackground"] = Brush.Parse(colors.Panel);
        resources["TextControlForegroundFocused"] = Brush.Parse(colors.Ink);
        resources["Muted"] = Brush.Parse(colors.Muted);
        resources["CaptionHover"] = Brush.Parse(colors.Raised);
        resources["Canvas"] = Brush.Parse(colors.Paper);
        resources["Panel"] = Brush.Parse(colors.Panel);
        resources["Line"] = Brush.Parse(colors.Line);
        resources["Ink"] = window.Foreground = Brush.Parse(colors.Ink);
        resources["Action"] = action;
        window.Background = Brush.Parse(colors.Paper);
    }
}

internal static class Chrome
{
    internal static Image Mark(Window owner, int size)
    {
        var image = new Image { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        image.Bind(Image.SourceProperty, owner.GetResourceObservable("AppMark"));
        owner.Closed += (_, _) => (image.Source as Bitmap)?.Dispose();
        return image;
    }

    internal static void UpdateIcon(Window owner, string style)
    {
        var suffix = owner.ActualThemeVariant == ThemeVariant.Dark ? "dark" : "light";
        var file = style == "T" ? "t" : "graph";
        using var stream = AssetLoader.Open(new Uri($"avares://Tessera/Assets/{file}-{suffix}.png"));
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        bytes.Position = 0;
        var mark = new Bitmap(bytes);
        owner.Resources.TryGetValue("AppMark", out var previous);
        owner.Resources["AppMark"] = mark;
        owner.Icon = new WindowIcon(mark);
        (previous as Bitmap)?.Dispose();
        if (OperatingSystem.IsMacOS() && owner is HomeWindow) DockIcon.Set(bytes.ToArray());
    }

    internal static void Dialog(Window dialog, Preferences preferences, Control? selector = null)
    {
        if (dialog.Content is not Control body) return;
        dialog.Content = null;
        dialog.CanMinimize = false;
        dialog.CanMaximize = false;
        dialog.Classes.Add("tessera-dialog");
        Palette.Apply(dialog, preferences.Theme, preferences.Accent);
        UpdateIcon(dialog, preferences.Icon);
        var root = new DockPanel();
        var caption = new Panel { Height = 36 };
        DockPanel.SetDock(caption, Dock.Top);
        root.Children.Add(caption);
        root.Children.Add(body);
        dialog.Content = root;
        Install(dialog, caption, modal: true);
        var title = new TextBlock { FontWeight = FontWeight.SemiBold, Margin = new(16, 0, 46, 0),
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        title.Bind(TextBlock.TextProperty, dialog.GetObservable(Window.TitleProperty));
        if (dialog.Title is "Appearance" or "Library" or "Biblioteca")
        {
            title.Margin = new(40, 0, 46, 0);
            var icon = BoardWindow.CommandIcon(dialog.Title == "Appearance" ? "lucide-palette" : "library");
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.Margin = new(14, 0, 0, 0);
            icon.IsHitTestVisible = false;
            caption.Children.Add(icon);
        }
        caption.Children.Add(title);
        if (selector != null)
        {
            WindowDecorationProperties.SetElementRole(selector, WindowDecorationsElementRole.User);
            caption.Children.Add(selector);
        }
        dialog.Closed += (_, _) =>
        {
            if (dialog.Resources.TryGetValue("AppMark", out var mark)) (mark as Bitmap)?.Dispose();
        };
    }

    internal static void Install(Window window, Panel root, EditorTitleBar? header = null, bool modal = false)
    {
        window.ExtendClientAreaToDecorationsHint = true;
        window.ExtendClientAreaTitleBarHeightHint = 0;
        window.WindowDecorations = WindowDecorations.BorderOnly;
        var drag = header?.DragArea ?? new Border { Background = Brushes.Transparent, Height = modal ? 36 : 66, VerticalAlignment = VerticalAlignment.Top };
        WindowDecorationProperties.SetElementRole(drag, WindowDecorationsElementRole.TitleBar);
        drag.PointerPressed += (_, e) =>
        {
            if (window.IsExtendedIntoWindowDecorations || !e.GetCurrentPoint(drag).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2 && window.CanMaximize) ToggleMaximize();
            else window.BeginMoveDrag(e);
            e.Handled = true;
        };
        void ToggleMaximize() => window.WindowState = window.WindowState == WindowState.Maximized
            ? WindowState.Normal : WindowState.Maximized;
        var row = header?.Captions ?? new StackPanel { Orientation = Orientation.Horizontal };
        if (header == null)
        {
            root.Children.Insert(0, drag);
            if (modal)
            {
                row.HorizontalAlignment = HorizontalAlignment.Right;
                root.Children.Add(row);
            }
            else
            {
                var bar = new Border
                {
                    Child = row, CornerRadius = new(11), BorderThickness = new(1), Padding = new(2),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(16)
                };
                bar.Bind(Border.BackgroundProperty, bar.GetResourceObservable("Panel"));
                bar.Bind(Border.BorderBrushProperty, bar.GetResourceObservable("Line"));
                root.Children.Add(bar);
            }
        }
        const string maximize = "M0 0H14V14H0Z M1.5 1.5V12.5H12.5V1.5Z";
        const string restoreIcon = "M3 0H14V11H12.5V1.5H3Z M0 3H11V14H0Z M1.5 4.5V12.5H9.5V4.5Z";
        const string close = "M0 1.2L1.2 0L7 5.8L12.8 0L14 1.2L8.2 7L14 12.8L12.8 14L7 8.2L1.2 14L0 12.8L5.8 7Z";
        static PathIcon Glyph(string path, double height = 14) =>
            new() { Data = Geometry.Parse(path), Width = 14, Height = height };

        Button Caption(string label, PathIcon symbol, WindowDecorationsElementRole role, Action run)
        {
            var button = new Button
            {
                Content = symbol, Classes = { "tool" }, Width = 36, Height = 34, Padding = new(0),
                CornerRadius = new(8), HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            if (header != null)
            {
                button.Width = 42;
                button.Height = header.Captions.Height;
                button.MinHeight = 0;
                button.CornerRadius = new(0);
                symbol.Width = 12;
                if (symbol.Height > 2) symbol.Height = 12;
            }
            AutomationProperties.SetName(button, label);
            ToolTip.SetTip(button, label);
            WindowDecorationProperties.SetElementRole(button, role);
            button.Click += (_, _) => run();
            row.Children.Add(button);
            return button;
        }
        if (window.CanMinimize)
            Caption("Minimize", Glyph("M0 0H14V1.6H0Z", 1.6), WindowDecorationsElementRole.MinimizeButton, () => window.WindowState = WindowState.Minimized);
        var max = window.CanMaximize ? Caption("Maximize", Glyph(maximize), WindowDecorationsElementRole.MaximizeButton, ToggleMaximize) : null;
        Caption("Close", Glyph(close), WindowDecorationsElementRole.CloseButton, window.Close).Classes.Add("close");
        if (max == null) return;
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property != Window.WindowStateProperty) return;
            var restore = window.WindowState == WindowState.Maximized;
            ((PathIcon)max.Content!).Data = Geometry.Parse(restore ? restoreIcon : maximize);
            AutomationProperties.SetName(max, restore ? "Restore" : "Maximize");
            ToolTip.SetTip(max, restore ? "Restore" : "Maximize");
        };
    }
}
