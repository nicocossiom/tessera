using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Tessera.Canvas;

namespace Tessera.Editor;

public partial class BoardWindow
{
    // One edit field per active member. Long schemas use the same multiline editor as the canvas.
    static void Members(StackPanel props, BoardView view, Card card)
    {
        bool table = card.Shape == "entity";
        var lines = card.Text.ReplaceLineEndings("\n").Split('\n').ToList();
        if (lines.Count > 40) return;
        void Apply() => view.SetContent(string.Join("\n", lines));
        void RowEditor(int n)
        {
            var row = Row();
            void Edit()
            {
                var value = new TextBox { Text = lines[n], Width = 210 };
                var label = props.Children.IndexOf(row);
                if (label < 0) return;
                props.Children[label] = value;
                bool done = false;
                void Finish(bool commit)
                {
                    if (done) return;
                    done = true;
                    if (commit && !string.IsNullOrWhiteSpace(value.Text) && lines[n] != value.Text)
                    {
                        lines[n] = value.Text;
                        Apply();
                    }
                    else if (props.Children.Contains(value)) props.Children[label] = row;
                }
                value.LostFocus += (_, _) => Finish(true);
                value.KeyDown += (_, e) =>
                {
                    if (e.Key is not (Key.Enter or Key.Escape)) return;
                    e.Handled = true;
                    Finish(e.Key == Key.Enter);
                    view.Focus();
                };
                value.Focus();
                value.SelectAll();
            }
            var caption = new TextBlock
            {
                Text = lines[n],
                MaxWidth = 166,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = n == 0 ? FontWeight.SemiBold : FontWeight.Normal
            };
            var button = ActionItem(row, caption, lines[n], Edit);
            button.Width = 176;
            button.HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            button.Bind(Button.BackgroundProperty, button.GetResourceObservable("Canvas"));
            if (n != 0) ActionItem(row, Glyph("minus"), T("Remove row", "Quitar fila"), () => { lines.RemoveAt(n); Apply(); });
            props.Children.Add(row);
        }
        void Section(string label, string example, int position)
        {
            var section = Row();
            section.Children.Add(new TextBlock
            {
                Text = label,
                Width = 176,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });
            ActionItem(section, Glyph("plus"), T("Add row", "Añadir fila"), () =>
            {
                bool method = example.Contains('(');
                var form = new StackPanel { Spacing = 5 };
                var name = new TextBox { PlaceholderText = T("Name", "Nombre") };
                var type = new TextBox { Text = table ? "TEXT" : method ? "void" : "String", PlaceholderText = T("Type", "Tipo") };
                var args = new TextBox { PlaceholderText = T("Parameters", "Parámetros") };
                var access = new ComboBox { Width = 210, ItemsSource = table ? new[] { "NULL", "NOT NULL", "PRIMARY KEY", "UNIQUE" } : new[] { "+ public", "− private", "# protected", "~ package" }, SelectedIndex = table || method ? 0 : 1 };
                form.Children.Add(name); form.Children.Add(access);
                if (method) form.Children.Add(args);
                form.Children.Add(type);
                var actions = Row(); form.Children.Add(actions);
                ActionItem(actions, GlyphWith("plus", T("Add", "Añadir")), label, () =>
                {
                    if (string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(type.Text)) return;
                    string option = access.SelectedItem!.ToString()!;
                    var entry = table ? $"{name.Text.Trim()} {type.Text.Trim()} {option}" : $"{option[0]} {name.Text.Trim()}{(method ? "(" + args.Text + ")" : "")}: {type.Text.Trim()}";
                    lines.Insert(position, entry); Apply();
                });
                ActionItem(actions, Glyph("close"), T("Cancel", "Cancelar"), () => props.Children.Remove(form));
                props.Children.Insert(props.Children.IndexOf(section) + 1, form);
                name.Focus();
            });
            props.Children.Add(section);
        }
        RowEditor(0);
        int ops = table ? -1 : lines.FindIndex(1, line => line.Contains('('));
        if (ops < 0) ops = lines.Count;
        Section(table ? T("Columns", "Columnas") : T("Attributes", "Atributos"), table ? "field" + lines.Count + " TEXT" : "− field: String", ops);
        for (int i = 1; i < ops; i++) RowEditor(i);
        if (!table)
        {
            Section(T("Operations", "Operaciones"), "+ method(): void", lines.Count);
            for (int i = ops; i < lines.Count; i++) RowEditor(i);
        }

    }
}
