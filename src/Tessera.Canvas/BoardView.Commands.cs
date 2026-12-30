using Tessera.Symbols;
using Avalonia;
using System.Text.Json.Nodes;

namespace Tessera.Canvas;

public sealed partial class BoardView
{
    bool CanStyle { get { EnsureSelectionCache(); return cachedCanStyle; } }
    public IEnumerable<Uri> SelectedLinks => selected.Select(id => index.GetValueOrDefault(id)?.WebLink).OfType<Uri>().Distinct();
    public bool IsSelected(Card card) => selected.Contains(card.Id);
    bool AttachMovedSymbol(Point at)
    {
        if (Selection is not { Shape: "symbol", Symbol: { } id, Group: null } logo) return false;
        var target = Visible(new Rect(at, new Size(1, 1))).Reverse().FirstOrDefault(c => c != logo && Available(c) && c.Box.Contains(c.Local(at)));
        if (target is not { Type: "text", Symbol: null } || target.Shape is "plain" or "ink" or "class" or "entity" or "marker" or "symbol") return false;
        // A connected or externally annotated object must retain its identity.
        if (board.Edges.Any(e => e.FromNode == logo.Id || e.ToNode == logo.Id)
            || logo.CopyData().Any(p => p.Key is not ("id" or "type" or "x" or "y" or "width" or "height" or "color" or "text" or Card.Extension))
            || logo.CopyData()[Card.Extension]!.AsObject().Any(p => p.Key is not ("shape" or "symbol" or "version" or "layer" or "symbolColor" or "symbolWeight"))) return false;
        var attached = target.Change(style: x =>
        {
            x["symbol"] = id;
            x["symbolColor"] = logo.SymbolColor;
            x["symbolWeight"] = (int)Math.Round(logo.SymbolWeight * 10);
        });
        selected.Clear(); selected.Add(target.Id);
        board.Commit(board.Cards.Where(c => c != logo).Select(c => c == target ? attached : c).ToArray(), board.Edges);
        return true;
    }
    public void PlaceSymbol(string id, string title, Point at, bool standalone, bool attach)
    {
        if (SymbolCatalog.Path(id) == null) return;
        Tool = Tool.Select;
        if (attach && Hit(at) is { } target && target.Type == "text" && target.Shape is not ("ink" or "plain" or "symbol" or "class" or "entity" or "marker"))
        {
            Select(target, false);
            if (!CanStyle) return;
            board.Update(new HashSet<string> { target.Id }, c => c.Change(style: x => { x["symbol"] = id; x.Remove("symbolColor"); x.Remove("symbolWeight"); }));
            Updated();
            return;
        }
        var size = standalone ? new Size(76, 76) : new Size(172, 100);
        var box = new Rect(at - new Point(size.Width / 2, size.Height / 2), size);
        Insert(Card.Create(box, title, standalone ? "symbol" : "rounded", "5").Change(style: x => x["symbol"] = id));
    }
    public void DropRows(Card source, string layer, Card? target, bool above)
    {
        if (!Available(source) || IsLocked(layer) || !IsVisibleLayer(layer) || !board.Layers.Contains(layer)) return;
        if (!IsSelected(source)) SelectRows([source]);
        if (!CanStyle || target != null && (IsSelected(target) || target.Layer != layer)) return;
        var moved = board.Cards.Where(IsSelected).Select(c => c.Layer == layer ? c :
            c.Change(style: e => { if (layer.Length == 0) e.Remove("layer"); else e["layer"] = layer; })).ToArray();
        var rest = board.Cards.Where(c => !IsSelected(c)).ToList();
        var at = target == null ? rest.FindLastIndex(c => c.Layer == layer) + 1 : rest.IndexOf(target) + (above ? 1 : 0);
        rest.InsertRange(Math.Max(0, at), moved);
        ActiveLayer = layer;
        board.Commit(rest.ToArray(), board.Edges);
    }

