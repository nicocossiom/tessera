using Tessera.Symbols;
using Avalonia;
using Avalonia.Media;

using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace Tessera.Core;

internal static partial class Scene
{
    internal static Rect Bounds(Board board)
    {
        var cards = board.Cards;
        if (cards.Count == 0) return new(0, 0, 320, 120);
        var box = cards[0].VisualBox;
        double minTop = cards[0].Box.Top;
        var padding = 32d;
        for (int i = 0; i < cards.Count; i++)
        {
            var c = cards[i];
            if (i > 0) box = box.Union(c.VisualBox);
            if (c.Box.Top < minTop) minTop = c.Box.Top;
            if (c.IsLine)
            {
                padding = Math.Max(padding, c.HeadSize * 1.3);
                foreach (var point in FreeRoute(c, c.Box)) box = box.Union(new Rect(c.Global(point), new Size(1, 1)));
            }
        }
        var edges = board.Edges;
        Dictionary<string, Card>? endpoints = null;
        for (int i = 0; i < edges.Length; i++)
        {
            var edge = edges[i];
            if (edge.HasRouteKey)
            {
                var pts = edge.Controls;
                if (edge.Mode == "spline")
                {
                    endpoints ??= cards.ToDictionary(c => c.Id);
                    if (endpoints.TryGetValue(edge.FromNode, out var from) && endpoints.TryGetValue(edge.ToNode, out var to))
                        pts = Route(edge, from.Box, to.Box, from, to, pts);
                }
                for (int j = 0; j < pts.Length; j++)
                    box = box.Union(new Rect(pts[j], new Size(1, 1)));
                if (edge.Mode == "curve")
                    box = box.Union(new Rect(box.X, minTop - 55, 1, 1));
            }
            if (padding < 64 && edge.HasHeadSize)
                padding = 64;
        }
        return box.Inflate(padding);
    }

    internal static string Paint(string? color, string fallback = "#486080") => color switch
    {
        "1" => "#D44151",
        "2" => "#D47522",
        "3" => "#D1A016",
        "4" => "#218462",
        "5" => "#247CBC",
        "6" => "#8653C5",
        { Length: 7 } when color[0] == '#' && Color.TryParse(color, out _) => color,
        _ => fallback
    };
    internal static string Fill(Card c)
    {
        if (c.Style("fill") is string custom) return Paint(custom);
        if (c.Shape == "sticky" && c.Color == null) return "#FFF1A8";
        if (c.Color == null) return "#FFFFFF";
        var rgb = Color.Parse(Paint(c.Color));
        return $"#{(rgb.R + 765) / 4:X2}{(rgb.G + 765) / 4:X2}{(rgb.B + 765) / 4:X2}";
    }

