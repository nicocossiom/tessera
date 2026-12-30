using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;

namespace Tessera.Canvas;

public sealed partial class BoardView
{
    string? bucket;
    public string BucketColor { get => bucket ?? SuggestedColors(true)[5]; set => bucket = value; }

    void PaintAt(Point at)
    {
        if (Hit(at) is not { } c || !Available(c) || c.IsLine || c.IsFrame ||
            c.Type == "file" || c.Shape is "plain" or "ink" or "symbol" || !EraserHit(c, at, 0)) return;
        var color = BucketColor;
        if (DisplayFill(c) == color && c.FillOpacity > 0) return;
        board.Update(new HashSet<string> { c.Id }, x => x.Change(style: style =>
        {
            style["fill"] = color;
            style.Remove("sourcePaper");
            if (x.FillOpacity == 0) style["fillOpacity"] = 100;
        }));
    }

    bool InLasso(Point p)
    {
        bool inside = false;
        var a = stroke[^1];
        foreach (var z in stroke)
        {
            if ((a.Y > p.Y) != (z.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (z.X - a.X) / (z.Y - a.Y))
                inside = !inside;
            a = z;
        }
        return inside;
    }

    Rect StrokeBounds() => new(stroke.Min(p => p.X), stroke.Min(p => p.Y),
        stroke.Max(p => p.X) - stroke.Min(p => p.X), stroke.Max(p => p.Y) - stroke.Min(p => p.Y));

    void FinishLasso(bool additive)
    {
        if (stroke.Count < 3) return;
        if (!additive) selected.Clear();
        var area = StrokeBounds();
        var groups = new HashSet<string>();
        foreach (var c in Visible(area))
        {
            if (!Available(c) || !area.Contains(c.Box.Center) || !InLasso(c.Box.Center)) continue;
            selected.Add(c.Id);
            if (c.Group != null) groups.Add(c.Group);
        }
        if (groups.Count != 0)
            foreach (var c in board.Cards)
                if (c.Group != null && groups.Contains(c.Group) && Available(c)) selected.Add(c.Id);
        tool = Tool.Select;
    }

    // Only the overlay owns this trail. Stop scheduling frames as soon as it disappears.
    readonly Queue<(Point At, long Time)> laser = new();
    DispatcherTimer? laserTimer;
    void LaserSample(Point at)
    {
        if (laser.Count >= 128) laser.Dequeue();
        laser.Enqueue((at, Environment.TickCount64));
        if (laserTimer != null) return;
        laserTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        laserTimer.Tick += (_, _) =>
        {
            var cutoff = Environment.TickCount64 - 420;
            while (laser.TryPeek(out var item) && item.Time <= cutoff) laser.Dequeue();
            if (laser.Count == 0)
            {
                laserTimer!.Stop();
                laserTimer = null;
            }
            motion.InvalidateVisual();
        };
        laserTimer.Start();
    }

    void DrawLaser(DrawingContext dc)
    {
        if (laser.Count == 0 && drag != "laser") return;
        var now = Environment.TickCount64;
        var red = Brush("#FF344F");
        var pen = new Pen(red, 3 / Zoom, lineCap: PenLineCap.Round);
        var previous = laser.Count > 0 ? laser.Peek().At : last;
        foreach (var sample in laser)
        {
            using var fade = dc.PushOpacity(Math.Clamp(1 - (now - sample.Time) / 420d, 0, 1));
            dc.DrawLine(pen, previous, sample.At);
            previous = sample.At;
        }
        if (drag != "laser") return;
        dc.DrawEllipse(Brush("#45FF344F"), null, last, 11 / Zoom, 11 / Zoom);
        dc.DrawEllipse(red, null, last, 5 / Zoom, 5 / Zoom);
        dc.DrawEllipse(Brush("#FFFFFF"), null, last, 2 / Zoom, 2 / Zoom);
    }

    // Compare closed contours at equal distances, independent of pointer speed, start and direction.
    const int Samples = 64;
    static Point[] SampleLoop(IReadOnlyList<Point> loop, out double length)
    {
        var lengths = new double[loop.Count + 1];
        for (int i = 0; i < loop.Count; i++)
            lengths[i + 1] = lengths[i] + ((Vector)(loop[(i + 1) % loop.Count] - loop[i])).Length;
        length = lengths[^1];
        var result = new Point[Samples];
        for (int i = 0, j = 0; i < Samples; i++)
        {
            double at = i * length / Samples;
            while (j + 1 < loop.Count && lengths[j + 1] <= at) j++;
            var t = (at - lengths[j]) / Math.Max(1e-9, lengths[j + 1] - lengths[j]);
            result[i] = loop[j] + (loop[(j + 1) % loop.Count] - loop[j]) * t;
        }
        return result;
    }

    static readonly Lazy<(string Shape, Point[] Points, double Length)[]> outlines = new(() =>
        new[] { "rectangle", "ellipse", "triangle", "diamond", "hexagon", "star", "pentagon", "cross", "arrow" }
        .Select(shape =>
        {
            var unit = new Rect(0, 0, 1, 1);
            Point[] path = shape switch
            {
                "ellipse" => Enumerable.Range(0, Samples).Select(i => new Point(
                    .5 + .5 * Math.Cos(Math.Tau * i / Samples), .5 + .5 * Math.Sin(Math.Tau * i / Samples))).ToArray(),
                "rectangle" => [unit.TopLeft, unit.TopRight, unit.BottomRight, unit.BottomLeft],
                _ => Scene.Outline(Card.Create(unit, "", shape), unit)
            };
            var points = SampleLoop(path, out var length);
            return (shape, points, length);
        }).ToArray());

    void Recognize()
    {
        if (stroke.Count < 4) return;
        var box = StrokeBounds();
        if (Math.Min(box.Width, box.Height) * Zoom < 14) return;
        var normalized = stroke.Select(p => new Point((p.X - box.X) / box.Width, (p.Y - box.Y) / box.Height)).ToArray();
        if (((Vector)(normalized[0] - normalized[^1])).Length > .19) return;
        var input = SampleLoop(normalized, out var length);
        double best = double.MaxValue, second = double.MaxValue;
        string? match = null;
        foreach (var candidate in outlines.Value)
        {
            if (Math.Abs(length / candidate.Length - 1) > .21) continue;
            double score = double.MaxValue;
            for (int dir = -1; dir <= 1; dir += 2)
            for (int startIndex = 0; startIndex < Samples; startIndex++)
            {
                double sum = 0;
                for (int i = 0; i < Samples; i++)
                {
                    var delta = input[i] - candidate.Points[(startIndex + dir * i + Samples) % Samples];
                    double error = delta.X * delta.X + delta.Y * delta.Y;
                    if (error > .0324) { sum = double.MaxValue; break; }
                    sum += error;
                    if (sum >= score) break;
                }
                score = Math.Min(score, sum);
            }
            if (score < best) { second = best; best = score; match = candidate.Shape; }
            else second = Math.Min(second, score);
        }
        if (match == null || best > Samples * .0049 || second < best * 1.55) return;
        Insert(Card.Create(box, "", match, PenColor).Change(style: x =>
        {
            x["weight"] = PenWidth;
            x["dash"] = StrokeStyle;
            x["fillOpacity"] = 0;
        }));
    }
}
