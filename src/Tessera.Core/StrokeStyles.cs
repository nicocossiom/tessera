using Avalonia;
using Avalonia.Media;

namespace Tessera.Core;

internal static class StrokeStyles
{
    static readonly DashStyle Dots = new([.01, 2.2], 0);
    static readonly DashStyle Dashes = new([2, 2], 0);

    internal static Pen Pen(IBrush brush, double width, string style, bool ink = true) =>
        new(brush, width, style switch { "dashed" => Dashes, "dotted" => Dots, _ => null },
            lineCap: ink || style != "solid" ? PenLineCap.Round : PenLineCap.Flat,
            lineJoin: ink || style == "draw" ? PenLineJoin.Round : PenLineJoin.Miter);

    internal static bool Sketch(Card c) => c.StrokeStyle == "draw" && c.Shape is not ("ink" or "plain" or "symbol");

    // A repeatable, slightly bowed outline. Keep the corners fixed while resizing.
    internal static Point[] Outline(Card c, Rect box, double? radius = null)
    {
        var points = Scene.Outline(c, box);
        if (points.Length == 0)
        {
            bool ellipse = c.Shape is "ellipse" or "marker";
            var rx = ellipse ? box.Width / 2 : Math.Min(radius ?? Scene.Radius(c, box), Math.Min(box.Width, box.Height) / 2);
            var ry = ellipse ? box.Height / 2 : rx;
            var corners = new List<Point>();
            for (int i = 0; i < 4; i++)
            {
                var center = new Point(i is 0 or 3 ? box.Right - rx : box.Left + rx, i < 2 ? box.Bottom - ry : box.Top + ry);
                int steps = rx == 0 ? 0 : ellipse ? 24 : 8;
                for (int j = 0; j <= steps; j++)
                {
                    var angle = (i + j / (double)Math.Max(1, steps)) * Math.PI / 2;
                    corners.Add(center + new Point(rx * Math.Cos(angle), ry * Math.Sin(angle)));
                }
            }
            points = corners.ToArray();
        }
        var result = new List<Point>();
        double walked = 0;
        for (int i = 0; i < points.Length; i++)
        {
            var a = points[i];
            var d = points[(i + 1) % points.Length] - a;
            var length = ((Vector)d).Length;
            if (length < .01) continue;
            var normal = new Point(-d.Y, d.X) / length;
            int n = Math.Clamp((int)(length / 5), 1, 128);
            for (int j = 0; j < n; j++)
            {
                var t = (double)j / n;
                var s = walked + length * t;
                var wobble = Math.Sin(s * .063) + .34 * Math.Sin(s * .137);
                result.Add(a + d * t + normal * (wobble * Math.Min(1.6, Math.Min(box.Width, box.Height) / 24)));
            }
            walked += length;
        }
        return result.ToArray();
    }
}
