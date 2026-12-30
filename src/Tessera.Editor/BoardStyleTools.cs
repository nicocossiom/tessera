using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Tessera.Canvas;

namespace Tessera.Editor;

public partial class BoardWindow
{

    static readonly string[] palette = (
        "#FFFFFF #F1F5F9 #CBD5E1 #94A3B8 #64748B #334155 #182C46 #000000 " +
        "#FEE2E2 #FFEDD5 #FEF3C7 #DCFCE7 #CCFBF1 #DBEAFE #EDE9FE #FCE7F3 " +
        "#FCA5A5 #FDBA74 #FCD34D #86EFAC #5EEAD4 #93C5FD #C4B5FD #F9A8D4 " +
        "#EF4444 #F97316 #EAB308 #22C55E #14B8A6 #3B82F6 #8B5CF6 #EC4899 " +
        "#991B1B #9A3412 #854D0E #166534 #115E59 #1E40AF #5B21B6 #9D174D").Split(' ');
    static bool CanFill(Card c) => c.Shape is not ("symbol" or "plain" or "ink" or "highlight" or "group" or "frame");
    static bool CanFormat(Card c) => c.IsLine || c.Type == "text" && c.Shape is not ("symbol" or "class" or "entity" or "marker" or "ink");
    static Border Chip(string color, bool outline = false) => new()
    {
        Width = 20,
        Height = 20,
        CornerRadius = new(5),
        Background = outline ? Brushes.Transparent : Brush.Parse(color),
        BorderBrush = outline ? Brush.Parse(color) : Brush.Parse("#66808080"),
        BorderThickness = new(outline ? 3 : 1)
    };

    static void SyncEnds(StackPanel row, bool start, bool end)
    {
        for (int i = 0; i < row.Children.Count; i++)
            row.Children[i].Classes.Set("format-active", i == (start ? 2 : 0) + (end ? 1 : 0));
    }
    StackPanel Endings(BoardView view, bool drawing)
    {
        var row = Row();
        string[] labels = [T("Line", "Línea"), T("End arrow", "Flecha final"), T("Start arrow", "Flecha inicial"), T("Both ends", "Ambos extremos")];
        foreach (var i in Enumerable.Range(0, 4))
            ActionItem(row, Glyph("end" + i), labels[i], () =>
            {
                bool start = i >= 2, end = i % 2 == 1;
                SyncEnds(row, start, end);
                if (drawing) { view.LineStart = start; view.LineEndArrow = end; view.Tool = Tool.Line; view.Focus(); }
                else Live(() => view.SetEnds(start, end));
            }, (drawing ? "DrawEnd" : "SelectionEnd") + i);
        SyncEnds(row, drawing ? view.LineStart : view.StartsWithArrow, drawing ? view.LineEndArrow : view.EndsWithArrow);
        return row;
    }
    StackPanel StrokeOptions(string current, Action<string> change)
    {
        var row = Row();
        foreach (var (value, label) in new[] {
            ("draw", T("Draw", "A mano")), ("dashed", T("Dashed", "Discontinua")),
            ("dotted", T("Dotted", "Punteada")), ("solid", T("Solid", "Continua")) })
        {
            var button = ActionItem(row, Glyph("stroke-" + value), label, () =>
            {
                foreach (var item in row.Children.OfType<Button>()) item.Classes.Set("format-active", item.Name == "Stroke" + value);
                change(value);
            }, "Stroke" + value);
            button.Classes.Set("format-active", current == value);
        }
        return row;
    }

