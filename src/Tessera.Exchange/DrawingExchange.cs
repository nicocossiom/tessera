using Tessera.Symbols;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tessera.Exchange;

public static partial class DrawingExchange
{
    public static byte[]? SymbolPng(Card card)
    {
        if (card.Symbol is not { } key || SymbolCatalog.Path(key) is not { } path) return null;
        using var bitmap = new RenderTargetBitmap(new PixelSize(256, 256));
        using (var dc = bitmap.CreateDrawingContext())
        {
            using var transform = dc.PushTransform(Matrix.CreateTranslation(1, 1) * Matrix.CreateScale(256d / 26, 256d / 26));
            var color = Brush.Parse(card.SymbolColor);
            dc.DrawGeometry(SymbolCatalog.Logo(key) != null ? color : null, card.SymbolWeight == 0 ? null : new Pen(color, card.SymbolWeight, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Geometry.Parse(path));
        }
        using var buffer = new MemoryStream();
        bitmap.Save(buffer, PngBitmapEncoderOptions.Default);
        return buffer.ToArray();
    }
    static JsonObject Obj(object value) => JsonSerializer.SerializeToNode(value)!.AsObject();
    static string S(JsonNode? n, string key, string fallback = "") => n?[key]?.ToString() ?? fallback;
    static double N(JsonNode? n, string key, double fallback = 0) => (double?)n?[key] ?? fallback;
    static Point XY(JsonNode n) => new(N(n, "x"), N(n, "y"));
    static object Vec(Point p) => new { x = p.X, y = p.Y };
    static string Id() => Guid.NewGuid().ToString("N");
    static JsonObject[] Items(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>().ToArray();
    // tldraw 5.7 default light theme. The solid fill uses a tint, semi uses the paper color.
    static readonly Dictionary<string, (string Stroke, string Tint, string Note)> Colors = new()
    {
        ["black"] = ("#1d1d1d", "#e8e8e8", "#FCE19C"),
        ["blue"] = ("#4465e9", "#dce1f8", "#8AA3FF"),
        ["green"] = ("#099268", "#d3e9e3", "#6FC896"),
        ["grey"] = ("#9fa8b2", "#eceef0", "#C0CAD3"),
        ["light-blue"] = ("#4ba1f1", "#ddedfa", "#9BC4FD"),
        ["light-green"] = ("#4cb05e", "#dbf0e0", "#98D08A"),
        ["light-red"] = ("#f87777", "#f4dadb", "#F7A5A1"),
        ["light-violet"] = ("#e085f4", "#f5eafa", "#DFB0F9"),
        ["orange"] = ("#e16919", "#f8e2d4", "#FAA475"),
        ["red"] = ("#e03131", "#f4dadb", "#FC8282"),
        ["violet"] = ("#ae3ec9", "#ecdcf2", "#DB91FD"),
        ["yellow"] = ("#f1ac4b", "#f9f0e6", "#FED49A"),
        ["white"] = ("#FFFFFF", "#f5f5f5", "#FFFFFF"),
    };
    static readonly Dictionary<string, string> Palette = Colors.ToDictionary(k => k.Key, k => k.Value.Stroke);
    static string TlFill(string key, string fill)
    {
        var c = Colors.GetValueOrDefault(key, Colors["black"]);
        return fill switch { "none" => "transparent", "semi" => "#fcfffe", "fill" => c.Stroke, "note" => c.Note, _ => c.Tint };
    }
    static double Distance(string a, string b)
    {
        if (!Avalonia.Media.Color.TryParse(a, out var x) || !Avalonia.Media.Color.TryParse(b, out var y)) return double.MaxValue;
        return 2 * Math.Pow(x.R - y.R, 2) + 4 * Math.Pow(x.G - y.G, 2) + Math.Pow(x.B - y.B, 2);
    }
    static string Nearest(string hex) => Palette.MinBy(k => Distance(hex, k.Value)).Key;
    static string Composite(string hex, int opacity)
    {
        if (opacity >= 100 || !Avalonia.Media.Color.TryParse(hex, out var c)) return hex;
        int Mix(int v) => (v * opacity + 255 * (100 - opacity) + 50) / 100;
        return $"#{Mix(c.R):X2}{Mix(c.G):X2}{Mix(c.B):X2}";
    }

    sealed class Part
    {
        public string Id = "", Shape = "", Text = "", Color = "#1d1d1d", Fill = "transparent", Dash = "solid", Group = "", Align = "center", TextColor = "", Image = "";
        public string From = "", To = "", StartSide = "", EndSide = "";
        public int Opacity = 100;
        public int? Radius;
        public string Font = "Segoe UI", Vertical = "middle";
        public double Angle, Weight = 2, Size = 16, LineHeight = 1.25;
        public bool Start, End, Elbow, Highlighter, Spline, PreserveEnds;
        public string? SourcePaper;
        public string Page = "", Layer = "", Url = "", Icon = "", Owner = "", Placement = "", IconColor = "";
        public int LayerOrder, IconSize, IconWeight, Stack;
        public string OriginalId = "";
        public string[]? LayerNames;
        public bool IsLink, SyntheticGroup;
        public object Transfer => new
        {
            layers = LayerNames,
            radius = Radius,
            original = Id,
            stack = Stack,
            layer = Layer,
            order = LayerOrder,
            icon = Icon,
            owner = Owner,
            placement = Placement,
            iconColor = IconColor,
            iconWeight = IconWeight,
            iconSize = IconSize,
            sticky = Shape == "sticky",
            isLink = IsLink,
            syntheticGroup = SyntheticGroup,
            digest = Icon != "" && Image != "" ? Digest(Image) : ""
        };
        static string Digest(string data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data)));
        public void Restore(JsonNode? metadata, string url)
        {
            Url = Card.WebUri(url)?.AbsoluteUri ?? "";
            if (metadata is not JsonObject m) return;
            if (Shape == "rectangle" && (bool?)m["sticky"] == true) Shape = "sticky";
            Layer = S(m, "layer");
            if (m["radius"] != null) Radius = (int)Math.Clamp(N(m, "radius"), 0, 5000000);
            if (m["layers"] is JsonArray layers) LayerNames = layers.Select(x => x?.ToString() ?? "").ToArray();
            Stack = (int)N(m, "stack");
            OriginalId = S(m, "original");
            LayerOrder = (int)N(m, "order");
            SyntheticGroup = (bool?)m["syntheticGroup"] == true;
            IsLink = (bool?)m["isLink"] == true;
            if (IsLink && Url != "") { Shape = "link"; Text = Url; }
            if (Shape != "image" || Image == "" || S(m, "icon") == "" || SymbolCatalog.Path(S(m, "icon")) == null || S(m, "digest") != Digest(Image)) return;
            Shape = "symbol"; Icon = S(m, "icon"); Owner = S(m, "owner"); Placement = S(m, "placement");
            IconColor = S(m, "iconColor"); IconSize = (int)N(m, "iconSize"); IconWeight = (int)N(m, "iconWeight");
        }
        public Rect Box;
        public Point[] Path = [], Polygon = [];
        public string? Tone;
        public double[]? Pressure;
    }
    static IEnumerable<Part> Parts(Board board, Func<string, byte[]?>? image, Func<Card, byte[]?>? symbol, bool darkPaper)
    {
        var layers = board.Layers.Select((name, i) => (name, i)).ToDictionary(x => x.name, x => x.i);
        long embeddedBytes = 0;
        var cards = board.Cards.ToDictionary(c => c.Id);
        Part Describe(Card c) => new()
        {
            Id = c.Id,
            Shape = c.IsLine ? "line" : c.Shape,
            Box = c.Box,
            Text = c.Text,
            Angle = c.Rotation * Math.PI / 180,
            Color = BoardPalette.DisplayOutline(c, darkPaper),
            Opacity = c.FillOpacity,
            Radius = c.SupportsRadius ? c.CornerRadius : null,
            Font = c.Font,
            LineHeight = c.LineHeight,
            Vertical = c.VerticalAlign,
            Fill = c.FillOpacity == 0 ? "transparent" : BoardPalette.DisplayFill(c, darkPaper),
            TextColor = c.TextColor ?? (c.IsLine || c.Shape == "plain" || c.FillOpacity < 40 ? "#20232B" : (BoardPalette.DarkColor(Composite(BoardPalette.DisplayFill(c, darkPaper), c.FillOpacity)) ? "#FAFAFA" : "#20232B")),
            Layer = c.Layer,
            LayerOrder = layers.GetValueOrDefault(c.Layer),
            Group = c.Group ?? "",
            Url = c.WebLink?.AbsoluteUri ?? "",
            IsLink = c.Type == "link",
            Weight = c.Weight,
            Size = c.FontSize,
            Dash = c.StrokeStyle,
            Align = c.Align,
            Highlighter = c.IsHighlighter,
            Start = c.StartArrow,
            End = c.EndArrow,
            Spline = c.Style("route") == "spline",
            Elbow = c.Style("route") == "elbow"
        };
        int stack = 0;
        foreach (var c in board.Cards)
        {
            var p = Describe(c);
            p.Stack = stack++;
            if (p.Stack == 0 && (board.MainRemoved || layers.Count > 1)) p.LayerNames = layers.Keys.ToArray();
            if (c.Style("fill") == null)
                p.Tone = c.Color switch { "1" => "red", "2" => "orange", "3" => "yellow", "4" => "green", "5" => "blue", "6" => "violet", _ => null };
            if (c.Shape is not ("ink" or "diamond")) p.Polygon = Scene.Outline(c, c.Box);
            if (c.Shape == "ink")
            {
                p.Pressure = c.Pressure;
                p.Path = Scene.Outline(c, c.Box).Select(c.Global).ToArray();
                p.Angle = 0;
            }
            var glyph = c.Symbol != null && c.Shape != "ink" ? symbol?.Invoke(c) : null;
            Part? decoration = null;
            if (glyph != null)
            {
                var icon = p;
                if (c.Shape != "symbol")
                {
                    if (p.Group == "") { p.Group = Id(); p.SyntheticGroup = true; }
                    var r = Scene.SymbolBox(c, c.Box);
                    icon = decoration = new Part
                    {
                        Id = Id(),
                        Owner = p.Id,
                        Group = p.Group,
                        SyntheticGroup = p.SyntheticGroup,
                        Layer = p.Layer,
                        LayerOrder = p.LayerOrder,
                        Shape = "image",
                        Angle = p.Angle,
                        Box = r.Translate((Vector)(c.Global(r.Center) - r.Center)),
                        Image = "data:image/png;base64," + Convert.ToBase64String(glyph)
                    };
                    embeddedBytes += glyph.Length;
                    if (embeddedBytes > 48_000_000) throw new InvalidDataException("Embedded images exceed 48 MB.");
                }
                icon.Icon = c.Symbol!; icon.IconSize = c.SymbolSize; icon.IconWeight = (int)Math.Round(c.SymbolWeight * 10);
                icon.IconColor = c.SymbolColor; icon.Placement = c.Placement;
            }
            var asset = c.Shape == "symbol" ? glyph : c.Type == "file" ? image?.Invoke(c.Text) : null;
            if (asset is { } bytes)
            {
                if ((embeddedBytes += bytes.Length) > 48_000_000) throw new InvalidDataException("Embedded images exceed 48 MB.");
                p.Image = "data:image/png;base64," + Convert.ToBase64String(bytes);
                p.Text = ""; p.Shape = "image";
            }
            yield return p;
            if (decoration != null) yield return decoration;
        }
        foreach (var e in board.Edges)
        {
            if (!cards.TryGetValue(e.FromNode, out var a) || !cards.TryGetValue(e.ToNode, out var b)) continue;
            var p = Describe(Scene.LineCard(e));
            p.From = a.Id; p.To = b.Id; p.Start = e.HasFromArrow; p.End = e.HasToArrow;
            p.StartSide = e.FromSide ?? Scene.Side(a.Box, b.Box.Center); p.EndSide = e.ToSide ?? Scene.Side(b.Box, a.Box.Center);
            p.Elbow = e.Mode == "elbow";
            p.Path = Scene.Route(e, a.Box, b.Box, a, b);
            p.Spline = e.Mode == "spline";
            if (p.Spline) p.Path = [p.Path[0], .. e.Controls, p.Path[^1]];
            yield return p;
        }
    }