    internal static Point Anchor(Rect b, string side) => side switch
    {
        "left" => new(b.Left, b.Center.Y),
        "right" => new(b.Right, b.Center.Y),
        "top" => new(b.Center.X, b.Top),
        _ => new(b.Center.X, b.Bottom)
    };
    internal static string Side(Rect b, Point p)
    {
        var d = p - b.Center;
        return Math.Abs(d.X) * b.Height > Math.Abs(d.Y) * b.Width
            ? d.X > 0 ? "right" : "left" : d.Y > 0 ? "bottom" : "top";
    }
    internal const string StrokeKey = "tessera.stroke.v1";
    internal static int EdgeWeight(Edge? edge) => edge?.Weight ?? 2;
    internal static string EdgeStyle(Edge? edge) => edge?.StrokeStyle ?? "solid";
    internal const string RouteKey = "tessera.route.v1";
    internal static Point[] Controls(Edge e) => e.Controls;
    internal static (Point P, Point Q) StraightEndpoints(Edge e, Rect a, Rect b, Card source, Card target)
    {
        var am = source.MatrixFor(a);
        var bm = target.MatrixFor(b);
        var side = e.FromSide ?? Side(a, source.Transformed ? am.Invert().Transform(b.Center) : b.Center);
        var end = e.ToSide ?? Side(b, target.Transformed ? bm.Invert().Transform(a.Center) : a.Center);
        return (am.Transform(e.Anchor(a, side, true)), bm.Transform(e.Anchor(b, end, false)));
    }
    internal static Point[] Route(Edge e, Rect a, Rect b, Card source, Card target, Point[]? controls = null, int turnA = 0, int turnB = 0)
    {
        var am = source.MatrixFor(a, turnA);
        var bm = target.MatrixFor(b, turnB);
        var side = e.FromSide ?? Side(a, source.Transformed || turnA != 0 ? am.Invert().Transform(b.Center) : b.Center);
        var end = e.ToSide ?? Side(b, target.Transformed || turnB != 0 ? bm.Invert().Transform(a.Center) : a.Center);
        var p = am.Transform(e.Anchor(a, side, true));
        var q = bm.Transform(e.Anchor(b, end, false));
        if (source.Transformed || turnA != 0) side = Side(a, p);
        if (target.Transformed || turnB != 0) end = Side(b, q);
        var mode = e.Mode;
        controls ??= e.Controls;
        return Routed(p, q, mode, controls, side, end);
    }
    internal static Point[] Routed(Point p, Point q, string mode, Point[] controls, string side = "right", string end = "left")
    {
        // Interpolate imported waypoints while keeping the original handles editable.
        if (mode == "spline" && controls.Length > 0)
        {
            Point[] knots = [p, .. controls, q];
            const int steps = 20;
            var result = new Point[(knots.Length - 1) * steps + 1];
            result[0] = p;
            for (int i = 0; i + 1 < knots.Length; i++)
            {
                var a = knots[i];
                var b = knots[i + 1];
                var h1 = a + (b - knots[Math.Max(0, i - 1)]) / 6;
                var h2 = b - (knots[Math.Min(knots.Length - 1, i + 2)] - a) / 6;
                for (int j = 1; j <= steps; j++)
                {
                    double t = (double)j / steps, s = 1 - t;
                    result[i * steps + j] = a * (s*s*s) + h1 * (3*s*s*t) + h2 * (3*s*t*t) + b * (t*t*t);
                }
            }
            return result;
        }
        if (mode == "curve")
        {
            if (controls.Length == 0) controls = [(p + q) / 2 + new Point(0, -55)];
            var list = new List<Point> { p };
            for (int i = 0; i < controls.Length; i++)
            {
                var from = list[^1]; var to = i + 1 < controls.Length ? (controls[i] + controls[i + 1]) / 2 : q;
                for (int j = 1; j <= 24; j++)
                {
                    double t = j / 24d;
                    list.Add(from * ((1 - t) * (1 - t)) + controls[i] * (2 * t * (1 - t)) + to * (t * t));
                }
            }
            return list.ToArray();
        }
        if (mode != "elbow") return [p, .. controls, q];
        if (controls.Length > 0)
        {
            var list = new List<Point> { p };
            foreach (var next in controls.Append(q))
            {
                var corner = new Point(next.X, list[^1].Y);
                if (corner != list[^1] && corner != next) list.Add(corner);
                if (next != list[^1]) list.Add(next);
            }
            return list.Count > 1 ? list.ToArray() : [p, q];
        }
        if (p.X == q.X || p.Y == q.Y) return [p, q];
        bool horizontal = side is "left" or "right";
        if (horizontal != (end is "left" or "right"))
            return [p, horizontal ? new(q.X, p.Y) : new(p.X, q.Y), q];
        var m = (p + q) / 2;
        return horizontal ? [p, new(m.X, p.Y), new(m.X, q.Y), q] : [p, new(p.X, m.Y), new(q.X, m.Y), q];
    }
    internal static Point[] Arrow(Point p, Point q)
    {
        var d = (p - q) / Math.Max(1, ((Vector)(p - q)).Length);
        var n = new Vector(-d.Y, d.X) * 5;
        return [q + d * 10 + n, q, q + d * 10 - n];
    }
    internal static double Radius(Card c, Rect b) =>
        c.SupportsRadius && int.TryParse(c.Style("radius"), out int r)
            ? Math.Clamp(r, 0, Math.Min(b.Width, b.Height) / 2)
            : c.Shape switch
    {
        "frame" or "rectangle" or "entity" or "class" => 0,
        "pill" => Math.Min(b.Width, b.Height) / 2,
        _ => 10
    };
    static Point[] Relative(Rect b, (double x, double y)[] pts) => pts.Select(t => new Point(b.X + t.x * b.Width, b.Y + t.y * b.Height)).ToArray();
    static Point[] Polygon(string shape, Rect b)
    {
        int n = shape == "star" ? 10 : shape == "pentagon" ? 5 : 8;
        var p = Enumerable.Range(0, n).Select(i =>
        {
            double angle = (i + (n == 8 ? .5 : 0)) * Math.Tau / n, r = n == 10 && i % 2 == 1 ? .44 : 1;
            return new Point(Math.Sin(angle) * r, -Math.Cos(angle) * r);
        }).ToArray();
        var min = p.Min(t => t.X); var top = p.Min(t => t.Y); var height = p.Max(t => t.Y) - top;
        return Relative(b, p.Select(t => ((t.X - min) / (-2 * min), (t.Y - top) / height)).ToArray());
    }
    internal static Point[] Outline(Card c, Rect b) => c.Shape switch
    {
        "star" or "pentagon" or "octagon" => Polygon(c.Shape, b),
        "trapezoid" => [new(b.X + b.Width * .2, b.Y), new(b.Right - b.Width * .2, b.Y), b.BottomRight, b.BottomLeft],
        "chevron" => [b.TopLeft, new(b.Right - b.Width * .3, b.Y), Anchor(b, "right"), new(b.Right - b.Width * .3, b.Bottom), b.BottomLeft, new(b.X + b.Width * .3, b.Center.Y)],
        "arrow" => Relative(b, [(0, .3), (.55, .3), (.55, 0), (1, .5), (.55, 1), (.55, .7), (0, .7)]),
        "cross" => Relative(b, [(0, .33), (.33, .33), (.33, 0), (.67, 0), (.67, .33), (1, .33), (1, .67), (.67, .67), (.67, 1), (.33, 1), (.33, .67), (0, .67)]),
        "callout" => Relative(b, [(0, 0), (1, 0), (1, .8), (.45, .8), (.2, 1), (.25, .8), (0, .8)]),
        "triangle" => [Anchor(b, "top"), b.BottomRight, b.BottomLeft],
        "hexagon" => [new(b.X + b.Width * .22, b.Y), new(b.Right - b.Width * .22, b.Y), Anchor(b, "right"), new(b.Right - b.Width * .22, b.Bottom), new(b.X + b.Width * .22, b.Bottom), Anchor(b, "left")],
        "parallelogram" => [new(b.X + b.Width * .2, b.Y), b.TopRight, new(b.Right - b.Width * .2, b.Bottom), b.BottomLeft],
        "diamond" => [Anchor(b, "top"), Anchor(b, "right"), Anchor(b, "bottom"), Anchor(b, "left")],
        "ink" => c.Ink.Select(p => new Point(b.X + b.Width * p.X, b.Y + b.Height * p.Y)).ToArray(),
        _ => []
    };

