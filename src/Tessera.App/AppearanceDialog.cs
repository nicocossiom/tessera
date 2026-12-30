using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Tessera.Canvas;

namespace Tessera.App;

public sealed partial class HomeWindow
{
    sealed class Sample(Palette colors) : Control
    {
        public override void Render(DrawingContext dc)
        {
            void Box(string color, double x, double y, double w, double h, double radius = 2) =>
                dc.FillRectangle(Brush.Parse(color), new Rect(x, y, w, h), (float)radius);
            Box(colors.Paper, 0, 0, Bounds.Width, Bounds.Height);
            Box(colors.Panel, 0, 0, Bounds.Width, 13);
            Box(colors.Ink, 6, 4, 5, 5);
            Box(colors.Muted, 15, 5, 22, 3);
            Box(colors.Muted, 112, 5, 8, 3);
            Box(colors.Raised, 6, 20, 12, 35, 4);
            for (int i = 0; i < 3; i++) Box(colors.Muted, 10, 26 + 9 * i, 4, 4);
            var pen = new Pen(Brush.Parse(colors.Muted), 1.2);
            dc.DrawLine(pen, new(55, 37), new(87, 25));
            dc.DrawLine(pen, new(55, 37), new(87, 49));
            Box(colors.Accent, 29, 30, 30, 15, 4);
            Box(colors.OnAccent, 36, 36, 16, 3);
            foreach (int y in new[] { 19, 42 })
            {
                Box(colors.Line, 81, y, 34, 14, 4);
                Box(colors.Ink, 89, y + 6, 18, 2);
            }
            Box(colors.Raised, 39, 61, 58, 8, 4);
            for (int i = 0; i < 6; i++) Box(colors.Muted, 44 + 9 * i, 63, 4, 4);
        }
    }