    sealed class StyleGroupComparer : IEqualityComparer<(JsonObject? Style, string Shape)>
    {
        public static readonly StyleGroupComparer Instance = new();
        public bool Equals((JsonObject? Style, string Shape) x, (JsonObject? Style, string Shape) y) =>
            ReferenceEquals(x.Style, y.Style) && x.Shape == y.Shape;
        public int GetHashCode((JsonObject? Style, string Shape) obj) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Style), obj.Shape);
    }

    sealed class OutlineStyleComparer : IEqualityComparer<(JsonObject? Style, string Shape, string Fill)>
    {
        public static readonly OutlineStyleComparer Instance = new();
        public bool Equals((JsonObject? Style, string Shape, string Fill) x, (JsonObject? Style, string Shape, string Fill) y) =>
            ReferenceEquals(x.Style, y.Style) && x.Shape == y.Shape && x.Fill == y.Fill;
        public int GetHashCode((JsonObject? Style, string Shape, string Fill) obj) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Style), obj.Shape, obj.Fill);
    }

    public void SetStyle(string key, string value)
    {
        if (!CanStyle) return;
        if (HasWire) { StyleWire(key == "dash" ? "style" : key, value); return; }
        // For bulk visual style updates on cards without opaque top-level JSON, share one immutable
        // style JsonObject per distinct (existing style reference, shape) so repeated bulk edits stay compact.
        if (selected.Count > 1 && key is "weight" or "fill" or "fillOpacity" or "textColor" or "font" or "size" or "align" or "verticalAlign" or "radius" or "symbolColor" or "symbolSize" or "symbolWeight" or "placement" or "head" or "headSize" or "jump" or "fromEnd" or "toEnd" or "url" or "dash")
        {
            Dictionary<(JsonObject?, string), JsonObject>? shared = null;
            board.Update(selected, c =>
            {
                if (!c.CanShareStyle || (key == "dash" && c.Shape == "ink")) return c.Change(style: x => x[key] = value);
                shared ??= new(StyleGroupComparer.Instance);
                var groupKey = (c.StyleObject, c.Shape);
                if (!shared.TryGetValue(groupKey, out var ext))
                {
                    ext = c.CloneStyle();
                    ext[key] = value;
                    _ = ext.Count; // Materialize internal dictionary before sharing.
                    shared[groupKey] = ext;
                }
                return c.WithSharedStyle(ext);
            });
            return;
        }
        board.Update(selected, c => c.Change(style: x => x[key] = value));
    }
    int? opacityPreview;
    public void PreviewOpacity(int? value)
    {
        opacityPreview = value;
        InvalidateVisual();
    }
    public Card? StyleTarget { get { EnsureSelectionCache(); return Selection ?? WireCard ?? cachedFirstCard; } }
    public void SetOutline(string color)
    {
        if (!CanStyle) return;
        if (HasWire || StyleTarget == null) { SetColor(color); return; }
        if (selected.Count > 1)
        {
            Dictionary<(JsonObject?, string, string), JsonObject>? shared = null;
            board.Update(selected, c =>
            {
                var fill = DisplayFill(c);
                if (!c.CanShareStyle) return c.Change(color: color, style: x => x["fill"] = fill);
                shared ??= new(OutlineStyleComparer.Instance);
                var groupKey = (c.StyleObject, c.Shape, fill);
                if (!shared.TryGetValue(groupKey, out var ext))
                {
                    ext = c.CloneStyle();
                    ext["fill"] = fill;
                    _ = ext.Count;
                    shared[groupKey] = ext;
                }
                return c.WithSharedStyle(ext, color, setColor: true);
            });
            return;
        }
        board.Update(selected, c => c.Change(color: color, style: x => x["fill"] = DisplayFill(c)));
    }
    public string ExportSvg(bool selection) => (selection ? SelectionBoard() : board).Svg(ResolvePng);
    public Board SelectionBoard()
    {
        var subset = new Board();
        var ids = HasWire ? new HashSet<string>() : selected;
        if (SelectedWire is { } e)
        {
            ids.Add(e.FromNode); ids.Add(e.ToNode);
        }
        if (ids.Count == board.Cards.Count && board.Cards.All(c => ids.Contains(c.Id)))
            subset.Commit((Card[])board.Cards, board.Edges);
        else subset.Commit(board.Cards.Where(c => ids.Contains(c.Id)).ToArray(), board.Edges.Where(edge => ids.Contains(edge.FromNode) && ids.Contains(edge.ToNode)).ToArray());
        return subset;
    }
    public IReadOnlyList<string> CustomColors => board.CustomColors;
    public void RememberColor(string hex) => board.RememberColor(hex);
    public void Duplicate() => Duplicate(new Vector(28, 28));
    void Duplicate(Vector delta) => InsertCopy(board, delta, true);

    public void Paste(Board source) => Paste(source, null);
    public void Paste(Board source, IReadOnlyDictionary<string, string>? images)
    {
        var cards = source.Cards;
        if (cards.Count == 0) return;
        var bounds = cards[0].VisualBox;
        for (int i = 1; i < cards.Count; i++) bounds = bounds.Union(cards[i].VisualBox);
        var delta = (Vector)(World(ViewCenter) - bounds.Center);
        // Keep a centered copy visible instead of covering its original exactly.
        if (delta.Length * Zoom < 1 && index.ContainsKey(cards[0].Id)) delta = new Vector(24, 24) / Zoom;
        InsertCopy(source, delta, false, images);
    }

    void InsertCopy(Board source, Vector delta, bool selectionOnly, IReadOnlyDictionary<string, string>? images = null)
    {
        Finish();
        var srcCards = source.Cards;
        int cap = selectionOnly ? Math.Min(selected.Count, srcCards.Count) : srcCards.Count;
        var ids = new Dictionary<string, string>(cap);
        Dictionary<string, string>? groups = null;
        Dictionary<string, string>? diagrams = null;
        var copies = new List<Card>(cap);
        for (int i = 0; i < srcCards.Count; i++)
        {
            var c = srcCards[i];
            if (selectionOnly && (!selected.Contains(c.Id) || !Available(c))) continue;
            var newId = Guid.NewGuid().ToString("N");
            ids[c.Id] = newId;
            var moved = c.Relocate(c.Box.Translate(delta), newId);
            if (c.Type == "file" && images != null && images.TryGetValue(c.Text, out var path)) moved = moved.Change(text: path);
            if (c.Group == null && c.Style(DiagramEdit.Key) == null)
            {
                copies.Add(moved);
                continue;
            }
            var data = moved.CopyData();
            if (c.Group is string g)
            {
                groups ??= [];
                if (!groups.TryGetValue(g, out var key)) groups[g] = key = Guid.NewGuid().ToString("N");
                data[Card.Extension]!["group"] = key;
            }
            if (c.Style(DiagramEdit.Key) is string instance)
            {
                diagrams ??= [];
                if (!diagrams.TryGetValue(instance, out var copyId)) diagrams[instance] = copyId = Guid.NewGuid().ToString("N");
                data[Card.Extension]![DiagramEdit.Key] = copyId;
            }
            copies.Add(new Card(data));
        }
        if (copies.Count == 0) return;
        Edge[] nextEdges = board.Edges;
        if (source.Edges.Length > 0)
        {
            var srcEdges = source.Edges;
            var edges = new List<Edge>(Math.Min(srcEdges.Length, ids.Count * 2));
            for (int i = 0; i < srcEdges.Length; i++)
            {
                var edge = srcEdges[i];
                if (!ids.TryGetValue(edge.FromNode, out var from) || !ids.TryGetValue(edge.ToNode, out var to)) continue;
                edges.Add(edge.Relocate(Guid.NewGuid().ToString("N"), from, to, delta));
            }
            if (edges.Count > 0) nextEdges = [.. board.Edges, .. edges];
        }
        selected.Clear();
        selected.EnsureCapacity(ids.Count);
        foreach (var id in ids.Values) selected.Add(id);
        SelectionChanged();
        board.Commit([.. board.Cards, .. copies], nextEdges);
    }

    public void SetContent(string text)
    {
        if (HasWire) { LabelWire(text); return; }
        if (Selection is not { } card || card.Type != "text" && !card.IsFrame || card.Shape == "ink" && !card.IsLine) return;
        board.Update(selected, c => WithContent(c, text));
    }

    static Card WithContent(Card c, string text)
    {
        if (c.Shape is not ("entity" or "class"))
        {
            var next = c.Change(text: text);
            if (c.Type != "text" || c.Shape is "marker" or "ink" || text.Length == 0) return next;
            var count = Scene.Lines(next, new Rect(0, 0, c.Box.Width, 12000)).Count();
            double icon = next.Symbol != null && next.Placement is "top" or "bottom" ? Scene.SymbolBox(next, next.Box).Height + 12 : 0;
            var height = count * (c.FontSize + 5) + 8 + icon;
            if (height <= c.Box.Height || count == 1) return next;
            return next.Change(new Rect(c.Box.X, c.Box.Y, c.Box.Width, height));
        }
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var size = new Size(Math.Max(c.Box.Width, lines.Max(row => row.Length) * 9 + 32),
            Math.Max(c.Box.Height, 52 + (lines.Length - 1) * 22));
        return c.Change(new Rect(c.Box.Position, size), text);
    }

    static readonly string[] sides = ["left", "right", "top", "bottom"];
    string? Handle(Point p, double radius = 9)
    {
        if (Selection is not { } c || tool != Tool.Select || c.Shape == "ink" || Editing) return null;
        return sides.FirstOrDefault(side => ((Vector)(c.Port(side) - p)).Length * Zoom <= radius);
    }

    public event Action<Point, Action<string, string?>>? ChooseDestination;
    void Extend(Card from, string side, Point at, bool line = false)
    {
        var size = from.Box.Size;
        if (((Vector)(start - at)).Length * Zoom < 8)
        {
            var dx = size.Width + 90;
            var dy = size.Height + 70;
            at = from.Global(from.Box.Center + (side switch
            {
                "left" => new Point(-dx, 0),
                "right" => new Point(dx, 0),
                "top" => new Point(0, -dy),
                _ => new Point(0, dy)
            }));
        }
        var edgeData = Board.Edge(from.Id, "", side).CopyData();
        if (line) ApplyLinePreset(edgeData);
        var used = false;
        void Create(string kind, string? title)
        {
            if (used || !index.TryGetValue(from.Id, out var current) || current != from || !Available(current)) return;
            used = true;
            bool icon = title != null;
            var dimensions = icon ? new Size(76, 76) : new Size(Math.Clamp(size.Width, 128, 260), Math.Clamp(size.Height, 80, 180));
            var box = new Rect(at - new Point(dimensions.Width / 2, dimensions.Height / 2), dimensions);
            var next = Card.Create(box, title ?? "", icon ? "symbol" : kind, from.Color).Change(style: ext =>
            {
                if (icon) ext["symbol"] = kind;
                if (from.Style(DiagramEdit.Key) is string instance) ext[DiagramEdit.Key] = instance;
                if (from.Layer != "") ext["layer"] = from.Layer;
            });
            edgeData["toNode"] = next.Id;
            edgeData["toSide"] = next.SideAt(from.Port(side));
            board.Commit([.. board.Cards, next], [.. board.Edges, Edge.FromObject(edgeData)]);
            tool = Tool.Select;
            Select(next, false);
            var center = Screen(next.Box.Center);
            if (center.X < 100 || center.X > Bounds.Width - 100 || center.Y < 90 || center.Y > Bounds.Height - 110)
                Locate(next);
            Updated();
            if (!icon) EditCard(next);
        }
        if (ChooseDestination != null) ChooseDestination(Screen(at), Create);
        else Create(from.Type == "text" && from.Shape is not ("ink" or "entity" or "class" or "symbol") ? from.Shape : "rounded", null);
    }
}