    internal static readonly System.Text.RegularExpressions.Regex Inline = new(@"(\*\*|__|~)(.+?)\1", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(60));
    internal static Rect SymbolBox(Card c, Rect b)
    {
        var side = Math.Min(b.Width, b.Height);
        if (c.Shape == "symbol") return b.CenterRect(new Rect(0, 0, side, side));
        var n = Math.Min(c.SymbolSize, Math.Max(1, side * .6));
        var x = c.Placement switch { "left" => b.Left + 8, "right" => b.Right - n - 8, _ => b.Center.X - n / 2 };
        var y = c.Placement switch { "top" => b.Top + 8, "bottom" => b.Bottom - n - 8, _ => b.Center.Y - n / 2 };
        return new Rect(x, y, n, n);
    }
    internal static IEnumerable<(string Text, Point At, bool Bold)> Lines(Card c, Rect b)
    {
        if (c.IsLine)
        {
            yield return (c.Text, LabelPosition(c, FreeRoute(c, b)), false);
            yield break;
        }
        if (c.Shape == "plain" && c.Style("preserveLines") != null)
        {
            var rows = c.Text.ReplaceLineEndings("\n").Split('\n');
            double pitch = Math.Min(c.FontSize * c.LineHeight, b.Height / rows.Length);
            double space = b.Height - pitch * rows.Length;
            double first = b.Top + pitch / 2 + (c.VerticalAlign switch { "top" => 0, "bottom" => space, _ => space / 2 });
            for (int i = 0; i < rows.Length; i++)
                yield return (rows[i], new(b.Left + b.Width * c.AnchorFraction, first + i * pitch), false);
            yield break;
        }
        if (c.IsFrame)
        {
            yield return (c.Text, new(b.Left, b.Top - 14), true);
            yield break;
        }
        if (c.Shape == "marker")
        {
            yield return (c.Text, b.Center, true);
            yield break;
        }
        if (c.Shape == "symbol") yield break;
        if (c.Symbol != null)
        {
            var n = SymbolBox(c, b).Width + 12;
            var placement = c.Placement switch
            {
                "left" when c.FlipX => "right",
                "right" when c.FlipX => "left",
                "top" when c.FlipY => "bottom",
                "bottom" when c.FlipY => "top",
                _ => c.Placement
            };
            b = placement switch
            {
                "left" => b.Deflate(new Thickness(n, 0, 0, 0)),
                "right" => b.Deflate(new Thickness(0, 0, n, 0)),
                "bottom" => b.Deflate(new Thickness(0, 0, 0, n)),
                "center" => b,
                _ => b.Deflate(new Thickness(0, n, 0, 0))
            };
        }
        if (c.Shape is "entity" or "class")
        {
            int row = 0;
            foreach (var value in c.Text.ReplaceLineEndings("\n").Split('\n'))
            {
                double offset = row == 0 ? 18 : 28 + row * 22;
                if (offset + 9 > b.Height) break;
                yield return (value, new(b.Center.X, b.Top + offset), row++ == 0);
            }
            yield break;
        }
        var width = b.Width * (c.Shape switch
        {
            "diamond" or "star" or "triangle" or "chevron" => .55,
            "ellipse" or "parallelogram" or "hexagon" or "trapezoid" or "pentagon" or "octagon" => .75,
            "cross" => .65,
            _ => 1
        });
        double x = b.Center.X + (c.AnchorFraction - .5) * Math.Max(0, width - 20);
        int limit = Math.Clamp((int)((width - 16) / (c.FontSize * .54)), 1, 200);
        int max = Math.Clamp((int)((b.Height - 8) / (c.FontSize + 5)), 1, 100);
        if (c.Text.AsSpan().IndexOfAny('\r', '\n') < 0)
        {
            var single = c.Text;
            bool singleBold = single.StartsWith("# ", StringComparison.Ordinal) ||
                single.StartsWith("**", StringComparison.Ordinal) && single.EndsWith("**", StringComparison.Ordinal) && single.Length >= 4 && single.IndexOf("**", 2, StringComparison.Ordinal) == single.Length - 2;
            if (singleBold) single = single.StartsWith("# ", StringComparison.Ordinal) ? single[2..] : single[2..^2];
            if (single.StartsWith("- ", StringComparison.Ordinal)) single = "• " + single[2..];
            if (single.Length <= limit)
            {
                var singleInset = Math.Min(8 + c.FontSize / 2d, Math.Max(0, b.Height / 2));
                var singleY = c.Type == "group" ? b.Y + 16 : c.VerticalAlign switch
                {
                    "top" => b.Top + singleInset,
                    "bottom" => b.Bottom - singleInset,
                    _ => b.Center.Y
                };
                if (c.Shape == "triangle") singleY += b.Height * .14;
                if (c.Shape == "callout") singleY -= b.Height * .1;
                yield return (single, new(x, singleY), singleBold);
                yield break;
            }
        }
        var lines = new List<(string, bool)>();
        foreach (var raw in c.Text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw;
            bool bold = line.StartsWith("# ") || line.StartsWith("**") && line.EndsWith("**") && line.Length >= 4 && line.IndexOf("**", 2) == line.Length - 2;
            if (bold) line = line.StartsWith("# ") ? line[2..] : line[2..^2];
            if (line.StartsWith("- ")) line = "• " + line[2..];
            while (line.Length > limit && lines.Count < max)
            {
                int cut = line.LastIndexOf(' ', limit);
                if (cut < 1) cut = limit;
                if (char.IsHighSurrogate(line[cut - 1])) cut++;
                lines.Add((line[..cut], bold));
                line = line[cut..].TrimStart();
            }
            if (lines.Count >= max) break;
            lines.Add((line, bold));
        }
        var span = (lines.Count - 1) * (c.FontSize + 5);
        var inset = Math.Min(8 + c.FontSize / 2d, Math.Max(0, (b.Height - span) / 2));
        var y = c.Type == "group" ? b.Y + 16 : c.VerticalAlign switch
        {
            "top" => b.Top + inset,
            "bottom" => b.Bottom - inset - span,
            _ => b.Center.Y - span * .5
        };
        if (c.Shape == "triangle") y += b.Height * .14;
        if (c.Shape == "callout") y -= b.Height * .1;
        foreach (var (line, bold) in lines)
        {
            yield return (line, new(x, y), bold);
            y += c.FontSize + 5;
        }
    }

