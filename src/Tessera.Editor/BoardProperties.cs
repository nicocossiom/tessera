using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Layout;
using Tessera.Canvas;

namespace Tessera.Editor;

public partial class BoardWindow
{
    bool live;
    void Live(Action action) { live = true; try { action(); } finally { live = false; } }
    void Properties(StackPanel props, BoardView view, Card card)
    {
        void Heading(string icon, string title)
        {
            var row = Row(); row.Spacing = 8; row.Children.Add(Glyph(icon));
            row.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            props.Children.Add(row);
        }
        NumericUpDown? radiusField = null;
        if (card.IsLine) LineProperties(props, view, card);
        else
        {
            var actions = Row(); props.Children.Add(actions);
            void ActionIcon(string icon, string title, Action run)
            {
                var btn = ActionItem(actions, Glyph(icon), title, run); btn.Width = 52;
            }
            ActionIcon("lucide-bring-to-front", T("Bring to front", "Traer al frente"), () => view.Layer(true));
            ActionIcon("lucide-send-to-back", T("Send to back", "Enviar al fondo"), () => view.Layer(false));
            ActionIcon("duplicate", T("Duplicate", "Duplicar"), view.Duplicate);
            ActionIcon("lucide-trash-2", T("Delete", "Eliminar"), view.Delete);
            TransformTools(props, view);
            var rect = card.Box;
            var values = new[] { rect.X, rect.Y, rect.Width, rect.Height };
            var grid = new Grid { ColumnDefinitions = new("*,*"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 6 };
            props.Children.Add(grid);
            string[] labels = ["X", "Y", T("W", "An"), T("H", "Al")];
            string[] titles = [T("Position X", "Posición X"), T("Position Y", "Posición Y"), T("Width", "Ancho"), T("Height", "Alto")];
            for (int i = 0; i < 4; i++)
            {
                int k = i;
                var field = Number("BoardDimension" + k, (int)values[k], k >= 2 ? 1 : -10000000, 10000000, 105, n =>
                {
                    if (view.Selection?.Id != card.Id || n == values[k]) return;
                    values[k] = n;
                    Live(() => view.SetBounds(new Rect(values[0], values[1], values[2], values[3])));
                    if (radiusField != null && view.Selection is { } updated)
                    {
                        radiusField.Maximum = updated.MaxRadius;
                        radiusField.Value = updated.CornerRadius;
                    }
                }, labels[k]);
                Avalonia.Automation.AutomationProperties.SetName(field, titles[k]);
                ToolTip.SetTip(field, titles[k]);
                Grid.SetColumn(field, k % 2);
                Grid.SetRow(field, k / 2);
                grid.Children.Add(field);
            }
        }
        if (card.Shape == "marker" && int.TryParse(card.Text, out var step) && step < 100000)
            ActionItem(props, GlyphWith("marker", T($"Continue at {step + 1}", $"Seguir desde {step + 1}")), "M", () => view.ContinueNumbers(step + 1));
        if (card.Shape is "class" or "entity" && card.Text.Count(c => c == '\n') < 40) Members(props, view, card);
        else if (card.IsFrame)
        {
            Heading("Frame", T("Frame title", "Título del marco"));
            var title = new TextBox { Text = card.Text, Name = "BoardContent" };
            title.TextChanged += (_, _) =>
            {
                if (view.StyleTarget is { } c && c.Id == card.Id && c.Text != (title.Text ?? ""))
                    Live(() => view.SetContent(title.Text ?? ""));
            };
            props.Children.Add(title);
        }
        else if (card.IsLine || card.Type == "text" && card.Shape is not ("ink" or "symbol"))
        {
            Heading("Text", T("Content", "Contenido"));
            var box = new TextBox { Text = card.Text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 58, MaxHeight = 152, Name = "BoardContent" };
            props.Children.Add(box);
            box.TextChanged += (_, _) => { if (view.StyleTarget is { } c && c.Id == card.Id && c.Text != (box.Text ?? "")) Live(() => view.SetContent(box.Text ?? "")); };
            var format = Row(); props.Children.Add(format);
            Button Format(string title, string mark, string tip)
            {
                var button = ActionItem(format, title, tip, () =>
                {
                    var s = box.Text ?? "";
                    var lo = Math.Min(box.SelectionStart, box.SelectionEnd); var hi = Math.Max(box.SelectionStart, box.SelectionEnd);
                    if (lo == hi) { lo = 0; hi = s.Length; }
                    var part = s[lo..hi];
                    var result =
                        part.Length >= mark.Length * 2 && part.StartsWith(mark) && part.EndsWith(mark) ? part[mark.Length..^mark.Length] : mark + part + mark;
                    box.Text = s[..lo] + result + s[hi..]; box.Focus(); box.SelectionStart = lo; box.SelectionEnd = lo + result.Length;
                }); button.Focusable = false; button.Width = 41; return button;
            }
            Format("B", "**", T("Bold", "Negrita")).FontWeight = FontWeight.Bold;
            Format("I", "~", T("Italic", "Cursiva")).FontStyle = FontStyle.Italic;
            Format("U̲", "__", T("Underline", "Subrayado"));
            ListMenu(format, box);
            Typography(props, view, card);
        }
        if (card.Symbol != null) SymbolSettings(props, view, card);
        if (card.Shape is "class" or "entity" or "marker") AppearanceButton(props, view, false, false, channel: "textColor");
        if (!card.IsLine && card.Shape is not ("plain" or "symbol"))
        {
            Heading("Ink", T("Appearance", "Aspecto"));
            if (CanFill(card)) AppearanceButton(props, view, false, false);
            AppearanceButton(props, view, true, false);
            if (card.SupportsRadius && view.Selection != null)
            {
                var radius = Row();
                radius.Children.Add(new TextBlock { Text = T("Corner radius", "Radio de esquina"), Width = 122, VerticalAlignment = VerticalAlignment.Center });
                radiusField = Number("BoardRadius", card.CornerRadius, 0, card.MaxRadius, 88, n =>
                {
                    if (view.Selection is { } current && current.Id == card.Id && current.CornerRadius != n)
                        Live(() => view.SetStyle("radius", Math.Min(n, current.MaxRadius).ToString()));
                });
                Avalonia.Automation.AutomationProperties.SetName(radiusField, T("Corner radius", "Radio de esquina"));
                radius.Children.Add(radiusField);
                props.Children.Add(radius);
            }
        }
    }
    static Control GlyphWith(string icon, string text)
    {
        var row = Row(); row.Spacing = 8; row.Children.Add(Glyph(icon)); row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }); return row;
    }
}