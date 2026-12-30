using Avalonia;
using Avalonia.Media;
using System.Text;

namespace Tessera.Core;

// The live preview, stored strokes and exported SVG all follow the same centerline.
internal static class InkPath
{
    internal static double[] Simulate(IReadOnlyList<Point> points, Size scale)
    {
        var levels = new double[points.Count];
        double distance = 0;
        for (int i = 0; i < points.Count; i++)
        {
            if (i > 0)
            {
                var d = points[i] - points[i - 1];
                distance += new Point(d.X * scale.Width, d.Y * scale.Height).Length();
            }
            levels[i] = .66 + .22 * Math.Sin(distance * .041) + .09 * Math.Sin(distance * .097);
        }
        return levels;
    }

    readonly record struct Sample(Point At, double Pressure);

    // Work in distance along the stroke, so slow corners and fast sweeps get the same filter.
    // The spacing belongs to the stroke, never to the zoom at which it is being viewed.
    static List<Sample> Filter(IReadOnlyList<Point> points, double spacing, IReadOnlyList<double>? pressure)
    {
        double Force(int i) => pressure == null ? 1 : Math.Clamp(pressure[i], 0, 1);
        double length = 0;
        for (int i = 1; i < points.Count; i++) length += (points[i] - points[i - 1]).Length();
        if (points.Count == 2 && length > 0) return [new(points[0], Force(0)), new(points[1], Force(1))];
        double step = Math.Max(Math.Clamp(Math.Min(spacing, length / 14), .1, 400), length / 32768);
        var samples = new List<Sample> { new(points[0], Force(0)) };
        double next = step, walked = 0;
        for (int i = 1; i < points.Count; i++)
        {
            var delta = points[i] - points[i - 1];
            double d = delta.Length();
            while (next < walked + d && next < length - step * .35)
            {
                double t = (next - walked) / d;
                samples.Add(new(points[i - 1] + delta * t, Force(i - 1) + (Force(i) - Force(i - 1)) * t));
                next += step;
            }
            walked += d;
        }
        if (length == 0) return samples;
        samples.Add(new(points[^1], Force(points.Count - 1)));


        // Symmetric kernel keeps the stroke centered. Pin endpoints and deliberate direction changes.
        var filtered = new List<Sample>(samples.Count) { samples[0] };
        for (int i = 1; i < samples.Count - 1; i++)
        {
            int radius = Math.Min(4, Math.Min(i, samples.Count - 1 - i));
            var center = samples[i];
            var incoming = (Vector)(center.At - samples[i - radius].At);
            var outgoing = (Vector)(samples[i + radius].At - center.At);
            double dot = incoming.X * outgoing.X + incoming.Y * outgoing.Y;
            if (dot < -.25 * incoming.Length * outgoing.Length && (samples[i + 1].At - samples[i - 1].At).Length() < 1.65 * step)
            {
                filtered.Add(center);
                continue;
            }
            Point sum = default;
            double weight = 0, force = 0;
            for (int j = -radius; j <= radius; j++)
            {
                double w = (5 - Math.Abs(j)) * (5 - Math.Abs(j));
                sum += samples[i + j].At * w;
                force += samples[i + j].Pressure * w;
                weight += w;
            }
            filtered.Add(new(sum / weight, force / weight));
        }
        filtered.Add(samples[^1]);
        return filtered;
    }

    static double Length(this Point delta) => ((Vector)delta).Length;
    static List<Point> Centerline(IReadOnlyList<Point> points, double spacing, IReadOnlyList<double>? pressure, double width)
    {
        var samples = Filter(points, spacing, pressure);
        if (pressure == null || samples.Count == 1)
        {
            var pts = new List<Point>(samples.Count);
            for (int i = 0; i < samples.Count; i++) pts.Add(samples[i].At);
            return pts;
        }
        // Sweep a variable-width nib along the filtered centerline. Both sides use the same
        // quadratic construction as ordinary ink. End caps are small semicircles.
        var outline = new List<Point>(2 * samples.Count + 16);
        for (int side = 0; side < 2; side++)
        {
            Vector tangent = new(1, 0);
            for (int n = 0; n < samples.Count; n++)
            {
                int i = side == 0 ? n : samples.Count - 1 - n;
                int dir = side == 0 ? 1 : -1;
                var delta = (Vector)(samples[Math.Clamp(i + dir, 0, samples.Count - 1)].At - samples[Math.Clamp(i - dir, 0, samples.Count - 1)].At);
                if (delta.Length > 1e-8) tangent = delta / delta.Length;
                var normal = new Vector(-tangent.Y, tangent.X);
                double radius = width * (.14 + .48 * samples[i].Pressure);
                outline.Add(samples[i].At + normal * radius);
                if (n == samples.Count - 1)
                    for (int j = 1; j < 8; j++)
                    {
                        double angle = j * Math.PI / 8;
                        outline.Add(samples[i].At + (normal * Math.Cos(angle) + tangent * Math.Sin(angle)) * radius);
                    }
            }
        }
        outline.Add(outline[0]);
        return outline;
    }

    public static StreamGeometry Build(IReadOnlyList<Point> points, double spacing, IReadOnlyList<double>? pressure, double width)
    {
        var path = new StreamGeometry();
        if (points.Count == 0) return path;
        using var ctx = path.Open();
        var pts = Centerline(points, spacing, pressure, width);
        bool filled = pressure != null;
        ctx.SetFillRule(FillRule.NonZero);
        ctx.BeginFigure(pts[0], filled);
        if (pts.Count == 1)
        {
            ctx.LineTo(pts[0] + new Point(.001, 0));
        }
        else
        {
            for (int i = 1; i < pts.Count - 1; i++)
            {
                var p = pts[i];
                var left = (Vector)(pts[i - 1] - p);
                var right = (Vector)(pts[i + 1] - p);
                if (left.X * right.X + left.Y * right.Y > .45 * left.Length * right.Length)
                    ctx.LineTo(p);
                else
                    ctx.QuadraticBezierTo(p, (p + pts[i + 1]) / 2);
            }
            ctx.LineTo(pts[^1]);
        }
        ctx.EndFigure(filled);
        return path;
    }

    public static string Svg(IReadOnlyList<Point> points, Card card)
    {
        if (points.Count == 0) return "";
        var pts = Centerline(points, card.InkSpacing, card.Pressure, card.Weight);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var result = new StringBuilder(pts.Count * 28);
        result.Append(inv, $"M{pts[0].X:0.#####} {pts[0].Y:0.#####}");
        if (pts.Count == 1)
        {
            result.Append(inv, $" L{pts[0].X + .001:0.#####} {pts[0].Y:0.#####}");
        }
        else
        {
            for (int i = 1; i < pts.Count - 1; i++)
            {
                var p = pts[i];
                var left = (Vector)(pts[i - 1] - p);
                var right = (Vector)(pts[i + 1] - p);
                if (left.X * right.X + left.Y * right.Y > .45 * left.Length * right.Length)
                    result.Append(inv, $" L{p.X:0.#####} {p.Y:0.#####}");
                else
                {
                    var mid = (p + pts[i + 1]) / 2;
                    result.Append(inv, $" Q{p.X:0.#####} {p.Y:0.#####} {mid.X:0.#####} {mid.Y:0.#####}");
                }
            }
            var last = pts[^1];
            result.Append(inv, $" L{last.X:0.#####} {last.Y:0.#####}");
        }
        if (card.Pressure != null) result.Append(" Z");
        return result.ToString();
    }
}
