using Avalonia.Media;
using Avalonia;
using System.Text.Json.Nodes;
namespace Tessera.Canvas;

public sealed partial class BoardView
{
    int movingPoint;
    Edge? SelectedWire
    {
        get
        {
            if (selected.Count != 1 || Selection != null) return null;
            var id = selected.First();
            if (edgeRecords.Length == board.Edges.Length)
            {
                EnsureEdgeById();
                return edgeById.TryGetValue(id, out int ei) ? edgeRecords[ei].Edge : null;
            }
            return board.Edges.FirstOrDefault(e => e.Id == id);
        }
    }
    public string WireMode => Selection?.Style("route") ?? SelectedWire?.Mode ?? "straight";
    public string WireLabel => SelectedWire?.Label ?? "";
    public void LabelWire(string label) => ChangeEdges(e => e["label"] = label);
    public void SetRoute(string mode)
    {
        if (Selection is { IsLine: true }) SetFreePoints([], mode);
        else Points([], mode);
    }
    void SetFreePoints(Point[] controls, string mode)
    {
        if (Selection is not { IsLine: true } c) return;
        var path = Scene.FreeRoute(c, c.Box);
        Point[] points = [c.Global(path[0]), .. controls, c.Global(path[^1])];
        var b = new Rect(new Point(Math.Floor(points.Min(p => p.X)) - 1, Math.Floor(points.Min(p => p.Y)) - 1),
            new Point(Math.Ceiling(points.Max(p => p.X)) + 1, Math.Ceiling(points.Max(p => p.Y)) + 1));
        board.Update(selected, line => line.Change(b, style: ext =>
        {
            ext["route"] = mode;
            ext.Remove("rotation"); ext.Remove("flipX"); ext.Remove("flipY");
            var list = new JsonArray();
            foreach (var pt in points) list.Add(new JsonArray((pt.X - b.X) / b.Width, (pt.Y - b.Y) / b.Height));
            ext["points"] = list;
        }));
    }
    static Point[] FreeControls(Card c) => Scene.Outline(c, c.Box).Skip(1).SkipLast(1).Select(c.Global).ToArray();
    void Points(Point[] points, string mode)
    {
        ChangeEdges(e =>
        {
            var obj = (e[Scene.RouteKey] ??= new JsonObject()).AsObject();
            var arr = new JsonArray();
            foreach (var point in points) arr.Add(new JsonArray(point.X, point.Y));
            obj["mode"] = mode; obj["points"] = arr;
        });
    }
    // A user-triggered search avoids routing work during pointer motion.
    public bool AvoidObstacles()
    {
        if (Selection is { IsLine: true } free)
        {
            var ends = Scene.FreeRoute(free, free.Box);
            return RouteAround(free.Global(ends[0]), free.Global(ends[^1]), free, null);
        }
        if (SelectedWire is not { } e || !index.TryGetValue(e.FromNode, out var a) || !index.TryGetValue(e.ToNode, out var b)) return false;
        var path = Scene.Route(e, a.Box, b.Box, a, b);
        return RouteAround(path[0], path[^1], a, b);
    }
    bool RouteAround(Point start, Point end, Card a, Card? b)
    {
        var blocks = board.Cards.Where(c => c != a && c != b && !c.IsLine && c.Type != "group" && c.Shape != "highlight").Select(c => c.VisualBox.Inflate(14)).ToList();
        if (b != null) { blocks.Add(a.Box.Deflate(1)); blocks.Add(b.Box.Deflate(1)); }
        var range = new Rect(start, end).Normalize().Inflate(1200);
        blocks.RemoveAll(r => !range.Intersects(r));
        if (blocks.Count > 250) return false;
        var xs = blocks.SelectMany(r => new[] { r.Left - 2, r.Right + 2 }).Append(start.X).Append(end.X).Distinct().Order().ToArray();
        var ys = blocks.SelectMany(r => new[] { r.Top - 2, r.Bottom + 2 }).Append(start.Y).Append(end.Y).Distinct().Order().ToArray();
        var todo = new PriorityQueue<Point, double>();
        var cost = new Dictionary<Point, double> { { start, 0 } };
        var previous = new Dictionary<Point, Point>();
        todo.Enqueue(start, 0);
        while (todo.TryDequeue(out var here, out _) && cost.Count < 24000)
        {
            if (here == end)
            {
                var route = new List<Point>();
                while (previous.TryGetValue(here, out var parent))
                {
                    if (previous.TryGetValue(parent, out var before) && before.X != here.X && before.Y != here.Y) route.Add(parent);
                    here = parent;
                }
                route.Reverse();
                if (route.Count > 128) return false;
                if (b == null) { SetFreePoints(route.ToArray(), "elbow"); return true; }
                var arr = new JsonArray();
                foreach (var pt in route) arr.Add(new JsonArray(pt.X, pt.Y));
                ChangeEdges(edge => edge[Scene.RouteKey] = new JsonObject { ["mode"] = "elbow", ["points"] = arr });
                return true;
            }
            int i = Array.BinarySearch(xs, here.X), j = Array.BinarySearch(ys, here.Y);
            void Visit(int x, int y)
            {
                if (x < 0 || y < 0 || x >= xs.Length || y >= ys.Length) return;
                var next = new Point(xs[x], ys[y]);
                var distance = cost[here] + Math.Abs(next.X - here.X) + Math.Abs(next.Y - here.Y);
                if (previous.TryGetValue(here, out var parent) && parent.X != next.X && parent.Y != next.Y) distance += 30;
                if (cost.TryGetValue(next, out var best) && best <= distance) return;
                var segment = new Rect(here, next).Normalize().Inflate(.1);
                if (blocks.Any(r => r.Intersects(segment))) return;
                cost[next] = distance; previous[next] = here;
                todo.Enqueue(next, distance + Math.Abs(next.X - end.X) + Math.Abs(next.Y - end.Y));
            }
            Visit(i - 1, j); Visit(i + 1, j); Visit(i, j - 1); Visit(i, j + 1);
        }
        return false;
    }
    int activePoint = -1;
    string? pointOwner;
    Point[]? pendingKnots;
    bool inserting;
    public int SelectedPoint => pointOwner != null && selected.Count == 1 && selected.Contains(pointOwner) ? activePoint : -1;
    void ChoosePoint(int i)
    {
        activePoint = i;
        pointOwner = i < 0 ? null : selected.Single();
    }