    async void AppearanceDialog(Window owner, Func<Control>? canvasSettings = null)
    {
        var dialog = new Window
        {
            Title = "Appearance", Width = 806, Height = canvasSettings == null ? 550 : 690,
            MinWidth = 800, MinHeight = 440, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        var body = new Grid { ColumnDefinitions = new("456,*"), ColumnSpacing = 24, Margin = new(24, 10, 24, 16) };
        dialog.Content = body;
        Chrome.Dialog(dialog, preferences);
        var left = new StackPanel { Spacing = 10 };
        var right = new StackPanel { Spacing = 10, Margin = new(0, 0, 14, 0) };
        var scroll = new ScrollViewer { Content = right };
        Grid.SetColumn(scroll, 1);
        body.Children.Add(new ScrollViewer { Content = left });
        body.Children.Add(scroll);
        var themes = new WrapPanel { Width = 456 };
        left.Children.Add(Label("Theme", 16, true));
        left.Children.Add(themes);
        var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var grids = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        right.Children.Add(Label("App icon", 16, true));
        right.Children.Add(icons);
        var accents = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        left.Children.Add(Label("Accent color", 16, true));
        left.Children.Add(accents);
        if (canvasSettings != null)
        {
            var rounded = new CheckBox { Content = "Rounded icon corner", Name = "RoundedCorner", IsChecked = preferences.RoundedCorner };
            var size = new Slider { Name = "IconSize", Minimum = 24, Maximum = 48, TickFrequency = 1,
                IsSnapToTickEnabled = true, Value = preferences.IconSize, IsEnabled = preferences.RoundedCorner };
            AutomationProperties.SetName(size, "Corner icon size");
            var value = Label($"Icon size   {preferences.IconSize} px", 13);
            rounded.IsCheckedChanged += (_, _) => size.IsEnabled = preferences.RoundedCorner = rounded.IsChecked == true;
            size.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty) return;
                preferences.IconSize = (int)Math.Round(size.Value);
                value.Text = $"Icon size   {preferences.IconSize} px";
            };
            left.Children.Add(Label("Title bar", 16, true));
            left.Children.Add(rounded);
            var height = new Slider { Name = "BarHeight", Minimum = 28, Maximum = 44, TickFrequency = 1,
                IsSnapToTickEnabled = true, Value = preferences.BarHeight };
            AutomationProperties.SetName(height, "Title bar height");
            var heightLabel = Label($"Bar height   {preferences.BarHeight} px", 13);
            height.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty) return;
                preferences.BarHeight = (int)Math.Round(height.Value);
                heightLabel.Text = $"Bar height   {preferences.BarHeight} px";
            };
            size.Width = height.Width = 185;
            left.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 36, Children = {
                new StackPanel { Children = { value, size } }, new StackPanel { Children = { heightLabel, height } } } });
        }
        right.Children.Add(Label("Canvas grid", 16, true));
        right.Children.Add(grids);
        var paper = new ContentControl();
        right.Children.Add(paper);
        var images = new List<Bitmap>();
        var cards = new List<(Button Card, Func<bool> Selected)>();
        void MarkSelection()
        {
            foreach (var (card, selected) in cards)
            {
                card.BorderBrush = (IBrush)dialog.Resources[selected() ? "Action" : "Line"]!;
                card.BorderThickness = new(selected() ? 2 : 1);
                card.Padding = new(selected() ? 5 : 6);
            }
        }
        void Choice(Panel group, Control sample, string text, string name, Func<bool> selected, Action apply)
        {
            var caption = Label(text, 12, true);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            var button = new Button
            {
                Name = name.Replace(" ", ""), CornerRadius = new(10), Background = Brushes.Transparent,
                Margin = group == themes ? new(0, 0, 8, 9) : new(0),
                Content = new StackPanel { Spacing = 5, Children = {
                    new Border { Child = sample, ClipToBounds = true, CornerRadius = new(5), IsHitTestVisible = false }, caption } }
            };
            AutomationProperties.SetName(button, text);
            cards.Add((button, selected));
            button.Click += (_, _) => { apply(); MarkSelection(); };
            group.Children.Add(button);
        }
        void Refresh()
        {
            Palette.Apply(dialog, preferences.Theme, preferences.Accent);
            Chrome.UpdateIcon(dialog, preferences.Icon);
            cards.RemoveAll(c => c.Card.Parent != themes);
            grids.Children.Clear();
            icons.Children.Clear();
            foreach (var image in images) image.Dispose();
            images.Clear();
            var dark = dialog.ActualThemeVariant == ThemeVariant.Dark;
            foreach (var icon in new[] { "Mosaic", "T" })
            {
                using var stream = AssetLoader.Open(new Uri($"avares://Tessera/Assets/{(icon == "T" ? "t" : "graph")}-{(dark ? "dark" : "light")}.png"));
                var bitmap = new Bitmap(stream);
                images.Add(bitmap);
                Choice(icons, new Image { Width = 100, Height = 44, Source = bitmap }, icon, "Icon" + icon,
                    () => preferences.Icon == icon, () => { preferences.Icon = icon; Chrome.UpdateIcon(dialog, icon); });
            }
            foreach (var grid in new[] { "Mosaic", "Dots" })
            {
                var color = (Palette.All.FirstOrDefault(p => p.Name == preferences.Theme) ?? Palette.All[dark ? 1 : 0]).Paper;
                var preview = new Border { Width = 100, Height = 62, Background = Brush.Parse(color) };
                if (grid == "Mosaic")
                    preview.Child = new Border { Background = MosaicPattern.Brush(dark, .72, .26) };
                else
                {
                    var dots = new BoardView(new Tessera.Core.Board()) { TileGrid = false, Focusable = false };
                    dots.SetPaper(color);
                    preview.Child = dots;
                }
                Choice(grids, preview, grid, "Grid" + grid, () => preferences.GridStyle == grid, () => preferences.GridStyle = grid);
            }
            paper.Content = canvasSettings?.Invoke();
            accents.Children.Clear();
            void SetAccent(string? color) { preferences.Accent = color; Refresh(); }
            var follow = new Button { Content = "Follow theme", Name = "FollowAccent", Classes = { "tool" }, CornerRadius = new(7) };
            follow.Classes.Set("format-active", preferences.Accent == null);
            follow.Click += (_, _) => SetAccent(null);
            accents.Children.Add(follow);
            foreach (var color in new[] { "#357BEC", "#875BE8", "#D84C88", "#E06539", "#D99C22", "#249E78" })
            {
                var swatch = new Button { Name = "Accent" + color[1..], Background = Brush.Parse(color), Width = 28, Height = 28,
                    CornerRadius = new(14), BorderThickness = new(preferences.Accent == color ? 2 : 0), BorderBrush = dialog.Foreground };
                AutomationProperties.SetName(swatch, color);
                swatch.Click += (_, _) => SetAccent(color);
                accents.Children.Add(swatch);
            }
            var custom = new Button { Name = "AccentCustom", Background = Tessera.Editor.EditorColorPicker.Wheel(), Content = "+",
                Foreground = Brushes.White, Width = 30, Height = 30, Padding = new(0), CornerRadius = new(15) };
            AutomationProperties.SetName(custom, "Custom accent");
            custom.Click += (_, _) => Tessera.Editor.EditorColorPicker.Create("Accent", ((ISolidColorBrush)dialog.Resources["Action"]!).Color,
                (color, _) => SetAccent(color)).ShowAt(custom);
            accents.Children.Add(custom);
            MarkSelection();
        }
        foreach (var name in Palette.All.Select(x => x.Name).Prepend("System"))
        {
            var palette = Palette.All.FirstOrDefault(x => x.Name == name) ??
                Palette.All[Application.Current!.ActualThemeVariant == ThemeVariant.Dark ? 1 : 0];
            Choice(themes, new Sample(palette) { Width = 130, Height = 74 }, name, "Theme" + name,
                () => preferences.Theme == name, () => { preferences.Theme = name; Refresh(); });
        }
        Refresh();
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); };
        try { await dialog.ShowDialog(owner); }
        finally { foreach (var image in images) image.Dispose(); }
    }
}