    Button AppearanceButton(Panel panel, BoardView view, bool outline, bool compact, Action? closed = null, string? channel = null)
    {
        string Value(Card c) => channel switch { "textColor" => view.DisplayText(c), "symbolColor" => view.DisplaySymbol(c), _ => outline ? view.DisplayOutline(c) : view.DisplayFill(c) };
        var label = channel == "textColor" ? T("Text color", "Color de texto") : channel == "symbolColor" ? T("Symbol color", "Color de símbolo") : outline ? T("Outline", "Borde") : T("Fill", "Relleno");
        var holder = Row(); holder.Spacing = 9;
        var chip = Chip("#FFFFFF", outline);
        if (compact && channel == "textColor")
        {
            var sample = new StackPanel { Spacing = 1 };
            sample.Children.Add(new TextBlock { Text = "A", FontSize = 15, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center });
            chip.Height = 4; chip.CornerRadius = new(1); chip.BorderThickness = new(0);
            sample.Children.Add(chip); holder.Children.Add(sample);
        }
        else holder.Children.Add(chip);
        if (!compact)
        {
            holder.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Width = 135 });
            holder.Children.Add(Glyph("next"));
        }
        Button button = null!;
        void Sync()
        {
            if (view.StyleTarget is not { } card) return;
            if (channel != null) chip.Background = Brush.Parse(Value(card));
            else if (outline) chip.BorderBrush = Brush.Parse(view.DisplayOutline(card));
            else { chip.Background = Brush.Parse(view.DisplayFill(card)); chip.Opacity = Math.Max(.15, card.FillOpacity / 100d); }
        }
        button = ActionItem(panel, holder, label, () => { }, (compact ? "Quick" : "Property") + (channel ?? (outline ? "Outline" : "Fill")));
        var popup = new Flyout();
        button.Flyout = popup;
        popup.Opening += (_, _) =>
        {
            if (view.StyleTarget is not { } card) return;
            var content = new StackPanel { Spacing = 9, Width = 224 };
            popup.Content = content;
            content.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold });
            var colors = new WrapPanel { Width = 224 };
            content.Children.Add(colors);
            var custom = Row();
            var value = Value(card);
            var preview = Chip(value);
            custom.Children.Add(preview);
            var input = new TextBox { Width = 151, Text = value, MaxLength = 7, PlaceholderText = "#RRGGBB", Name = "BoardHex" };
            custom.Children.Add(input);
            void Change(string hex)
            {
                if (hex == value) return;
                value = hex; preview.Background = Brush.Parse(hex);
                Live(() => { if (channel != null) view.SetStyle(channel, hex); else if (outline) view.SetOutline(hex); else view.SetStyle("fill", hex); });
                Sync();
            }
            void Swatches()
            {
                colors.Children.Clear();
                foreach (var color in view.SuggestedColors(!outline && channel == null).Concat(BoardColors(view, !outline && channel == null)).Distinct())
                {
                    var swatch = ActionItem(colors, Chip(color), SavedColors.GetValueOrDefault(color, color), () => { input.Text = color; Change(color); });
                    swatch.Width = swatch.MinWidth = swatch.Height = 28;
                    swatch.Padding = new(3);
                }
                CustomColor(colors, "StylePicker", () => value, color => { input.Text = color; Change(color); Swatches(); });
            }
            Swatches();
            var add = ActionItem(custom, Glyph("plus"), T("Remember custom color", "Recordar color personalizado"), () =>
            {
                if (input.Text?.ToUpperInvariant() != value.ToUpperInvariant()) return;
                if (!palette.Contains(value)) Live(() => view.RememberColor(value));
                Swatches();
            });
            input.TextChanged += (_, _) =>
            {
                var hex = input.Text?.ToUpperInvariant();
                add.IsEnabled = hex is { Length: 7 } && hex.StartsWith('#') && Color.TryParse(hex, out _);
                if (add.IsEnabled) Change(hex!);
            };
            content.Children.Add(custom);
            if (channel != null) return;
            if (!outline)
            {
                var row = Row(); content.Children.Add(row);
                row.Children.Add(new TextBlock { Text = T("Fill opacity", "Opacidad del relleno"), Width = 171 });
                var percent = new TextBlock { Text = card.FillOpacity + "%" }; row.Children.Add(percent);
                var slider = new Slider { Minimum = 0, Maximum = 100, Value = card.FillOpacity, TickFrequency = 1, IsSnapToTickEnabled = true, Name = "BoardFillOpacity" };
                bool dragging = false;
                void Commit()
                {
                    if (!dragging) return;
                    dragging = false;
                    view.PreviewOpacity(null);
                    int n = (int)Math.Round(slider.Value);
                    if (view.StyleTarget?.FillOpacity != n) Live(() => view.SetStyle("fillOpacity", n.ToString()));
                    Sync();
                }
                slider.AddHandler(PointerPressedEvent, (_, _) => dragging = true, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                slider.AddHandler(PointerReleasedEvent, (_, _) => Commit(), Avalonia.Interactivity.RoutingStrategies.Bubble, true);
                slider.DetachedFromVisualTree += (_, _) => Commit();
                slider.ValueChanged += (_, _) =>
                {
                    int n = (int)Math.Round(slider.Value);
                    percent.Text = n + "%";
                    if (dragging) { view.PreviewOpacity(n); return; }
                    if (view.StyleTarget?.FillOpacity != n) Live(() => view.SetStyle("fillOpacity", n.ToString()));
                    Sync();
                };
                content.Children.Add(slider);
            }
            else
            {
                var row = Row(); content.Children.Add(row);
                row.Children.Add(new TextBlock { Text = T("Width", "Grosor"), Width = 116, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(Number("OutlineWidth", (int)card.Weight, 0, 12, 88, width =>
                {
                    if (view.StyleTarget?.Weight != width) Live(() => view.SetStyle("weight", width.ToString()));
                }));
                content.Children.Add(StrokeOptions(card.StrokeStyle, value => Live(() => view.SetStyle("dash", value))));
            }
        };
        popup.Closed += (_, _) => { popup.Content = null; closed?.Invoke(); };
        if (!compact) button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Tag = (Action)Sync;
        Sync();
        return button;
    }
    void Typography(StackPanel panel, BoardView view, Card card, bool quick = false)
    {
        if (quick)
        {
            var colors = new WrapPanel { Width = 224 };
            panel.Children.Add(colors);
            var custom = Row();
            var hex = new TextBox { Name = "BoardHex", Width = 174, Text = view.DisplayText(card), MaxLength = 7 };
            custom.Children.Add(hex);
            panel.Children.Add(custom);
            void Change(string value)
            {
                if (view.StyleTarget == null || value == view.DisplayText(view.StyleTarget)) return;
                Live(() => view.SetStyle("textColor", value));
                hex.Text = value;
            }
            foreach (var color in view.SuggestedColors(false).Append(view.IsDarkPaper ? "#FFFFFF" : "#000000").Concat(SavedColors.Keys).Distinct())
            {
                var swatch = ActionItem(colors, Chip(color), SavedColors.GetValueOrDefault(color, color), () => Change(color));
                swatch.Width = swatch.MinWidth = swatch.Height = 28; swatch.Padding = new(3);
            }
            CustomColor(custom, "TypeColor", () => view.DisplayText(view.StyleTarget ?? card), Change);
            hex.TextChanged += (_, _) => { if (hex.Text is { } value && Themes.IsColour(value)) Change(value); };
        }
        else AppearanceButton(panel, view, false, false, channel: "textColor");
        var fonts = Row(); panel.Children.Add(fonts);
        FontPicker(fonts, view, card);
        fonts.Children.Add(Number("BoardFontSize", card.FontSize, 8, 96, 84, n =>
        {
            if (view.StyleTarget?.FontSize != n) Live(() => view.SetStyle("size", n.ToString()));
        }));
        var align = Row(); panel.Children.Add(align);
        foreach (var (key, title) in new[] { ("left", T("Align left", "Alinear a la izquierda")), ("center", T("Center", "Centrar")), ("right", T("Align right", "Alinear a la derecha")) })
        {
            var action = ActionItem(align, Glyph("lucide-align-" + key), title, () =>
            {
                Live(() => view.SetStyle("align", key));
                foreach (var button in align.Children.OfType<Button>()) button.Classes.Set("format-active", button.Name == "Align" + key);
            }, "Align" + key);
            action.Width = 70;
            action.Classes.Set("format-active", key == card.Align);
        }
        var vertical = Row(); panel.Children.Add(vertical);
        foreach (var (key, title) in new[] { ("top", T("Align top", "Alinear arriba")), ("middle", T("Center vertically", "Centrar verticalmente")), ("bottom", T("Align bottom", "Alinear abajo")) })
        {
            var action = ActionItem(vertical, Glyph("text" + key), title, () =>
            {
                Live(() => view.SetStyle("verticalAlign", key));
                foreach (var button in vertical.Children.OfType<Button>()) button.Classes.Set("format-active", button.Name == "Align" + key);
            }, "Align" + key);
            action.Width = 70;
            action.Classes.Set("format-active", key == card.VerticalAlign);
        }
    }
}