    internal static string Export(Board board, Func<string, byte[]?>? image, bool includeViewerData)
    {
        XNamespace ns = "http://www.w3.org/2000/svg";
        XNamespace xlink = "http://www.w3.org/1999/xlink";
        var bounds = Bounds(board);
        var scale = Math.Min(1, 8000 / Math.Max(bounds.Width, bounds.Height));
        var root = new XElement(ns + "svg", new XAttribute(XNamespace.Xmlns + "xlink", xlink),
            new XAttribute("viewBox", FormattableString.Invariant($"{bounds.X} {bounds.Y} {bounds.Width} {bounds.Height}")),
            new XAttribute("width", Math.Ceiling(bounds.Width * scale)), new XAttribute("height", Math.Ceiling(bounds.Height * scale)));
        XElement Path(Point[] points, bool closed = false) => new(ns + (closed ? "polygon" : "polyline"),
            new XAttribute("points", string.Join(" ", points.Select(p => FormattableString.Invariant($"{p.X:0.##},{p.Y:0.##}")))));
        XElement Box(string name, Rect b) => new(ns + name, new XAttribute("x", b.X), new XAttribute("y", b.Y),
            new XAttribute("width", b.Width), new XAttribute("height", b.Height));
        void Label(string text, Point p, bool bold = false) => root.Add(new XElement(ns + "text",
            new XAttribute("x", p.X), new XAttribute("y", p.Y + 5), new XAttribute("text-anchor", "middle"),
            new XAttribute("font-family", "Segoe UI, sans-serif"), new XAttribute("font-size", 15),
            new XAttribute("font-weight", bold ? 700 : 400), new XAttribute("fill", "#182C46"), text));
        void FormatLabel(Card c, string text, Point at)
        {
                var el = (XElement)root.LastNode!;
                el.SetAttributeValue("text-anchor", c.Align switch { "left" => "start", "right" => "end", _ => "middle" });
                el.SetAttributeValue("font-family", c.Font);
                if (c.TextColor != null || c.Style("fill") != null && c.Shape != "plain") el.SetAttributeValue("fill", c.TextColor ?? (BoardPalette.DarkColor(c.FillColor) ? "#FFFFFF" : "#182C46"));
                el.SetAttributeValue("font-size", c.FontSize);
                el.SetAttributeValue("y", at.Y + c.FontSize / 3d);
                if (text.AsSpan().IndexOfAny('*', '_', '~') < 0) return;
                int pos = 0;
                foreach (System.Text.RegularExpressions.Match match in Inline.Matches(text))
                {
                    if (pos == 0) el.RemoveNodes();
                    el.Add(text[pos..match.Index]);
                    var (attr, value) = match.Groups[1].Value switch { "**" => ("font-weight", "700"), "__" => ("text-decoration", "underline"), _ => ("font-style", "italic") };
                    el.Add(new XElement(ns + "tspan", new XAttribute(attr, value), match.Groups[2].Value));
                    pos = match.Index + match.Length;
                }
                if (pos > 0) el.Add(text[pos..]);
        }
        if (includeViewerData) root.SetAttributeValue("data-board", "1");
        var paper = Box("rect", bounds);
        paper.SetAttributeValue("fill", "#FFFFFF");
        // Flush each object after its labels, transforms and layer attributes
        // are complete. Never retain a second, whole-board XML object graph.
        var output = new System.Text.StringBuilder(Math.Max(512, board.Cards.Count * 360 + board.Edges.Length * 240));
        using var writer = System.Xml.XmlWriter.Create(output, new System.Xml.XmlWriterSettings
        {
            OmitXmlDeclaration = true, Indent = true, NewLineChars = "\n"
        });
        writer.WriteStartElement("svg", ns.NamespaceName);
        writer.WriteAttributeString("xmlns", "xlink", null, xlink.NamespaceName);
        foreach (var attr in root.Attributes())
            if (!attr.IsNamespaceDeclaration) writer.WriteAttributeString(attr.Name.LocalName, attr.Value);
        paper.WriteTo(writer);
        void FlushObject()
        {
            foreach (var element in root.Elements()) element.WriteTo(writer);
            root.RemoveNodes();
        }
        void AppendEscaped(string s, bool attribute)
        {
            int start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                string? esc = s[i] switch
                {
                    '&' => "&amp;",
                    '<' => "&lt;",
                    '>' => "&gt;",
                    '"' when attribute => "&quot;",
                    _ => null
                };
                if (esc == null) continue;
                if (i > start) output.Append(s, start, i - start);
                output.Append(esc);
                start = i + 1;
            }
            if (start < s.Length) output.Append(s, start, s.Length - start);
        }
        void AppendInlineText(string text)
        {
            if (text.AsSpan().IndexOfAny('*', '_', '~') < 0)
            {
                AppendEscaped(text, false);
                return;
            }
            int pos = 0;
            foreach (System.Text.RegularExpressions.Match match in Inline.Matches(text))
            {
                if (match.Index > pos) AppendEscaped(text[pos..match.Index], false);
                var (attr, value) = match.Groups[1].Value switch { "**" => ("font-weight", "700"), "__" => ("text-decoration", "underline"), _ => ("font-style", "italic") };
                output.Append("<tspan ").Append(attr).Append("=\"").Append(value).Append("\">");
                AppendEscaped(match.Groups[2].Value, false);
                output.Append("</tspan>");
                pos = match.Index + match.Length;
            }
            if (pos == 0) AppendEscaped(text, false);
            else if (pos < text.Length) AppendEscaped(text[pos..], false);
        }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        void AppendPoints(Point[] pts)
        {
            for (int i = 0; i < pts.Length; i++)
            {
                if (i > 0) output.Append(' ');
                output.Append(inv, $"{pts[i].X:0.##},{pts[i].Y:0.##}");
            }
        }
        var index = board.Edges.Length == 0 ? null : new Dictionary<string, Card>(board.Cards.Count);
        if (index != null)
        {
            var boardCards = board.Cards;
            for (int i = 0; i < boardCards.Count; i++) index[boardCards[i].Id] = boardCards[i];
        }
        if (board.Edges.Length > 0) writer.Flush();
        var allEdges = board.Edges;
        for (int ei = 0; ei < allEdges.Length; ei++)
        {
            var e = allEdges[ei];
            if (!index!.TryGetValue(e.FromNode, out var a) || !index.TryGetValue(e.ToNode, out var b)) continue;
            var p = Route(e, a.Box, b.Box, a, b);
            string? label = e.Label;
            var visual = e.RenderStyle;
            if (e.Jumps) p = board.Bridges(visual!, p);
            var weight = e.Weight;
            var style = e.StrokeStyle;
            var strokeColor = e.LightColor;
            output.Append(inv, $"\n  <g stroke=\"{strokeColor}\" stroke-width=\"{weight}\" fill=\"none\"");
            if (includeViewerData && (a.Layer != "" || b.Layer != ""))
            {
                output.Append(" data-layer=\""); AppendEscaped(a.Layer, true);
                output.Append("\" data-end=\""); AppendEscaped(b.Layer, true); output.Append('"');
            }
            output.Append(">\n    <polyline points=\"");
            AppendPoints(p);
            output.Append('"');
            if (style is "dotted" or "dashed")
            {
                output.Append(" stroke-linecap=\"round\" stroke-dasharray=\"");
                if (style == "dotted") output.Append(inv, $"{weight * .01} {weight * 2.2}\"");
                else output.Append(inv, $"{weight * 2} {weight * 2}\"");
            }
            output.Append(" />");
            string headType = visual?.HeadType ?? "open";
            int headSize = visual?.HeadSize ?? 12;
            bool closed = ClosedHead(headType);
            void WriteMarker(Point prev, Point tip)
            {
                var pts = Head(prev, tip, headType, headSize);
                output.Append(closed ? "\n    <polygon points=\"" : "\n    <polyline points=\"");
                AppendPoints(pts);
                output.Append('"');
                if (closed) output.Append(" fill=\"").Append(strokeColor).Append('"');
                output.Append(" />");
            }
            if (e.HasToArrow) WriteMarker(p[^2], p[^1]);
            if (e.HasFromArrow) WriteMarker(p[1], p[0]);
            output.Append("\n  </g>");
            if (label != null)
            {
                var at = LabelPosition(visual!, p);
                string anchor = visual!.Align switch { "left" => "start", "right" => "end", _ => "middle" };
                string textFill = visual.TextColor ?? "#182C46";
                output.Append(inv, $"\n  <text x=\"{at.X}\" y=\"{at.Y + visual.FontSize / 3d}\" text-anchor=\"{anchor}\" font-family=\"{visual.Font}\" font-size=\"{visual.FontSize}\" font-weight=\"400\" fill=\"{textFill}\"");
                if (includeViewerData)
                {
                    output.Append(" data-layer=\""); AppendEscaped(a.Layer, true);
                    output.Append("\" data-end=\""); AppendEscaped(b.Layer, true); output.Append('"');
                }
                output.Append('>');
                AppendInlineText(label);
                output.Append("</text>");
            }
        }
        var allCards = board.Cards;
        for (int ci = 0; ci < allCards.Count; ci++)
        {
            var c = allCards[ci];
            var b = c.Box;
            // Direct StringBuilder streaming fast path for standard non-transformed cards avoids XElement,
            // XmlWriter string-attribute boxing, and Lines() iterator allocations.
            if (!c.Transformed && !c.IsLine && !StrokeStyles.Sketch(c) && c.Symbol == null && c.Type != "file" &&
                c.Shape is "text" or "sticky" or "rectangle" or "rounded" or "pill" or "plain" or "highlight" or "group" or "frame")
            {
                writer.Flush();
                string fill = c.Shape is "plain" or "group" or "frame" or "highlight" ? "none" : Fill(c);
                string stroke = Paint(c.Color);
                double weight = c.Shape == "plain" ? 0 : c.Weight;
                string strokeStyle = c.StrokeStyle;
                double rx = Radius(c, b);
                output.Append(inv, $"\n  <rect x=\"{b.X}\" y=\"{b.Y}\" width=\"{b.Width}\" height=\"{b.Height}\" rx=\"{rx}\" fill=\"{fill}\"");
                if (c.FillOpacity != 100) output.Append(inv, $" fill-opacity=\"{c.FillOpacity / 100d}\"");
                output.Append(inv, $" stroke=\"{stroke}\" stroke-width=\"{weight}\"");
                if (c.IsHighlighter) output.Append(" opacity=\"0.42\"");
                if (strokeStyle != "solid") output.Append(" stroke-linecap=\"round\"");
                if (strokeStyle == "draw") output.Append(" stroke-linejoin=\"round\"");
                if (c.Dashed && weight > 0)
                {
                    if (strokeStyle == "dotted") output.Append(inv, $" stroke-dasharray=\"{weight * .01} {weight * 2.2}\"");
                    else output.Append(inv, $" stroke-dasharray=\"{weight * 2} {weight * 2}\"");
                }
                if (includeViewerData && (c.Text.Length > 0 || c.WebLink != null))
                {
                    output.Append(inv, $" data-box=\"{b.X} {b.Y} {b.Width} {b.Height}\" data-label=\"");
                    int nl = c.Text.IndexOf('\n');
                    AppendEscaped(nl < 0 ? c.Text : c.Text[..nl], true);
                    output.Append('"');
                    if (c.WebLink is { } web)
                    {
                        output.Append(" data-url=\"");
                        AppendEscaped(web.AbsoluteUri, true);
                        output.Append('"');
                    }
                }
                if (includeViewerData && c.Layer != "")
                {
                    output.Append(" data-layer=\"");
                    AppendEscaped(c.Layer, true);
                    output.Append('"');
                }
                output.Append(" />");

                if (c.Text.Length > 0)
                {
                    string anchor = c.Align switch { "left" => "start", "right" => "end", _ => "middle" };
                    string font = c.Font;
                    int fontSize = c.FontSize;
                    string textFill = c.TextColor != null || c.Style("fill") != null && c.Shape != "plain"
                        ? c.TextColor ?? (BoardPalette.DarkColor(c.FillColor) ? "#FFFFFF" : "#182C46") : "#182C46";
                    double yOff = fontSize / 3d;

                    // Inline single-line fast path avoids allocating the Lines() IEnumerable state machine.
                    int limit = Math.Clamp((int)((b.Width - 16) / (fontSize * .54)), 1, 200);
                    if (!c.IsFrame && c.Style("preserveLines") == null && c.Text.AsSpan().IndexOfAny('\r', '\n') < 0 && c.Text.Length <= limit)
                    {
                        var single = c.Text;
                        bool singleBold = single.StartsWith("# ", StringComparison.Ordinal) ||
                            single.StartsWith("**", StringComparison.Ordinal) && single.EndsWith("**", StringComparison.Ordinal) && single.Length >= 4 && single.IndexOf("**", 2, StringComparison.Ordinal) == single.Length - 2;
                        if (singleBold) single = single.StartsWith("# ", StringComparison.Ordinal) ? single[2..] : single[2..^2];
                        if (single.StartsWith("- ", StringComparison.Ordinal)) single = "• " + single[2..];
                        double tx = b.Center.X + (c.AnchorFraction - .5) * Math.Max(0, b.Width - 20);
                        double singleInset = Math.Min(8 + fontSize / 2d, Math.Max(0, b.Height / 2));
                        double ty = c.Type == "group" ? b.Y + 16 : c.VerticalAlign switch
                        {
                            "top" => b.Top + singleInset,
                            "bottom" => b.Bottom - singleInset,
                            _ => b.Center.Y
                        };
                        output.Append(inv, $"\n  <text x=\"{tx}\" y=\"{ty + yOff}\" text-anchor=\"{anchor}\" font-family=\"{font}\" font-size=\"{fontSize}\" font-weight=\"{(singleBold ? 700 : 400)}\" fill=\"{textFill}\"");
                        if (includeViewerData && c.Layer != "")
                        {
                            output.Append(" data-layer=\"");
                            AppendEscaped(c.Layer, true);
                            output.Append('"');
                        }
                        output.Append('>');
                        AppendInlineText(single);
                        output.Append("</text>");
                    }
                    else
                    {
                        foreach (var line in Lines(c, b))
                        {
                            output.Append(inv, $"\n  <text x=\"{line.At.X}\" y=\"{line.At.Y + yOff}\" text-anchor=\"{anchor}\" font-family=\"{font}\" font-size=\"{fontSize}\" font-weight=\"{(line.Bold ? 700 : 400)}\" fill=\"{textFill}\"");
                            if (includeViewerData && c.Layer != "")
                            {
                                output.Append(" data-layer=\"");
                                AppendEscaped(c.Layer, true);
                                output.Append('"');
                            }
                            output.Append('>');
                            AppendInlineText(line.Text);
                            output.Append("</text>");
                        }
                    }
                }
                continue;
            }

            var linePath = c.IsLine ? board.Bridges(c, FreeRoute(c, b), null, c.MatrixFor(b).Invert()) : null;
            var shape = linePath != null ? Path(linePath) : StrokeStyles.Sketch(c) ? Path(StrokeStyles.Outline(c, b), true) : c.Shape switch
            {
                "marker" or "ellipse" => new XElement(ns + "ellipse", new XAttribute("cx", b.Center.X), new XAttribute("cy", b.Center.Y),
                    new XAttribute("rx", b.Width / 2), new XAttribute("ry", b.Height / 2)),
                "star" or "pentagon" or "octagon" or "trapezoid" or "chevron" or "arrow" or "cross" or "callout" or "diamond" or "triangle" or "hexagon" or "parallelogram" => Path(Outline(c, b), true),
                "ink" => new XElement(ns + "path", new XAttribute("d", InkPath.Svg(Outline(c, b), c)),
                    new XAttribute("stroke-linecap", "round"), new XAttribute("stroke-linejoin", "round")),
                _ => Box("rect", b)
            };
            if (shape.Name.LocalName == "rect") shape.SetAttributeValue("rx", Radius(c, b));
            shape.SetAttributeValue("fill", c.Shape is "symbol" or "plain" or "ink" or "group" or "frame" or "highlight" ? "none" : Fill(c));
            if (c.FillOpacity != 100) shape.SetAttributeValue("fill-opacity", c.FillOpacity / 100d);
            shape.SetAttributeValue("stroke", Paint(c.Color));
            shape.SetAttributeValue("stroke-width", c.Shape is "plain" or "symbol" ? 0 : c.Weight);
            if (c.Pressure != null)
            {
                shape.SetAttributeValue("fill", Paint(c.Color));
                shape.SetAttributeValue("stroke", "none");
            }
            if (c.IsHighlighter) shape.SetAttributeValue("opacity", .42);
            if (c.StrokeStyle != "solid") shape.SetAttributeValue("stroke-linecap", "round");
            if (c.StrokeStyle == "draw") shape.SetAttributeValue("stroke-linejoin", "round");
            if (c.Dashed && c.Weight > 0) shape.SetAttributeValue("stroke-dasharray", c.StrokeStyle == "dotted"
                ? FormattableString.Invariant($"{c.Weight * .01} {c.Weight * 2.2}") : $"{c.Weight * 2} {c.Weight * 2}");
            if (includeViewerData && (c.Text.Length > 0 || c.WebLink!=null))
            {
                shape.SetAttributeValue("data-box", FormattableString.Invariant($"{b.X} {b.Y} {b.Width} {b.Height}"));
                shape.SetAttributeValue("data-label", c.Text.Split('\n')[0]);
                if (c.WebLink is { } web) shape.SetAttributeValue("data-url",web.AbsoluteUri);
                else if (c.Type == "file") shape.SetAttributeValue("data-topic", c.Text);
            }
            root.Add(shape);
            if (c.IsLine && c.Ink.Length >= 2)
            {
                var ends = linePath!;
                void End(Point a, Point z)
                {
                    var arrow = Path(Head(a, z, c.HeadType, c.HeadSize), ClosedHead(c.HeadType));
                    arrow.SetAttributeValue("stroke", Paint(c.Color));
                    arrow.SetAttributeValue("stroke-width", c.Weight);
                    arrow.SetAttributeValue("stroke-linecap", "round");
                    arrow.SetAttributeValue("fill", ClosedHead(c.HeadType) ? Paint(c.Color) : "none");
                    root.Add(arrow);
                }
                if (c.StartArrow) End(ends[1], ends[0]);
                if (c.EndArrow) End(ends[^2], ends[^1]);
            }
            if (c.Symbol is { } key && SymbolCatalog.Path(key) is { } symbol)
            {
                var r = SymbolBox(c, b);
                root.Add(new XElement(ns + "path", new XAttribute("d", symbol),
                    new XAttribute("transform", FormattableString.Invariant($"translate({r.X} {r.Y}) scale({r.Width / 24})")),
                    new XAttribute("fill", SymbolCatalog.Logo(key) != null ? c.SymbolColor : "none"), new XAttribute("stroke", c.SymbolColor),
                    new XAttribute("fill-rule", "evenodd"), new XAttribute("stroke-width", c.SymbolWeight),
                    new XAttribute("stroke-linejoin", "round"), new XAttribute("stroke-linecap", "round")));
            }
            if (c.Shape is "entity" or "class")
            {
                var divider = Path([new(b.Left, b.Top + 36), new(b.Right, b.Top + 36)]);
                divider.SetAttributeValue("stroke", Paint(c.Color));
                root.Add(divider);
            }
            if (c.Type == "file" && image?.Invoke(c.Text) is { } png)
            {
                var img = Box("image", b);
                img.SetAttributeValue(xlink + "href", "data:image/png;base64," + Convert.ToBase64String(png));
                root.Add(img);
            }
            else foreach (var line in Lines(c, b))
            {
                Label(line.Text, line.At, line.Bold);
                FormatLabel(c, line.Text, line.At);
            }
            if (c.Transformed)
            {
                foreach (var element in root.Elements())
                {
                    var m = c.MatrixFor(b);
                    if (c.KeepLabelReadable && element.Name.LocalName is "text" or "line") m = c.Unflip(b) * m;
                    string transform = FormattableString.Invariant($"matrix({m.M11} {m.M12} {m.M21} {m.M22} {m.M31} {m.M32})");
                    element.SetAttributeValue("transform", (transform + " " + (string?)element.Attribute("transform")).TrimEnd());
                    if (element.Attribute("data-box") != null)
                    {
                        var v = c.VisualBox;
                        element.SetAttributeValue("data-box", FormattableString.Invariant($"{v.X} {v.Y} {v.Width} {v.Height}"));
                    }
                }
            }
            if (includeViewerData && c.Layer != "")
                foreach (var element in root.Elements()) element.SetAttributeValue("data-layer", c.Layer);
            FlushObject();
        }
        writer.WriteEndElement();
        writer.Flush();
        return output.Append('\n').ToString();
    }
}
