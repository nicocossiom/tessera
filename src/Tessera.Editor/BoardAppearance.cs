using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tessera.Canvas;
using Avalonia.Styling;

namespace Tessera.Editor;

public partial class BoardWindow
{
    readonly IBoardPreferences? boardPreferences;
    readonly Dictionary<string, string> localColors = [];
    Dictionary<string, string> SavedColors => boardPreferences?.CustomAccents ?? localColors;
    IEnumerable<string> BoardColors(BoardView view, bool fill = false) => palette.Where(hex => BoardView.DarkColor(hex) == (fill ? view.IsDarkPaper : !view.IsDarkPaper)).Concat(view.CustomColors)
        .Concat(SavedColors.Keys.Where(Themes.IsColour)).Distinct(StringComparer.OrdinalIgnoreCase);

    void CustomColor(Panel panel, string id, Func<string> current, Action<string> apply,
        Action<string>? preview = null, Action? cancel = null)
    {
        Button button = null!;
        button = ActionItem(panel, new PathIcon { Data = Geometry.Parse("M10 0H14V10H24V14H14V24H10V14H0V10H10Z"), Width = 12, Height = 12, Foreground = Brushes.White },
            T("Custom color…", "Color personalizado…"), () =>
            {
                bool saved = false;
                var picker = EditorColorPicker.Create(id, Color.Parse(current()), (color, name) =>
                {
                    saved = true;
                    SavedColors[color] = string.IsNullOrWhiteSpace(name) ? SavedColors.GetValueOrDefault(color, color) : name;
                    apply(color);
                    boardPreferences?.Save();
                }, preview);
                picker.Closed += (_, _) => { if (!saved) cancel?.Invoke(); };
                picker.ShowAt(button);
            }, id + "Custom");
        button.Background = EditorColorPicker.Wheel();
        button.Width = button.Height = button.MinWidth = 28;
        button.Padding = new(3);
        button.Margin = new(2);
    }

    void PaperMenu(StackPanel menu, BoardView view, Action rebuild, Action<bool> grid)
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var selected = dark ? darkPaper : lightPaper;
        void Choose(string? hex)
        {
            if (dark) darkPaper = hex; else lightPaper = hex;
            ApplyPaper(view);
            if (boardPreferences != null)
            {
                boardPreferences.BoardDarkBackground = darkPaper;
                boardPreferences.BoardLightBackground = lightPaper;
                boardPreferences.Save();
            }
            rebuild();
        }
        void Mode(string id, string icon, string label, string name)
        {
            var button = ActionItem(menu, GlyphWith(icon, label), label, () =>
            {
                appearanceMode = id;
                ApplyAppearance(view);
                if (boardPreferences != null)
                {
                    boardPreferences.BoardAppearance = id;
                    boardPreferences.Save();
                }
                rebuild();
            }, name);
            button.Classes.Set("format-active", appearanceMode == id);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
        }
        var heading = new TextBlock { Text = T("Canvas color", "Color del lienzo"), Margin = new(7, 8, 0, 3), FontWeight = FontWeight.SemiBold };
        if (ShowAppearance == null)
        {
            Mode("auto", "lucide-monitor", T("Follow theme", "Usar tema"), "BoardFollowTheme");
            Mode("light", "lucide-sun", T("Light", "Claro"), "BoardLight");
            Mode("dark", "lucide-moon", T("Dark", "Oscuro"), "BoardDark");
            menu.Children.Add(new Separator());
        }
        else
        {
            menu.Children.Add(heading);
            var follow = ActionItem(menu, GlyphWith("lucide-monitor", T("Follow theme", "Usar tema")),
                T("Reset canvas color", "Restablecer color"), () => Choose(null), "BoardFollowTheme");
            follow.Classes.Set("format-active", selected == null);
            follow.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        if (ShowAppearance == null) menu.Children.Add(heading);
        var colors = new WrapPanel { Width = 192 };
        menu.Children.Add(new ScrollViewer { Content = colors, MaxHeight = 132 });
        string[] presets = dark
            ? [BoardView.DarkPaper, "#000000", "#242424", "#343434", "#414141", "#202530", "#1D2A25", "#2B2125", "#272435"]
            : [BoardView.LightPaper, "#FFFFFF", "#EEEEEE", "#FFF6DF", "#E8F4EA", "#E3EFFB", "#F8E9EF", "#EFEAFB", "#FAF4EB"];
        var custom = SavedColors.Keys.Where(c => Themes.IsColour(c) && BoardView.DarkColor(c) == dark);
        foreach (var color in presets.Concat(custom).Concat(selected == null ? [] : new[] { selected }).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var chip = Chip(color);
            chip.CornerRadius = new(10);
            var swatch = ActionItem(colors, chip, SavedColors.GetValueOrDefault(color, color), () => Choose(ShowAppearance == null && color == presets[0] ? null : color), "Paper" + color[1..]);
            swatch.Width = swatch.MinWidth = swatch.Height = 32;
            swatch.Padding = new(4);
            swatch.Classes.Set("format-active", color == (selected ?? (ShowAppearance == null ? presets[0] : hostPaper)));
        }
        CustomColor(colors, "Paper", () => view.Paper, Choose, view.SetPaper, () => ApplyPaper(view));
        menu.Children.Add(new Separator());
        var dots = new CheckBox { Content = T("Show grid", "Mostrar cuadrícula"), IsChecked = view.ShowGrid, Margin = new(6, 0), Name = "PaperGrid" };
        dots.IsCheckedChanged += (_, _) => grid(dots.IsChecked == true);
        menu.Children.Add(dots);
        menu.Children.Add(new TextBlock { Text = T("Editor only. Exports stay unchanged.", "Solo en el editor. No cambia la exportación."), FontSize = 12, Opacity = .7, TextWrapping = TextWrapping.Wrap, Margin = new(7, 2, 7, 6) });
    }
    string appearanceMode = "auto";
    string? lightPaper, darkPaper;
    ResourceDictionary? localTheme;

    ThemeVariant hostVariant = ThemeVariant.Default;
    string? hostPaper;

    public void SetThemePaper(string paper)
    {
        hostPaper = paper;
        ApplyPaper(documentView);
    }

    public void UseHostTheme(ThemeVariant variant, string? paper)
    {
        appearanceMode = "auto";
        hostVariant = variant;
        hostPaper = paper;
        ApplyAppearance(documentView);
    }

    void ApplyPaper(BoardView view)
    {
        var paper = ActualThemeVariant == ThemeVariant.Dark ? darkPaper : lightPaper;
        view.SetPaper(paper != null && Themes.IsColour(paper) ? paper : appearanceMode == "auto" ? hostPaper : null);
    }

    void ApplyAppearance(BoardView view)
    {
        if (localTheme != null) Resources.MergedDictionaries.Remove(localTheme);
        localTheme = null;
        RequestedThemeVariant = appearanceMode switch
        {
            "dark" => ThemeVariant.Dark, "light" => ThemeVariant.Light, _ => hostVariant
        };
        localTheme = new ResourceDictionary();
        Themes.Populate(localTheme, ActualThemeVariant == ThemeVariant.Dark);
        Resources.MergedDictionaries.Add(localTheme);
        ApplyPaper(view);
    }
}
