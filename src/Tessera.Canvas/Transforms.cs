using Avalonia;
using System.Text.Json.Nodes;

namespace Tessera.Canvas;

public sealed partial class BoardView
{
    bool selectedCacheValid;
    int selectedCacheCount;
    int selectedCacheSpatialVersion;
    Rect cachedSelectedBounds;
    bool cachedCanStyle;
    bool cachedCanUngroup;
    bool cachedCanGroup;
    Card? cachedFirstCard;
    void SelectionChanged() => selectedCacheValid = false;
    void EnsureSelectionCache()
    {
        if (selectedCacheValid && selectedCacheCount == selected.Count && selectedCacheSpatialVersion == spatialVersion) return;
        selectedCacheValid = true;
        selectedCacheCount = selected.Count;
        selectedCacheSpatialVersion = spatialVersion;
        bool hasBounds = false;
        Rect bounds = default;
        bool canStyle = true;
        bool canUngroup = false;
        bool canGroup = false;
        Card? first = null;
        foreach (var id in selected)
        {
            if (!index.TryGetValue(id, out var c)) continue;
            if (first == null) first = c;
            else if (!canGroup && (first.Group == null || first.Group != c.Group)) canGroup = true;
            if (!canUngroup && c.Group != null) canUngroup = true;
            bounds = hasBounds ? bounds.Union(c.VisualBox) : c.VisualBox;
            hasBounds = true;
            if (canStyle && c.UnsupportedStyle) canStyle = false;
        }
        cachedSelectedBounds = bounds;
        cachedCanStyle = canStyle;
        cachedCanUngroup = canUngroup;
        cachedCanGroup = canStyle && selected.Count >= 2 && canGroup;
        cachedFirstCard = first;
    }
    public Rect SelectedBounds { get { EnsureSelectionCache(); return cachedSelectedBounds; } }
    Point pivot;
    int baseAngle, turn;
    Matrix turnMatrix;
    Point TopGrip(Rect box) => new(box.Center.X, box.Top - 28 / Zoom);
    Point RotationGrip(Card card) => card.Global(new Point(card.Box.Center.X, card.FlipY ? card.Box.Bottom + 28 / Zoom : card.Box.Top - 28 / Zoom));
    bool OnRotationGrip(Point at, double radius = 11)
    {
        if (tool != Tool.Select || selected.Count == 0 || HasWire || StyleTarget == null) return false;
        var grip = Selection is { } c ? RotationGrip(c) : TopGrip(SelectedBounds);
        return ((Vector)(grip - at)).Length * Zoom <= radius && CanStyle;
    }
    void UpdateTurn(Avalonia.Input.KeyModifiers modifiers)
    {
        if (last == start) { turn = 0; turnMatrix = Matrix.Identity; return; }
        var a = start - pivot;
        var b = last - pivot;
        if (((Vector)b).Length * Zoom < 3) return;
        var angle = baseAngle + (Math.Atan2(b.Y, b.X) - Math.Atan2(a.Y, a.X)) * 180 / Math.PI;
        if (!modifiers.HasFlag(Avalonia.Input.KeyModifiers.Alt))
        {
            var nearest = Math.Round(angle / 45) * 45;
            if (modifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift)) angle = Math.Round(angle / 15) * 15;
            else if (Math.Abs(angle - nearest) <= 3) angle = nearest;
        }
        turn = (int)Math.Round(angle) - baseAngle;
        turnMatrix = Matrix.CreateTranslation(-pivot.X, -pivot.Y) * Matrix.CreateRotation(turn * Math.PI / 180) * Matrix.CreateTranslation(pivot.X, pivot.Y);
    }
    int RotationDelta(Card card) => drag == "rotate" && selected.Contains(card.Id) ? turn : 0;
    public bool CanUngroup { get { EnsureSelectionCache(); return cachedCanUngroup; } }
    public bool CanGroup { get { EnsureSelectionCache(); return cachedCanGroup; } }
    public void Rotate(int degrees) => TransformCards(degrees, false, false);
    public void Mirror(bool horizontal) => TransformCards(0, horizontal, !horizontal);

    void TransformCards(int degrees, bool horizontal, bool vertical)
    {
        Finish();
        if (!CanStyle || !(horizontal || vertical) && degrees % 360 == 0) return;
        var items = board.Cards.Where(c => selected.Contains(c.Id) && Available(c)).ToArray();
        if (items.Length == 0) return;
        var pivot = items.Select(c => c.VisualBox).Aggregate((a, b) => a.Union(b)).Center;
        var matrix = Matrix.CreateTranslation(-pivot.X, -pivot.Y) *
            Matrix.CreateScale(horizontal ? -1 : 1, vertical ? -1 : 1) * Matrix.CreateRotation(degrees * Math.PI / 180) *
            Matrix.CreateTranslation(pivot.X, pivot.Y);
        var ids = items.Select(c => c.Id).ToHashSet();
        var cards = board.Cards.Select(c =>
        {
            if (!ids.Contains(c.Id)) return c;
            var center = matrix.Transform(c.Box.Center);
            int angle = (((horizontal || vertical) ? -c.Rotation : c.Rotation) + degrees) % 360;
            return c.Change(c.Box.Translate((Vector)(center - c.Box.Center)), style: x =>
            {
                if (angle == 0) x.Remove("rotation"); else x["rotation"] = (angle + 360) % 360;
                if (horizontal ^ c.FlipX) x["flipX"] = "1"; else x.Remove("flipX");
                if (vertical ^ c.FlipY) x["flipY"] = "1"; else x.Remove("flipY");
            });
        }).ToArray();
        board.Commit(cards, TransformEdges(ids, matrix));
    }
    void MoveTogether(Vector delta)
    {
        if (selected.Count < 2) { board.Move(selected, delta); return; }
        var cards = board.Cards.Select(c => selected.Contains(c.Id) ? c.Change(c.Box.Translate(delta)) : c).ToArray();
        board.Commit(cards, TransformEdges(selected, Matrix.CreateTranslation(delta.X, delta.Y)));
    }
    Edge[] TransformEdges(HashSet<string> ids, Matrix matrix, Dictionary<string, Vector>? moves = null, Board? source = null)
    {
        source ??= board;
        var edges = source.Edges;
        for (int i = 0; i < edges.Length; i++)
        {
            var edge = edges[i];
            if (!edge.HasRouteKey || edge.Controls.Length == 0) continue;
            if (!ids.Contains(edge.FromNode) || !ids.Contains(edge.ToNode)) continue;
            if (moves != null)
            {
                if (!moves.TryGetValue(edge.FromNode, out var move) || !moves.TryGetValue(edge.ToNode, out var end) || move != end) continue;
                matrix = Matrix.CreateTranslation(move.X, move.Y);
            }
            if (ReferenceEquals(edges, source.Edges)) edges = (Edge[])edges.Clone();
            edges[i] = edge.TransformControls(matrix);
        }
        return edges;
    }
    public void AlignObjects(string axis)
    {
        var units = board.Cards.Where(c => selected.Contains(c.Id) && Available(c))
            .GroupBy(c => (c.Group != null, c.Group ?? c.Id))
            .Select(g => (Cards: g.ToArray(), Bounds: g.Select(c => c.VisualBox).Aggregate((a, b) => a.Union(b)))).ToArray();
        if (units.Length < 2) return;
        var bounds = units.Select(g => g.Bounds).Aggregate((a, b) => a.Union(b));
        bool horizontal = axis == "spaceX";
        bool distribute = horizontal || axis == "spaceY";
        double cursor = 0, gap = 0;
        if (distribute)
        {
            if (units.Length < 3) return;
            units = units.OrderBy(u => horizontal ? u.Bounds.Center.X : u.Bounds.Center.Y).ToArray();
            cursor = horizontal ? bounds.Left : bounds.Top;
            gap = ((horizontal ? bounds.Width : bounds.Height) - units.Sum(u => horizontal ? u.Bounds.Width : u.Bounds.Height)) / (units.Length - 1);
        }
        var moves = new Dictionary<string, Vector>();
        foreach (var unit in units)
        {
            var r = unit.Bounds;
            Vector delta = axis switch
            {
                "left" => new(bounds.Left - r.Left, 0),
                "center" => new(bounds.Center.X - r.Center.X, 0),
                "right" => new(bounds.Right - r.Right, 0),
                "top" => new(0, bounds.Top - r.Top),
                "middle" => new(0, bounds.Center.Y - r.Center.Y),
                "bottom" => new(0, bounds.Bottom - r.Bottom),
                "spaceX" => new(cursor - r.Left, 0),
                "spaceY" => new(0, cursor - r.Top),
                _ => default
            };
            foreach (var c in unit.Cards) moves[c.Id] = delta;
            cursor += (horizontal ? r.Width : r.Height) + gap;
        }
        var aligned = board.Cards.Select(c => moves.TryGetValue(c.Id, out var move) ? c.Change(c.Box.Translate(move)) : c).ToArray();
        var edges = TransformEdges(selected, Matrix.Identity, moves);
        board.Commit(aligned, edges);
    }
}