    // Expose generated corners too. Once edited they become explicit segments,
    // otherwise the router would immediately regenerate a removed corner.
    static Point[] Knots(string mode, Point[] path, Point[] controls)
    {
        if (mode == "elbow") return path;
        if (mode == "curve" && controls.Length == 0)
            return [path[0], (path[0] + path[^1]) / 2 + new Point(0, -55), path[^1]];
        return [path[0], .. controls, path[^1]];
    }
    Point[] EditableKnots()
    {
        if (Selection is { IsLine: true } c)
            return Knots(WireMode, Scene.FreeRoute(c, c.Box), Scene.Outline(c, c.Box)[1..^1]).Select(c.Global).ToArray();
        if (SelectedWire is { } e && index.TryGetValue(e.FromNode, out var a) && index.TryGetValue(e.ToNode, out var b))
            return Knots(WireMode, Scene.Route(e, a.Box, b.Box, a, b), e.Controls);
        return [];
    }
    public int PointCount => Math.Max(0, EditableKnots().Length - 2);
    string EditMode => WireMode is "curve" or "spline" ? WireMode : "straight";
    void SaveKnots(Point[] knots, int chosen)
    {
        string mode = knots.Length == 2 ? "straight" : EditMode;
        ChoosePoint(-1);
        if (Selection is { IsLine: true }) SetFreePoints(knots[1..^1], mode);
        else Points(knots[1..^1], mode);
        ChoosePoint(chosen);
        Updated();
    }
    public void AddPoint()
    {
        var k = EditableKnots();
        if (k.Length is < 2 or >= 130) return;
        if (WireMode == "curve" && (Selection is { } c ? FreeControls(c) : Scene.Controls(SelectedWire!)).Length == 0)
        { SaveKnots(k, 0); return; }
        int i = SelectedPoint >= 0 ? SelectedPoint + 1 : k.Length - 2;
        var at = (k[i] + k[i+1]) / 2;
        if (WireMode == "curve") at += new Point(0, -55);
        SaveKnots([.. k[..(i+1)], at, .. k[(i+1)..]], i);
    }
    public void RemovePoint()
    {
        var k = EditableKnots();
        if (k.Length < 3) return;
        int i = SelectedPoint >= 0 ? SelectedPoint + 1 : k.Length - 2;
        SaveKnots([.. k[..i], .. k[(i+1)..]], -1);
    }
    void Nudge(Point delta)
    {
        if (SelectedPoint < 0) { MoveTogether((Vector)delta); return; }
        var k = EditableKnots();
        k[SelectedPoint + 1] += delta;
        SaveKnots(k, SelectedPoint);
    }
    IEnumerable<(int Index, Point At)> Inserts(Point[] k)
    {
        if (k.Length >= 130) yield break;
        var curve = EditMode is "curve" or "spline" ? Scene.Routed(k[0], k[^1], EditMode, k[1..^1]) : null;
        for (int i = 0; i + 1 < k.Length; i++)
        {
            if (((Vector)(k[i+1] - k[i])).Length * Zoom < 48) continue;
            var at = curve == null ? (k[i] + k[i+1]) / 2 :
                curve[(int)Math.Round((curve.Length - 1) * (i + .5) / (k.Length - 1))];
            yield return (i, at);
        }
    }
    bool StartPoint(double radius)
    {
        var k = EditableKnots();
        if (k.Length < 2) return false;
        int closest = -1;
        for (int i = 1; i < k.Length - 1; i++)
        {
            var d = ((Vector)(k[i] - start)).Length * Zoom;
            if (d < radius) { radius = d; closest = i - 1; }
        }
        inserting = closest < 0;
        if (inserting)
        {
            foreach (var (i, at) in Inserts(k))
                if (((Vector)(at - start)).Length * Zoom < radius)
                {
                    closest = i;
                    k = [.. k[..(i+1)], at, .. k[(i+1)..]];
                    break;
                }
        }
        if (closest < 0) return false;
        pendingKnots = k;
        movingPoint = closest;
        ChoosePoint(closest);
        drag = Selection == null ? "point" : "linePoint";
        return true;
    }
    Point[] PreviewKnots()
    {
        var k = (Point[])pendingKnots!.Clone();
        if (((Vector)(last - start)).Length * Zoom > 2) k[movingPoint + 1] += last - start;
        return k;
    }
    void DrawKnots(DrawingContext dc, Point[] k)
    {
        if (tool != Tool.Select || selected.Count != 1) return;
        double u = 1 / Zoom;
        var border = new Pen(accent.Brush, 1.5 * u);
        if (pendingKnots == null)
            foreach (var (_, at) in Inserts(k))
            {
                dc.DrawEllipse(Brushes.White, border, at, 6*u, 6*u);
                dc.DrawLine(border, at - new Point(3*u,0), at + new Point(3*u,0));
                dc.DrawLine(border, at - new Point(0,3*u), at + new Point(0,3*u));
            }
        for (int i = 1; i < k.Length - 1; i++)
        {
            bool chosen = i == SelectedPoint + 1;
            if (chosen) dc.DrawEllipse(Brushes.White, border, k[i], 9*u, 9*u);
            dc.DrawEllipse(chosen ? accent.Brush : Brushes.White, chosen ? null : border, k[i], 6*u, 6*u);
        }
    }
    static double Distance(Point p, Point a, Point b)
    {
        var v = b - a; var w = p - a;
        double t = Math.Clamp((v.X * w.X + v.Y * w.Y) / Math.Max(.000001, v.X * v.X + v.Y * v.Y), 0, 1);
        return ((Vector)(p - (a + v * t))).Length;
    }
}