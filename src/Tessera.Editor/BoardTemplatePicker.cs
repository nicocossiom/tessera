using Tessera.Symbols;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Tessera.Canvas;

namespace Tessera.Editor;

public partial class BoardWindow
{
    sealed class EndpointChoice(int index) : AvaloniaObject
    {
        public int Index => index;
        public static readonly StyledProperty<string> CaptionProperty =
            AvaloniaProperty.Register<EndpointChoice, string>(nameof(Caption), "");
        public string Caption { get => GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
        public override string ToString() => Caption;
    }

    async Task EditDiagram(Board board, BoardView view)
    {
        if (view.OpenDiagram() is not { } edit)
        {
            await Dialogs.Warn(this, Title ?? "", T("Show and unlock all layers in this diagram to edit it.", "Muestra y desbloquea todas las capas del diagrama para editarlo."));
            return;
        }
        var xs = edit.Cards.Select(c => c.Box.X).Distinct().Order().ToArray();
        var ys = edit.Cards.Select(c => c.Box.Y).Distinct().Order().ToArray();
        var nodes = edit.Cards.Select(c => (Array.IndexOf(xs,c.Box.X)*2, Array.IndexOf(ys,c.Box.Y)*2,
            c.Shape, c.Text, c.Color ?? "")).ToArray();
        var model = new DiagramTemplate("", "flow", T("Edit diagram","Editar diagrama"),
            T("Changes apply to the objects on the canvas.", "Los cambios se aplican a los objetos del lienzo."), nodes, edit.Links);
        await TemplatePicker(board, view, [model], editing: edit);
    }

    async Task TemplatePicker(Board board, BoardView view, List<DiagramTemplate> presets, DiagramTemplate? initial = null, DiagramEdit? editing = null)
    {
        var host = new ContentControl();
        var dialog = Dialogs.Window(editing == null ? T("Diagram templates", "Plantillas de diagramas") : presets[0].Title, host, Math.Clamp(Bounds.Width - 48, 760, 1060), Math.Clamp(Bounds.Height - 48, 500, 740));
        dialog.MinWidth = 720; dialog.MinHeight = 480;
        Dialogs.Style(this, dialog);
        Action? apply = null;
        host.Content = TemplateEditor(board, view, presets, initial, editing, action => { apply = action; dialog.Close(); }, dialog.Close, null);
        await dialog.ShowDialog(this);
        apply?.Invoke();
    }

