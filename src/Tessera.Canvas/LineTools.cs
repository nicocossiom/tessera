using Avalonia;
using Avalonia.Media;

namespace Tessera.Canvas;

public sealed partial class BoardView
{
    Card? WireCard => SelectedWire is { } e ? Scene.LineCard(e) : null;
    public Rect LineBounds
    {
        get
        {
            if (SelectedWire is not { } e || !index.TryGetValue(e.FromNode, out var a) ||
                !index.TryGetValue(e.ToNode, out var b)) return SelectedBounds;
            var points = Scene.Route(e, a.Box, b.Box, a, b);
            return new Rect(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y));
        }
    }
    public bool LineStart { get; set; }
    public bool LineEndArrow { get; set; }
    public bool HasWire => SelectedWire != null;
    public bool StartsWithArrow => Selection?.StartArrow ?? SelectedWire?.HasFromArrow == true;
    public bool EndsWithArrow => Selection?.EndArrow ?? SelectedWire?.HasToArrow == true;
    public void SetEnds(bool first, bool last)
    {
        if (Selection is { IsLine: true })
            board.Update(selected, c => c.Change(style: e =>
            {
                e["fromEnd"] = first ? "arrow" : "none";
                e["toEnd"] = last ? "arrow" : "none";
            }));
        else if (HasWire) ChangeEdges(e =>
        {
            e["fromEnd"] = first ? "arrow" : "none";
            e["toEnd"] = last ? "arrow" : "none";
        });
    }

    Card? LineTarget(Point p) => Hit(p) is { Shape: not "ink" } target && target.Id != source ? target : null;

    (string Start, string End) Attachment(Card a, Card b)
    {
        var from = a.Box.Deflate(10 / Zoom).Contains(a.Local(start)) ? b.Box.Center : start;
        var to = b.Box.Deflate(10 / Zoom).Contains(b.Local(last)) ? a.Box.Center : last;
        return (a.SideAt(from), b.SideAt(to));
    }

    public string WireStroke => Scene.EdgeStyle(SelectedWire);
    public int WireWeight => Scene.EdgeWeight(SelectedWire);
    public void StyleWire(string key, string value) => ChangeEdges(edge =>
    {
        if (edge[Scene.StrokeKey] == null) edge[Scene.StrokeKey] = new System.Text.Json.Nodes.JsonObject();
        if (edge[Scene.StrokeKey] is System.Text.Json.Nodes.JsonObject style) style[key] = value;
    });
    void Join(Card a, Card b)
    {
        var sides = Attachment(a, b);
        var edgeData = Board.Edge(a.Id, b.Id, sides.Start, sides.End).CopyData();
        ApplyLinePreset(edgeData);
        var edge = Edge.FromObject(edgeData);
        tool = Tool.Select;
        selected.Clear();
        selected.Add(edge.Id);
        board.Commit(board.Cards.ToArray(), [.. board.Edges, edge]);
    }
    void ApplyLinePreset(System.Text.Json.Nodes.JsonObject edge)
    {
        edge["color"] = DrawingColor;
        edge[Scene.StrokeKey] = new System.Text.Json.Nodes.JsonObject { ["style"] = DrawingStyle, ["weight"] = DrawingWidth };
        edge["fromEnd"] = LineStart ? "arrow" : "none";
        edge["toEnd"] = LineEndArrow ? "arrow" : "none";
    }

    static void DrawEnds(DrawingContext dc, IBrush brush, double width, Point a, Point b, bool first, bool last)
    {
        var pen = new Pen(brush, width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        if (first) Line(dc, pen, Scene.Arrow(b, a));
        if (last) Line(dc, pen, Scene.Arrow(a, b));
    }
}
