using Avalonia;
using Avalonia.Media;
using System.Text.Json.Nodes;
using System.Runtime.CompilerServices;

namespace Tessera.Core;

internal static partial class Scene
{
    internal static Card LineCard(Edge edge) => edge.GetLineCard();

    internal static Point[] FreeRoute(Card c, Rect box)
    {
        var pts = Outline(c, box);
        if (pts.Length < 2) return [box.TopLeft, box.BottomRight];
        return Routed(pts[0], pts[^1], c.Style("route") ?? "straight", pts[1..^1]);
    }
    internal static Point[] Head(Point previous, Point tip, string type, double size)
    {
        var direction = (previous - tip) / Math.Max(.001, ((Vector)(previous - tip)).Length);
        var d = direction * size;
        var n = new Point(-d.Y, d.X) * .5;
        return type switch
        {
            "diamond" => [tip, tip + d * .55 + n, tip + d * 1.1, tip + d * .55 - n],
            "circle" => CircleHead(tip, d, n),
            "bar" => [tip + n, tip - n],
            _ => [tip + d + n, tip, tip + d - n]
        };
    }
    internal static bool ClosedHead(string type) => type is "triangle" or "diamond" or "circle";
    static Point[] CircleHead(Point tip, Point d, Point n)
    {
        var pts = new Point[24];
        for (int i = 0; i < 24; i++)
        {
            double angle = i * (Math.Tau / 24);
            pts[i] = tip + d * (.5 + .5 * Math.Cos(angle)) + n * Math.Sin(angle);
        }
        return pts;
    }
    internal static StreamGeometry Polyline(Point[] path, bool closed = false)
    {
        var geo = new StreamGeometry();
        using var ctx = geo.Open();
        ctx.BeginFigure(path[0], closed);
        for (int i = 1; i < path.Length; i++) ctx.LineTo(path[i]);
        ctx.EndFigure(closed);
        return geo;
    }
    internal static Point LabelPosition(Card c, Point[] pts)
    {
        var at = pts[0] + (pts[^1] - pts[0]) * (c.Align switch { "left" => .12, "right" => .88, _ => .5 });
        var gap = c.FontSize / 2d + c.Weight + 4;
        return at + new Point(0, c.Style("verticalAlign") switch { "bottom" => gap, "middle" => 0, _ => -gap });
    }
}
public sealed partial class Card
{
    public string HeadType => Style("head") ?? "open";
    public int HeadSize => int.TryParse(Style("headSize"), out int size) ? Math.Clamp(size, 4, 48) : 12;
    public bool Jumps => Style("jump") == "1";
}