    Control TemplateEditor(Board board, BoardView view, List<DiagramTemplate> presets, DiagramTemplate? initial,
        DiagramEdit? editing, Action<Action> commit, Action cancel, Action<Func<bool>>? trackChanges)
    {
        var grid = new Grid { ColumnDefinitions = new("*,376"), RowDefinitions = new("Auto,*,Auto"), Margin = new(22,18,22,18),
            ColumnSpacing = 24, RowSpacing = 18 };
        var drafts = presets.ToDictionary(p => p, p => new DiagramDraft(p, editing));
        var current = initial ?? presets[0];
        DiagramDraft Draft() => drafts[current];
        var previewBoard = new Board();
        var preview = new BoardView(previewBoard) { IsHitTestVisible = false, Focusable = false, ShowGrid = view.ShowGrid, TileGrid = view.TileGrid };
        preview.SetPaper(view.Paper);
        preview.SizeChanged += (_, _) => preview.Fit();
        var paper = new Border { CornerRadius = new(12), ClipToBounds = true, Child = preview };
        var header = new StackPanel { Spacing = 6 };
        var hint = Dialogs.Text(current.Hint); hint.Opacity = .75;
        var choose = new ComboBox { Name = "TemplateChoice",
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((title, _) =>
                new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis }), HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = presets.Select(t => t.Group + "   /   " + t.Title).ToArray(), SelectedIndex = presets.IndexOf(current) };
        if (editing == null && trackChanges == null) header.Children.Add(choose);
        else header.Children.Add(new TextBlock { Text = current.Title, FontWeight = FontWeight.SemiBold, FontSize = 18 });
        header.Children.Add(hint);
        var fields = new StackPanel { Spacing = 10, Margin = new(0,0,16,12) };
        var scroll = new ScrollViewer { Content = fields, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var status = Dialogs.Text(""); status.VerticalAlignment = VerticalAlignment.Center;
        var reset = Dialogs.Button(T("Reset","Restablecer"), () => { drafts[current] = new(current, editing); Edit(); });
        var accept = Dialogs.Button(editing == null ? T("Insert diagram","Insertar diagrama") : T("Apply changes","Aplicar cambios"), () => commit(() =>
        {
            if (editing == null) Draft().Insert(board, view);
            else view.ApplyDiagram(editing, Draft().Preview());
        }), true);
        accept.Name = "InsertTemplate";
        var leave = Dialogs.Button(trackChanges == null ? T("Cancel","Cancelar") : T("Back","Volver"), cancel);
        leave.Name = "TemplateBack";
        var footer = Dialogs.Footer(reset, leave, accept);
        trackChanges?.Invoke(() => drafts.Values.Any(d => d.Modified));
        void Place(Control c, int col, int row, int width = 1, int height = 1)
        {
            Grid.SetColumn(c, col); Grid.SetRow(c, row);
            Grid.SetColumnSpan(c, width); Grid.SetRowSpan(c, height);
            grid.Children.Add(c);
        }
        Place(header,0,0); Place(paper,0,1); Place(scroll,1,0,1,2);
        var bar = new DockPanel();
        DockPanel.SetDock(footer,Dock.Right); bar.Children.Add(footer); bar.Children.Add(status);
        Place(bar,0,2,2);
        void Refresh()
        {
            var draft = Draft();
            var sample = draft.Preview();
            previewBoard.ReplaceFrom(sample);
            preview.Fit();
            status.Text = T($"{draft.Nodes.Count} objects  ·  {draft.Links.Count} connections", $"{draft.Nodes.Count} objetos  ·  {draft.Links.Count} conexiones");
        }
        void Edit()
        {
            var draft = Draft();
            fields.Children.Clear();

            string Display(int n)
            {
                var name = draft.Nodes[n].Name.ReplaceLineEndings("\n").Split('\n')[0].Trim();
                return $"{n+1}   ·   {(name.Length == 0 ? draft.Nodes[n].Shape : name)}";
            }
            var endpoints = Enumerable.Range(0, draft.Nodes.Count).Select(n => new EndpointChoice(n) { Caption = Display(n) }).ToArray();
            hint.Text = current.Hint;
            void Heading(string text)
            {
                fields.Children.Add(new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeight.SemiBold, Margin = new(0,14,0,2) });
            }
            void TemplateChoice(string title, string[] options, int index, Action<int> set)
            {
                var field = new ComboBox { Width = 196, ItemsSource = options, SelectedIndex = index };
                var row = new DockPanel();
                DockPanel.SetDock(field, Dock.Right);
                row.Children.Add(field);
                row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
                fields.Children.Add(row);
                field.SelectionChanged += (_, _) => { if (field.SelectedIndex >= 0) { set(field.SelectedIndex); Refresh(); } };
            }
            Heading(T("Layout","Diseño"));
            if (editing != null)
            {
                var keep = new CheckBox { Content = T("Keep canvas positions and sizes","Conservar posiciones y tamaños"), IsChecked = draft.KeepLayout };
                keep.IsCheckedChanged += (_, _) => { draft.KeepLayout = keep.IsChecked == true; Edit(); };
                fields.Children.Add(keep);
            }
            if (!draft.KeepLayout)
            {
                TemplateChoice(T("Direction","Dirección"), [T("→  Right","→  Derecha"),T("↓  Down","↓  Abajo"),T("←  Left","←  Izquierda"),T("↑  Up","↑  Arriba")],
                    draft.Direction, v => draft.Direction = v);
                TemplateChoice(T("Spacing","Espaciado"), [T("Compact","Compacto"),T("Regular","Normal"),T("Wide","Amplio")], draft.Spacing, v => draft.Spacing = v);
            }
            TemplateChoice(T("Colors","Colores"), [T("Original","Original"),T("Blue","Azul"),T("Green","Verde"),T("Neutral","Neutro")], draft.Palette, v => draft.Palette = v);
            Heading(T("Objects","Objetos"));
            for (int j = 0; j < draft.Nodes.Count; j++)
            {
                int i = j;
                var node = draft.Nodes[i];
                bool structured = node.Shape is "entity" or "class" || node.Name.Contains('\n');
                var line = new DockPanel { HorizontalSpacing = 4 };
                var number = new TextBlock { Text = (i+1).ToString(), Width = 24, VerticalAlignment = VerticalAlignment.Center, Opacity = .7 };
                line.Children.Add(number);
                if (!structured)
                {
                    var shapes = new WrapPanel { Width = 216 };
                    var popup = new Flyout { Content = shapes };
                    string IconFor(string kind) => SymbolCatalog.Path(kind) != null ? kind : kind switch
                    {
                        "rectangle" or "rounded" or "diamond" or "ellipse" or "pill" or "hexagon" => char.ToUpperInvariant(kind[0]) + kind[1..],
                        _ => "moreShapes"
                    };
                    var kind = ActionItem(line, Glyph(IconFor(node.Shape)), T("Change shape", "Cambiar forma"), () => { });
                    kind.Flyout = popup;
                    popup.Opening += (_, _) =>
                    {
                        shapes.Children.Clear();
                        foreach (var (shape, label) in new (string, string)[] {
                            ("rectangle",T("Rectangle","Rectángulo")), ("rounded",T("Rounded","Redondeado")),
                            ("diamond",T("Decision","Decisión")), ("ellipse",T("Ellipse","Elipse")), ("pill",T("Capsule","Cápsula")),
                            ("hexagon",T("Hexagon","Hexágono")), ("user",T("Person","Persona")), ("cloud",T("Cloud","Nube")),
                            ("server",T("Server","Servidor")), ("database",T("Database","Base de datos")), ("queue",T("Queue","Cola")),
                            ("gateway",T("Gateway","Pasarela")), ("network",T("Network","Red")), ("box",T("Component","Componente")),
                            ("cpu","CPU"), ("function",T("Function","Función")), ("container",T("Container","Contenedor")), ("shield",T("Security","Seguridad")) })
                        {
                            var option = ActionItem(shapes, Glyph(IconFor(shape)), label, () =>
                            {
                                draft.Nodes[i] = draft.Nodes[i] with { Shape = shape };
                                kind.Content = Glyph(IconFor(shape));
                                popup.Hide(); Refresh();
                            });
                            option.Classes.Set("format-active", draft.Nodes[i].Shape == shape);
                        }
                    };
                }
                var actions = Row(); DockPanel.SetDock(actions, Dock.Right); line.Children.Add(actions);
                ActionItem(actions, Glyph("plus"), T("Add a connected step","Añadir paso conectado"), () =>
                {
                    draft.AddNode(i); Edit();
                    fields.Children.OfType<DockPanel>().SelectMany(r => r.Children.OfType<TextBox>()).Last(t => t.Name?.StartsWith("TemplateNode") == true).Focus();
                }, "AddStep" + i).IsEnabled = draft.Nodes.Count < 32;
                ActionItem(actions, Glyph("minus"), T("Remove object","Eliminar objeto"), () => { draft.RemoveNode(i); Edit(); }).IsEnabled = draft.Nodes.Count > 1;
                var input = new TextBox { Name = "TemplateNode" + i, Text = node.Name, AcceptsReturn = structured,
                    TextWrapping = TextWrapping.Wrap, MaxHeight = 165, MaxLength = Math.Max(node.Name.Length, structured ? 1600 : 80) };
                input.TextChanged += (_, _) =>
                {
                    if (line.Parent != fields || i >= draft.Nodes.Count || draft.Nodes[i].Name == input.Text) return;
                    draft.Nodes[i] = draft.Nodes[i] with { Name = input.Text ?? "" };
                    endpoints[i].Caption = Display(i);
                    Refresh();
                };
                line.Children.Add(input); fields.Children.Add(line);
            }
            Heading(T("Connections","Conexiones"));
            var labels = new CheckBox { Content = T("Show labels","Mostrar etiquetas"), IsChecked = draft.Labels };
            labels.IsCheckedChanged += (_, _) => { draft.Labels = labels.IsChecked == true; Refresh(); };
            fields.Children.Add(labels);
            var numbers = Enumerable.Range(1, draft.Nodes.Count).ToArray();
            for (int j = 0; j < draft.Links.Count; j++)
            {
                int i = j;
                var edge = draft.Links[i];
                var row = new Grid { ColumnDefinitions = new("Auto,*,Auto"), RowDefinitions = new("Auto,Auto,Auto"),
                    ColumnSpacing = 10, RowSpacing = 7, Margin = new(0,5,0,9) };
                void Put(Control c, int column, int r)
                {
                    Grid.SetRow(c,r); Grid.SetColumn(c,column); row.Children.Add(c);
                }
                ComboBox Endpoint(int selected, string title, int r)
                {
                    Put(new TextBlock { Text = title, Opacity = .75, VerticalAlignment = VerticalAlignment.Center },0,r);
                    var combo = new ComboBox
                    {
                        Name = (r == 0 ? "DiagramFrom" : "DiagramTo") + i,
                        HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        ItemsSource = endpoints, SelectedItem = endpoints[selected],
                        ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<EndpointChoice>((choice, _) =>
                        {
                            var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 196 };
                            text.Bind(TextBlock.TextProperty, choice.GetObservable(EndpointChoice.CaptionProperty));
                            text.Bind(ToolTip.TipProperty, choice.GetObservable(EndpointChoice.CaptionProperty));
                            return text;
                        })
                    };
                    Put(combo,1,r);
                    return combo;
                }
                var from = Endpoint(edge.From,T("From","Desde"),0);
                var to = Endpoint(edge.To,T("To","Hasta"),1);
                void Redirect(ComboBox changed, bool start)
                {
                    int n = (changed.SelectedItem as EndpointChoice)?.Index ?? -1;
                    if (row.Parent != fields || n < 0 || i >= draft.Links.Count) return;
                    var old = draft.Links[i];
                    var next = start ? old with { From = n } : old with { To = n };
                    if (next == old) return;
                    if (next.From == next.To || draft.Links.Any(e => e.From == next.From && e.To == next.To))
                    { changed.SelectedIndex = start ? old.From : old.To; return; }
                    draft.Links[i] = next; Refresh();
                }
                from.SelectionChanged += (_, _) => Redirect(from,true);
                to.SelectionChanged += (_, _) => Redirect(to,false);
                var label = new TextBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = T("Optional","Opcional"), Text = edge.Label, MaxLength = Math.Max(edge.Label?.Length ?? 0, 60) };
                label.TextChanged += (_, _) =>
                {
                    if (row.Parent != fields || i >= draft.Links.Count || (draft.Links[i].Label ?? "") == (label.Text ?? "")) return;
                    draft.Links[i] = draft.Links[i] with { Label = label.Text }; Refresh();
                };
                Put(new TextBlock { Text = T("Label","Etiqueta"), Opacity = .75, VerticalAlignment = VerticalAlignment.Center },0,2);
                Put(label,1,2);
                var reverse = ActionItem(row, Glyph("lucide-arrow-left-right"), T("Reverse connection","Invertir conexión"), () =>
                {
                    var link = draft.Links[i];
                    draft.Links[i] = (link.To, link.From, link.Label);
                    Edit();
                });
                Grid.SetColumn(reverse,2);
                var remove = ActionItem(row, Glyph("lucide-trash-2"), T("Remove connection","Quitar conexión"), () => { draft.RemoveLink(i); Edit(); });
                Grid.SetColumn(remove,2); Grid.SetRow(remove,2);
                fields.Children.Add(row);
            }
            var available = (from x in numbers from y in numbers where x != y &&
                !draft.Links.Any(e => e.From == x-1 && e.To == y-1) select (x,y)).FirstOrDefault();
            if (available != default)
                ActionItem(fields, GlyphWith("plus", T("Add connection","Añadir conexión")), T("Connect two objects","Conectar dos objetos"),
                    () => { draft.AddLink(available.x-1, available.y-1); Edit(); });
            Refresh();
        }
        choose.SelectionChanged += (_, _) =>
        {
            if (choose.SelectedIndex < 0) return;
            current = presets[choose.SelectedIndex]; scroll.Offset = default; Edit();
        };
        Edit();
        return grid;
    }
}