    static Board Build(List<Part> parts, Func<string, string?>? saveImage)
    {
        // Only fold an icon back into its owner if they are still grouped and the placement is unchanged.
        var owners = parts.Where(p => p.OriginalId != "").ToLookup(p => (p.OriginalId, p.Group));
        var merged = new HashSet<Part>();
        foreach (var icon in parts.Where(p => p.Owner != ""))
        {
            var owner = owners[(icon.Owner, icon.Group)].FirstOrDefault();
            if (owner == null) continue;
            if (owner.Group == "" || owner.Group != icon.Group || owner == icon || owner.Icon != "" || owner.Shape is "line" or "image") continue;
            var model = Card.Create(owner.Box, "").Change(style: x => { x["symbolSize"] = icon.IconSize; x["placement"] = icon.Placement; });
            var expected = Scene.SymbolBox(model, owner.Box);
            var center = owner.Box.Center + Matrix.CreateRotation(owner.Angle).Transform(expected.Center - owner.Box.Center);
            if (((Vector)(icon.Box.Center - center)).Length > 2 || Math.Abs(icon.Box.Width - expected.Width) > 2 || Math.Abs(icon.Box.Height - expected.Height) > 2) continue;
            owner.Icon = icon.Icon; owner.IconColor = icon.IconColor; owner.IconWeight = icon.IconWeight; owner.IconSize = icon.IconSize; owner.Placement = icon.Placement;
            merged.Add(icon);
            if (owner.SyntheticGroup) owner.Group = "";
        }
        parts.RemoveAll(merged.Contains);
        var cards = new List<Card>();
        var edges = new List<Edge>();
        var targets = parts.Where(p => p.Shape != "line").ToDictionary(p => p.Id);
        static JsonArray Anchor(Part target, Point at)
        {
            var box = target.Box;
            var local = Matrix.CreateRotation(-target.Angle).Transform(at - box.Center);
            return new JsonArray(.5 + local.X / Math.Max(1, box.Width), .5 + local.Y / Math.Max(1, box.Height));
        }
        foreach (var p in parts)
        {
            bool bound = p.Shape == "line" && targets.ContainsKey(p.From) && targets.ContainsKey(p.To) && p.From != p.To;
            if (bound)
            {
                var strokeObj = Obj(new { weight = (int)p.Weight, style = p.Dash, size = (int)p.Size, textColor = p.TextColor, font = p.Font, align = p.Align });
                JsonObject? routeObj = p.Path.Length > 2 || p.Elbow || p.PreserveEnds
                    ? Obj(new { mode = p.Elbow ? "elbow" : p.Spline ? "spline" : "straight", points = p.Path.Skip(1).SkipLast(1).Take(128).Select(v => new[] { v.X, v.Y }) })
                    : null;
                if (p.PreserveEnds && p.Path.Length >= 2)
                {
                    routeObj!["fromAnchor"] = Anchor(targets[p.From], p.Path[0]);
                    routeObj["toAnchor"] = Anchor(targets[p.To], p.Path[^1]);
                }
                var edge = Edge.Create(p.From, p.To,
                    p.StartSide == "" ? null : p.StartSide,
                    p.EndSide == "" ? null : p.EndSide,
                    label: p.Text,
                    color: p.Color,
                    fromEnd: p.Start ? "arrow" : "none",
                    toEnd: p.End ? "arrow" : "none",
                    route: routeObj,
                    stroke: strokeObj,
                    id: p.Id);
                edges.Add(edge);
                continue;
            }
            if (p.Shape == "image")
            {
                var path = saveImage?.Invoke(p.Image);
                p.Shape = path == null ? "rectangle" : "file";
                p.Text = path ?? "[Image]";
            }
            var b = p.Box;
            if (p.Path.Length > 0)
            {
                var x = p.Path.Min(v => v.X); var y = p.Path.Min(v => v.Y);
                b = new Rect(x, y, Math.Max(1, p.Path.Max(v => v.X) - x), Math.Max(1, p.Path.Max(v => v.Y) - y));
            }
            if (new[] { b.X, b.Y, b.Width, b.Height, p.Angle }.Any(v => !double.IsFinite(v) || Math.Abs(v) > 10000000)) throw new InvalidDataException();
            var card = Card.Create(new Rect(b.X, b.Y, Math.Max(1, b.Width), Math.Max(1, b.Height)), p.Text, p.Shape == "line" ? "ink" : p.Shape, p.Color)
                .Change(style: ext =>
                {
                    if (p.SourcePaper != null && p.Fill.Equals(p.SourcePaper, StringComparison.OrdinalIgnoreCase))
                        ext["sourcePaper"] = p.SourcePaper;
                    if (p.Shape == "plain")
                    {
                        ext["preserveLines"] = true;
                        if (p.LineHeight != 1.25) ext["lineHeight"] = p.LineHeight;
                    }
                    if (p.Layer != "") ext["layer"] = p.Layer;
                    if (p.Url != "" && p.Shape != "link") ext["url"] = p.Url;
                    if (p.Icon != "")
                    {
                        ext["symbol"] = p.Icon; ext["symbolColor"] = p.IconColor; ext["symbolWeight"] = p.IconWeight;
                        ext["symbolSize"] = p.IconSize; ext["placement"] = p.Placement;
                    }
                    if (p.Group != "") ext["group"] = p.Group;
                    ext["rotation"] = (int)Math.Round(p.Angle * 180 / Math.PI);
                    ext["size"] = (int)Math.Round(p.Size); ext["align"] = p.Align;
                    ext["dash"] = p.Dash; ext["weight"] = (int)Math.Round(p.Weight);
                    if (p.TextColor != "") ext["textColor"] = p.TextColor;
                    ext["verticalAlign"] = p.Vertical;
                    if (p.Radius.HasValue) ext["radius"] = p.Radius.Value;
                    ext["font"] = p.Font;
                    ext["fillOpacity"] = p.Fill == "transparent" ? 0 : p.Opacity;
                    if (p.Fill != "transparent") ext["fill"] = p.Fill;
                    if (p.Pressure?.Length == p.Path.Length && p.Path.Length > 0)
                    {
                        ext["pressure"] = JsonSerializer.SerializeToNode(p.Pressure);
                        ext["dash"] = "draw";
                    }
                    if (p.Highlighter) ext["instrument"] = "highlighter";
                    if (p.Shape == "line")
                    {
                        ext["instrument"] = "line"; ext["fromEnd"] = p.Start ? "arrow" : "none"; ext["toEnd"] = p.End ? "arrow" : "none";
                        if (p.Elbow) ext["route"] = "elbow";
                        else if (p.Spline) ext["route"] = "spline";
                    }
                    if (p.Path.Length > 0) ext["points"] = JsonSerializer.SerializeToNode(p.Path.Select(v => new[] { (v.X - b.X) / b.Width, (v.Y - b.Y) / b.Height }));
                });
            cards.Add(card.Relocate(card.Box, p.Id));
        }
        var result = new Board();
        var declared = parts.FirstOrDefault(p => p.LayerNames != null)?.LayerNames;
        var order = (declared ?? []).Concat(parts.Where(p => p.Layer != "").OrderBy(p => p.LayerOrder).Select(p => p.Layer)).Distinct().ToArray();
        var positions = parts.ToDictionary(p => p.Id, p => (p.LayerOrder, p.Stack));
        var root = new JsonObject();
        if (declared != null && order.Length > 0 && !order.Contains("")) root[Board.NoMain] = 1;
        if (order.Length > 0) root[Board.LayerKey] = JsonSerializer.SerializeToNode(order);
        result.Commit(cards.OrderBy(c => positions[c.Id]).ToArray(), edges.ToArray(), root);
        return Board.Parse(result.Serialize());
    }
}
