using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Tessera.Editor;

public static class EditorColorPicker
{
    static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static IBrush Wheel() => new ConicGradientBrush
    {
        GradientStops =
                    {
                        new GradientStop(Color.Parse("#FF4D4D"), 0), new GradientStop(Color.Parse("#FFD24D"), 0.17),
                        new GradientStop(Color.Parse("#5CE65C"), 0.33), new GradientStop(Color.Parse("#4DD2FF"), 0.5),
                        new GradientStop(Color.Parse("#5C5CFF"), 0.67), new GradientStop(Color.Parse("#E64DE6"), 0.83),
                        new GradientStop(Color.Parse("#FF4D4D"), 1),
                    },
    };

    public static Flyout Create(string prefix, Color start, Action<string, string?> commit, Action<string>? preview = null)
    {
        var square = new Avalonia.Controls.Primitives.ColorSpectrum
        {
            Name = prefix + "Spectrum",
            Width = 248,
            Height = 168,
            Color = start,
            Shape = ColorSpectrumShape.Box,
            Components = ColorSpectrumComponents.SaturationValue,
            CornerRadius = new CornerRadius(6),
        };
        var hue = new Avalonia.Controls.Primitives.ColorSlider
        {
            Name = prefix + "Hue",
            Width = 248,
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Color = start,
            ColorModel = ColorModel.Hsva,
            ColorComponent = ColorComponent.Component1,
            IsAlphaVisible = false,
            IsPerceptive = false,
            IsRoundingEnabled = true,
        };
        var hex = new TextBox { Name = prefix + "Hex", PlaceholderText = "#RRGGBB", Text = Hex(start), Width = 248 };
        var nameBox = new TextBox { Name = prefix + "Name", PlaceholderText = EditorDefaults.Label("Settings_ColorName"), Width = 248 };
        var save = Dialogs.Button(EditorDefaults.Label("Common_Save"), primary: true);
        save.Name = prefix == "SettingAccent" ? "SaveAccent" : prefix + "Save";
        var picker = new StackPanel { Name = prefix + "Picker", Spacing = 10, Children = { square, hue, hex, nameBox, save } };
        var syncing = false;
        void Take(Color c, Control from)
        {
            if (syncing) return;
            syncing = true;
            if (from != square) square.Color = c;
            if (from != hue) hue.Color = c;
            if (from != hex) hex.Text = Hex(c);
            syncing = false;
            save.IsEnabled = true;
            preview?.Invoke(Hex(c));
        }
        square.ColorChanged += (_, e) => Take(e.NewColor, square);
        hue.ColorChanged += (_, e) => Take(e.NewColor, hue);
        hex.TextChanged += (_, _) =>
        {
            var text = (hex.Text ?? "").Trim();
            if (!text.StartsWith('#')) text = "#" + text;
            save.IsEnabled = Themes.IsColour(text);
            if (save.IsEnabled) Take(Color.Parse(text), hex);
        };
        var flyout = new Flyout { Content = picker, Placement = PlacementMode.BottomEdgeAlignedLeft };
        save.Click += (_, _) =>
        {
            var color = Hex(square.Color);
            var label = nameBox.Text?.Trim();
            commit(color, label);
            flyout.Hide();
        };
        return flyout;
    }
}
