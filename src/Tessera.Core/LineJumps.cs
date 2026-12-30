using Avalonia;

namespace Tessera.Core;

public sealed partial class Board
{
    static readonly (double CosFactor, double SinFactor)[] JumpArc = BuildJumpArc();
    static (double, double)[] BuildJumpArc()
    {
        var table = new (double, double)[17];
        for (int k = 0; k <= 16; k++)
        {
            var angle = k * Math.PI / 16;
            table[k] = ((1 - Math.Cos(angle)) / 2, Math.Sin(angle));
        }
        return table;
    }

    // Crossing candidates live only for the current immutable board state.
    State? jumpState;
    readonly List<(string Id, string From, string To, Point[] Path, Rect Bounds, bool Jump)> crossings = [];
    internal void ClearJumps()
    {
        if (jumpState == null && crossings.Count == 0) return;
        jumpState = null;
        crossings.Clear();
    }
    static Rect PathBounds(Point[] pts)
    {
        double minX = pts[0].X, maxX = minX, minY = pts[0].Y, maxY = minY;
        for (int i = 1; i < pts.Length; i++)
        {
            double x = pts[i].X, y = pts[i].Y;
            if (x < minX) minX = x; else if (x > maxX) maxX = x;
            if (y < minY) minY = y; else if (y > maxY) maxY = y;
        }
        return new Rect(minX, minY, Math.Max(0.1, maxX - minX), Math.Max(0.1, maxY - minY));
    }
    internal Point[] Bridges(Card line, Point[] path, HashSet<string>? hidden = null, Matrix? local = null)
    {
        if (!line.Jumps || path.Length < 2) return path;
        if (jumpState != current)
        {
            crossings.Clear();
            var index = new Dictionary<string, Card>(current.Cards.Length);
            for (int i = 0; i < current.Cards.Length; i++) index[current.Cards[i].Id] = current.Cards[i];
            var edges = Edges;
            for (int i = 0; i < edges.Length; i++)
            {
                var edge = edges[i];
                if (!index.TryGetValue(edge.FromNode, out var a) || !index.TryGetValue(edge.ToNode, out var b)) continue;
                var routed = Scene.Route(edge, a.Box, b.Box, a, b);
                if (routed.Length < 2) continue;
                crossings.Add((edge.Id, a.Layer, b.Layer, routed, PathBounds(routed), edge.Jumps));
            }
            var cards = current.Cards;
            for (int i = 0; i < cards.Length; i++)
            {
                var c = cards[i];
                if (!c.IsLine) continue;
                var routed = Scene.FreeRoute(c, c.Box).Select(c.Global).ToArray();
                if (routed.Length >= 2)
                    crossings.Add((c.Id, c.Layer, c.Layer, routed, PathBounds(routed), c.Jumps));
            }
            jumpState = current;
        }
        static double Cross(Point u, Point v) => u.X * v.Y - u.Y * v.X;
        double radius = Math.Max(7, line.Weight * 1.8);
        var distances = new double[path.Length];
        for (int i = 1; i < path.Length; i++)
            distances[i] = distances[i - 1] + ((Vector)(path[i] - path[i - 1])).Length;
        var pathBounds = local == null ? PathBounds(path) : default;
        var hits = new List<double>();
        for (int i = 1; i < path.Length; i++)
        {
            var a = path[i - 1]; var b = path[i]; var d = b - a;
            var length = distances[i] - distances[i - 1];
            var segBounds = local == null ? new Rect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(0.1, Math.Abs(d.X)), Math.Max(0.1, Math.Abs(d.Y))) : default;
            bool pastSelf = false;
            for (int cIdx = 0; cIdx < crossings.Count; cIdx++)
            {
                var other = crossings[cIdx];
                if (other.Id == line.Id) { pastSelf = true; continue; }
                if (pastSelf && other.Jump || hidden != null && (hidden.Contains(other.From) || hidden.Contains(other.To))) continue;
                if (local == null && (!pathBounds.Intersects(other.Bounds) || !segBounds.Intersects(other.Bounds))) continue;
                var otherPath = other.Path;
                for (int j = 1; j < otherPath.Length; j++)
                {
                    var p = local?.Transform(otherPath[j - 1]) ?? otherPath[j - 1];
                    var q = local?.Transform(otherPath[j]) ?? otherPath[j];
                    var v = q - p;
                    double det = Cross(d, v);
                    if (Math.Abs(det) < .001) continue;
                    double t = Cross(p - a, v) / det * length;
                    double u = Cross(p - a, d) / det;
                    if (t < 0 || t > length || u < 0 || u > 1 || j == 1 && u == 0 || j == otherPath.Length - 1 && u == 1) continue;
                    var distance = distances[i - 1] + t;
                    if (distance > radius && distance < distances[^1] - radius) hits.Add(distance);
                }
            }
        }
        if (hits.Count == 0) return path;
        Point At(double distance)
        {
            int k = Array.BinarySearch(distances, distance);
            if (k >= 0) return path[k];
            k = ~k;
            return path[k - 1] + (path[k] - path[k - 1]) * ((distance - distances[k - 1]) / (distances[k] - distances[k - 1]));
        }
        hits.Sort();
        var result = new List<Point>(path.Length + hits.Count * 17) { path[0] };
        int next = 1;
        double previous = -radius;
        for (int h = 0; h < hits.Count; h++)
        {
            var t = hits[h];
            if (t - previous < 2 * radius) continue;
            var left = At(t - radius); var right = At(t + radius);
            var delta = right - left;
            if (((Vector)delta).Length < radius) continue;
            previous = t;
            while (next < path.Length && distances[next] < t - radius) result.Add(path[next++]);
            var normal = new Point(delta.Y, -delta.X) / 2;
            if (normal.Y > 0 || normal.Y == 0 && normal.X < 0) normal *= -1;
            for (int k = 0; k <= 16; k++)
            {
                var (cosF, sinF) = JumpArc[k];
                result.Add(left + delta * cosF + normal * sinF);
            }
            while (next < path.Length && distances[next] <= t + radius) next++;
        }
        while (next < path.Length) result.Add(path[next++]);
        return result.ToArray();
    }
}
