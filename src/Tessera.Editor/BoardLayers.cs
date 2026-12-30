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
    readonly HashSet<string> foldedLayers = [];
    readonly HashSet<(string, string)> expandedTypes = [];
    readonly Dictionary<(string, string), int> limits = [];
    bool groupTypes;
    string? rangeAnchor;
    readonly List<(string Key, Button Row, Card? Card)> treeRows = [];
    void RestoreRow(string key)
    {
        var row = treeRows.FirstOrDefault(r => r.Key == key).Row;
        if (row == null) return;
        row.Focus();
        row.BringIntoView();
    }
    void DragLayerRow(Button leaf, Card card, BoardView view, Action refresh)
    {
        Point? start = null;
        Button? marker = null;
        bool dragging = false;
        void Clear()
        {
            if (marker != null)
            {
                marker.ClearValue(BorderBrushProperty);
                marker.ClearValue(BorderThicknessProperty);
            }
            marker = null;
        }
        void Track(PointerEventArgs e, bool commit)
        {
            Clear();
            foreach (var row in treeRows)
            {
                var point = e.GetPosition(row.Row);
                if (point.Y < 0 || point.Y >= row.Row.Bounds.Height || point.X < -24 || point.X > row.Row.Bounds.Width + 75) continue;
                var layer = row.Card?.Layer ?? row.Key[6..];
                if (view.IsLocked(layer) || !view.IsVisibleLayer(layer) || row.Card == card) return;
                bool above = point.Y < row.Row.Bounds.Height / 2;
                if (commit)
                {
                    foldedLayers.Remove(layer);
                    groupTypes = false;
                    view.DropRows(card, layer, row.Card, above);
                    refresh();
                    RestoreRow(card.Id);
                    return;
                }
                marker = row.Row;
                marker.BorderBrush = Brushes.DodgerBlue;
                marker.BorderThickness = row.Card == null ? new(2) : new(0, above ? 2 : 0, 0, above ? 0 : 2);
                return;
            }
        }
        leaf.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(leaf).Properties.IsLeftButtonPressed) start = e.GetPosition(this);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        leaf.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (start is not { } p || !e.GetCurrentPoint(leaf).Properties.IsLeftButtonPressed) return;
            if (!dragging && ((Vector)(p - e.GetPosition(this))).Length < 5) return;
            dragging = true;
            Track(e, false);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        leaf.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            start = null;
            if (!dragging) return;
            dragging = false;
            e.Handled = true;
            Track(e, true);
            e.Pointer.Capture(null);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        leaf.PointerCaptureLost += (_, _) => { Clear(); start = null; dragging = false; };
    }

    static void CompactLayerButton(Button button)
    {
        button.Width = button.MinWidth = button.Height = 26;
        button.MinHeight = 0;
        button.Padding = new(3);
        button.CornerRadius = new(5);
        button.VerticalContentAlignment = VerticalAlignment.Center;
        if (button.Content is Control icon) icon.Width = icon.Height = 17;
    }

    void LayerTree(StackPanel panel, Board board, BoardView view, string query, Action refresh)
    {
        var create = Row();
        treeRows.Clear();
        async void Add()
        {
            var title = T("New layer", "Nueva capa");
            var result = await Dialogs.Ask(this, title, T("Create", "Crear"), new Field(T("Layer name", "Nombre de capa")));
            if (result == null) return;
            var name = result[0].Trim();
            if (name.Length == 0 || board.Layers.Append(T("Main", "Principal")).Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                await Dialogs.Warn(this, title, T("Enter a unique layer name.", "Escribe un nombre de capa único."));
                return;
            }
            view.ActiveLayer = name; foldedLayers.Remove(name);
            board.AddLayer(name);
            RestoreRow("layer:" + name);
        }
        ActionItem(create, Glyph("plus"), T("Create layer", "Crear capa"), Add, "BoardNewLayer");
        var group = ActionItem(create, Glyph("lucide-layers-2"), T("Group by type", "Agrupar por tipo"), () => { groupTypes = !groupTypes; refresh(); });
        group.Classes.Set("format-active", groupTypes);
        panel.Children.Add(create);
        var all = board.Cards.Reverse().ToLookup(c => c.Layer);
        var names = board.Layers.Reverse().ToList();
        if (!names.Contains(view.ActiveLayer)) view.ActiveLayer = names[^1];
        bool Match(string value) => value.Contains(query, StringComparison.CurrentCultureIgnoreCase);
        Button Small(Panel target, string key, string title, Action run)
        {
            var b = ActionItem(target, Glyph(key), title, run);
            CompactLayerButton(b);
            return b;
        }

        var selectedLayers = board.Cards.Where(view.IsSelected).Select(c => c.Layer).ToHashSet();
        bool hasObjects = selectedLayers.Count > 0;
        void Shift(bool up)
        {
            if (hasObjects) view.ShiftSelection(up);
            else board.ShiftLayer(view.ActiveLayer, up);
        }
        var up = ActionItem(create, Glyph("raise"), hasObjects ? T("Bring forward", "Adelantar") : T("Raise layer", "Subir capa"), () => Shift(true), "LayerUp");
        var down = ActionItem(create, Glyph("lower"), hasObjects ? T("Send backward", "Atrasar") : T("Lower layer", "Bajar capa"), () => Shift(false), "LayerDown");
        up.IsEnabled = hasObjects || view.ActiveLayer != names[0];
        down.IsEnabled = hasObjects || view.ActiveLayer != names[^1];
        Action? deleteActive = null;
        ActionItem(create, Glyph("lucide-trash-2"), hasObjects ? T("Delete selection", "Eliminar selección") : T("Delete layer", "Eliminar capa"),
            () => { if (hasObjects) view.Delete(); else deleteActive?.Invoke(); }, "DeleteRows").IsEnabled =
            hasObjects || names.Count > 1 && !view.IsLocked(view.ActiveLayer);
        foreach (var button in create.Children.OfType<Button>()) CompactLayerButton(button);
        create.Children.Add(new TextBlock { Text = hasObjects ? view.SelectionCount.ToString() : T("Layer", "Capa"), VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0), Opacity = .7 });
        void SelectRow(Card card, KeyModifiers modifiers)
        {
            var rows = treeRows.Where(r => r.Card != null).Select(r => r.Card!).ToList();
            int from = rows.FindIndex(c => c.Id == rangeAnchor), to = rows.IndexOf(card);
            bool ctrl = modifiers.HasFlag(KeyModifiers.Control);
            if (modifiers.HasFlag(KeyModifiers.Shift) && from >= 0 && to >= 0)
                view.SelectRows(rows.GetRange(Math.Min(from, to), Math.Abs(from - to) + 1));
            else
            {
                rangeAnchor = card.Id;
                view.SelectRows([card], ctrl, !ctrl);
            }
            RestoreRow(card.Id);
        }
        void Navigate(Button row, string key, Card? card, Action activate, Action delete)
        {
            treeRows.Add((key, row, card));
            row.AddHandler(KeyDownEvent, (_, e) =>
            {
                int i = treeRows.FindIndex(r => r.Key == key);
                bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
                bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                e.Handled = true;
                switch (e.Key)
                {
                    case Key.Up:
                    case Key.Down:
                        bool forward = e.Key == Key.Up;
                        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
                        {
                            if (card == null) board.ShiftLayer(key[6..], forward);
                            else { if (!view.IsSelected(card)) view.SelectRows([card]); view.ShiftSelection(forward); }
                            RestoreRow(key); break;
                        }
                        int direction = forward ? -1 : 1;
                        for (int n = i + direction; n >= 0 && n < treeRows.Count; n += direction)
                        {
                            var next = treeRows[n];
                            if (!next.Row.IsEnabled || shift && next.Card == null) continue;
                            if (next.Card != null && !ctrl) SelectRow(next.Card, e.KeyModifiers);
                            else RestoreRow(next.Key);
                            break;
                        }
                        break;
                    case Key.Right when card == null:
                    case Key.Left when card == null:
                        if (e.Key == Key.Right) foldedLayers.Remove(key[6..]); else foldedLayers.Add(key[6..]);
                        refresh(); RestoreRow(key); break;
                    case Key.Space:
                    case Key.Enter:
                        if (card != null) SelectRow(card, e.KeyModifiers); else activate();
                        break;
                    case Key.Delete: delete(); break;
                    case Key.A when ctrl:
                        view.SelectRows(board.Cards.Where(c => Match(c.Layer == "" ? T("Main", "Principal") : c.Layer) || Match(c.Text + " " + c.Shape + " " + c.Symbol + " " + Kind(c))));
                        refresh(); RestoreRow(key); break;
                    case Key.G when ctrl: view.Group(!shift); RestoreRow(key); break;
                    case Key.Z when ctrl: if (shift) board.Redo(); else board.Undo(); RestoreRow(key); break;
                    case Key.Y when ctrl: board.Redo(); RestoreRow(key); break;
                    default: e.Handled = false; break;
                }
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        }
        foreach (var name in names)
        {
            string label = name == "" ? T("Main", "Principal") : name;
            bool open = !foldedLayers.Contains(name) || query.Length > 0;
            bool active = name == view.ActiveLayer, visible = view.IsVisibleLayer(name), locked = view.IsLocked(name);
            var cards = all[name].Where(c => Match(label) || Match(c.Text + " " + c.Shape + " " + c.Symbol + " " + Kind(c))).ToArray();
            if (query.Length > 0 && cards.Length == 0 && !Match(label)) continue;
            var section = new StackPanel { Spacing = 2, Margin = new(0, 7, 0, 1) };
            panel.Children.Add(section);
            var line = Row(); line.Spacing = 0;
            Small(line, open ? "down" : "next", T("Expand or collapse", "Expandir o contraer"), () => { if (!foldedLayers.Add(name)) foldedLayers.Remove(name); refresh(); });
            var title = Row(); title.Spacing = 6;
            var folder = Glyph(active ? "lucide-folder-open" : "lucide-folder");
            folder.Width = folder.Height = 17;
            title.Children.Add(folder);
            title.Children.Add(new TextBlock { Text = label, MaxWidth = 82, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center });
            title.Children.Add(new TextBlock { Text = cards.Length.ToString(), FontSize = 11, Opacity = .65, VerticalAlignment = VerticalAlignment.Center });
            void Activate()
            {
                view.ActiveLayer = name; foldedLayers.Remove(name);
                view.SelectRows([]); refresh(); RestoreRow("layer:" + name);
            }
            var layer = ActionItem(line, title, T("Draw on ", "Dibujar en ") + label, Activate);
            layer.Width = 132; layer.HorizontalContentAlignment = HorizontalAlignment.Left;
            layer.Height = 27; layer.MinHeight = 0; layer.Padding = new(3, 0); layer.VerticalContentAlignment = VerticalAlignment.Center;
            Small(line, visible ? "eye" : "lucide-eye-off", T("Visibility", "Visibilidad"), () => { view.ToggleLayer(name, true); refresh(); });
            Small(line, locked ? "lock" : "lucide-lock-open", T("Lock layer", "Bloquear capa"), () => { view.ToggleLayer(name, false); refresh(); });
            async void RemoveLayer()
            {
                if (names.Count <= 1 || locked) return;
                var destination = name != "" && names.Contains("") ? "" : names.Last(n => n != name);
                var keep = T("Move objects to ", "Mover objetos a ") + (destination == "" ? T("Main", "Principal") : destination);
                var remove = T("Delete objects too", "Eliminar también los objetos");
                var choice = await Dialogs.Ask(this, T("Delete layer · ", "Eliminar capa · ") + label, T("Delete layer", "Eliminar capa"),
                    new Field(T("Objects", "Objetos") + " (" + all[name].Count() + ")", keep, Options: [keep, remove]));
                if (choice == null) return;
                if (active) view.ActiveLayer = destination;
                if (!visible) view.ToggleLayer(name, true);
                foldedLayers.Remove(name);
                board.DeleteLayer(name, choice[0] == remove);
                RestoreRow("layer:" + view.ActiveLayer);
            }
            Navigate(layer, "layer:" + name, null, Activate, RemoveLayer);
            if (active) deleteActive = RemoveLayer;
            if (names.Count > 1)
            {
                var trash = Small(line, "lucide-trash-2", T("Delete layer…", "Eliminar capa…"), RemoveLayer);
                trash.Name = "DeleteLayer" + names.IndexOf(name);
                trash.IsEnabled = !locked;
            }
            section.Children.Add(line);
            if (visible && !locked && hasObjects && (selectedLayers.Count > 1 || !selectedLayers.Contains(name)))
            {
                var move = ActionItem(section, GlyphWith("lower", T("Move selection here", "Mover selección aquí")), T("Move selection to ", "Mover selección a ") + label, () =>
                {
                    view.ActiveLayer = name; foldedLayers.Remove(name); view.AssignLayer(name); RestoreRow("layer:" + name);
                }, "MoveToLayer" + names.IndexOf(name));
                move.Margin = new(25, 0, 0, 0); move.Height = 30;
            }
            if (!open) continue;
            var branch = new StackPanel { Margin = new(9, 0, 0, 0) };
            section.Children.Add(new Border { Child = branch, BorderThickness = new(1, 0, 0, 0), BorderBrush = Brush.Parse("#50808A9C"), Margin = new(14, 0, 0, 2) });
            if (cards.Length == 0) branch.Children.Add(new TextBlock { Text = T("Empty layer", "Capa vacía"), Margin = new(9, 6), Opacity = .6 });
            foreach (var kind in cards.GroupBy(c => groupTypes ? Instrument(c) : ""))
            {
                var key = (name, kind.Key);
                var count = kind.Count();
                bool grouped = count > 1 && groupTypes;
                if (grouped)
                {
                    var expanded = expandedTypes.Contains(key) || query.Length > 0;
                    var text = (kind.Key == "symbol" ? T("Symbols", "Símbolos") : Kind(kind.First())) + "  ·  " + count;
                    var groupRow = Row(); branch.Children.Add(groupRow);
                    var toggle = ActionItem(groupRow, GlyphWith(expanded ? "down" : "next", text), text, () => { if (!expandedTypes.Add(key)) expandedTypes.Remove(key); refresh(); });
                    toggle.Height = 29; toggle.MaxWidth = 160;
                    toggle.Classes.Set("format-active", kind.Any(view.IsSelected));
                    Small(groupRow, "selectGroup", T("Select all in group", "Seleccionar grupo"), () => { view.SelectRows(kind); refresh(); }).IsEnabled = visible && !locked;
                    Small(groupRow, "lucide-trash-2", T("Delete group", "Eliminar grupo"), () => board.Delete(kind.Select(c => c.Id).ToHashSet())).IsEnabled = visible && !locked;
                    if (!expanded) continue;
                }
                int offset = Math.Min(limits.GetValueOrDefault(key), ((count - 1) / 30) * 30);
                int number = offset;
                if (offset > 0) ActionItem(branch, T("Previous", "Anterior"), "‹", () => { limits[key] = offset - 30; refresh(); });
                foreach (var c in kind.Skip(offset).Take(30))
                {

                    number++;
                    var text = c.Text.Split('\n')[0].Trim();
                    if (text.Length == 0) text = Kind(c) + (count > 1 ? " " + number : "");
                    var content = Row(); content.Spacing = 8;
                    var glyphName = c.Symbol ?? (Instrument(c) switch { "ink" => "Ink", "line" => "Line", "highlighter" => "Highlighter", "plain" => "Text", "file" => "image", "class" => "uml", "entity" => "table", "sticky" => "Sticky", "marker" => "marker", "highlight" => "highlight", "link" => "link", _ => Enum.TryParse<Tool>(c.Shape, true, out var mode) ? mode.ToString() : "Rectangle" });
                    var glyph = Glyph(glyphName, view.DisplayOutline(c));
                    glyph.Width = glyph.Height = 16;
                    content.Children.Add(glyph);
                    content.Children.Add(new TextBlock { Text = text, MaxWidth = 163, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                    KeyModifiers keys = KeyModifiers.None;
                    void DeleteRow()
                    {
                        int position = treeRows.FindIndex(row => row.Card == c);
                        if (hasObjects) view.Delete(); else board.Delete(new HashSet<string> { c.Id });
                        if (treeRows.Count > 0) RestoreRow(treeRows[Math.Clamp(position, 0, treeRows.Count - 1)].Key);
                        else view.Focus();
                    }
                    var leaf = ActionItem(branch, content, text, () => SelectRow(c, keys), "LayerRow" + c.Id);
                    leaf.AddHandler(PointerPressedEvent, (_, e) => keys = e.KeyModifiers, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                    DragLayerRow(leaf, c, view, refresh);
                    Navigate(leaf, c.Id, c, () => SelectRow(c, KeyModifiers.None), DeleteRow);
                    leaf.Margin = new(grouped ? 18 : 0, 0, 0, 0); leaf.Height = 27; leaf.MinHeight = 0; leaf.HorizontalAlignment = HorizontalAlignment.Stretch; leaf.HorizontalContentAlignment = HorizontalAlignment.Left;
                    leaf.Classes.Set("format-active", view.IsSelected(c)); leaf.IsEnabled = visible && !locked;
                }
                if (count > offset + 30) ActionItem(branch, T("Next", "Siguiente") + $"  {number} / {count}", "›", () => { limits[key] = offset + 30; refresh(); });
            }
        }
        static string Instrument(Card c) => c.IsLine ? "line" : c.IsHighlighter ? "highlighter" : c.Shape;
        string Kind(Card c) => Instrument(c) switch
        {
            "line" => T("Lines", "Líneas"),
            "highlighter" => T("Highlights", "Resaltados"),
            "frame" => T("Frames", "Marcos"),
            "ink" => T("Ink strokes", "Trazos"),
            "plain" => T("Text", "Texto"),
            "symbol" => SymbolCatalog.Logo(c.Symbol ?? "")?.Title ?? T("Symbols", "Símbolos"),
            "rectangle" => T("Rectangles", "Rectángulos"),
            "ellipse" => T("Ellipses", "Elipses"),
            "diamond" => T("Diamonds", "Rombos"),
            "sticky" => T("Notes", "Notas"),
            "file" => T("Files", "Archivos"),
            "marker" => T("Markers", "Marcadores"),
            "entity" => T("Tables", "Tablas"),
            _ => System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(c.Shape)
        };
    }
}
