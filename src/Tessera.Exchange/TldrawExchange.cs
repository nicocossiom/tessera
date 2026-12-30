using Avalonia;
using System.Text.Json.Nodes;

namespace Tessera.Exchange;

public static partial class DrawingExchange
{
    static string EncodeInk(Point[] points, Point origin, double[]? pressure = null)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        for (int i = 0; i < points.Length; i++)
        {
            var d = points[i] - (i == 0 ? origin : points[i - 1]);
            if (i == 0) { writer.Write((float)d.X); writer.Write((float)d.Y); }
            else { writer.Write((Half)d.X); writer.Write((Half)d.Y); }
            if (pressure != null)
            {
                if (i == 0) writer.Write((float)pressure[0]);
                else writer.Write((Half)(pressure[i] - pressure[i - 1]));
            }
        }
        return Convert.ToBase64String(buffer.ToArray());
    }
    static IEnumerable<Point> DecodeInk(JsonObject props, List<double> pressure)
    {
        foreach (var segment in Items(props["segments"]))
        {
            if (segment["points"] is JsonArray pts)
            {
                foreach (var pt in pts) yield return XY(pt!);
                continue;
            }
            using var stream = new MemoryStream(Convert.FromBase64String(S(segment, "path")));
            using var reader = new BinaryReader(stream);
            Point point = default;
            double z = 0;
            while (stream.Position < stream.Length)
            {
                bool first = stream.Position == 0;
                double Value() => first ? reader.ReadSingle() : (double)reader.ReadHalf();
                point += new Point(Value(), Value());
                if (N(segment, "dim", 3) == 3) { z += Value(); pressure.Add(Math.Clamp(z, 0, 1)); }
                yield return new Point(point.X * N(props, "scaleX", 1), point.Y * N(props, "scaleY", 1));
            }
        }
    }

    public static string Tldraw(Board board, bool clipboard = false, Func<string, byte[]?>? image = null, Func<Card, byte[]?>? symbol = null, bool darkPaper = false)
    {
        // Version vector from createTLSchema().serialize() in @tldraw/tlschema 5.7.0.
        using var stream = typeof(DrawingExchange).Assembly.GetManifestResourceStream("Tessera.Exchange.TldrawSchema.json")!;
        var schema = JsonNode.Parse(stream);
        static string ShapeId(string id) => id.StartsWith("shape:", StringComparison.Ordinal) ? id : "shape:" + id;
        var shapes = new List<JsonObject>(); var bindings = new List<JsonObject>(); var assets = new List<JsonObject>();
        static string Index(int n) => "g" + n.ToString("D7", System.Globalization.CultureInfo.InvariantCulture);
        var parts = Parts(board, image, symbol, darkPaper).ToList();
        var groups = parts.Where(p => p.Group != "").GroupBy(p => p.Group).Where(g => g.Count() > 1).ToDictionary(g => g.Key, g => "shape:" + Id());
        foreach (var groupId in groups.Values)
            shapes.Add(Obj(new
            {
                id = groupId,
                typeName = "shape",
                type = "group",
                x = 0,
                y = 0,
                rotation = 0,
                index = Index(shapes.Count),
                parentId = "page:main",
                isLocked = false,
                opacity = 1,
                meta = new { },
                props = new { }
            }));
        foreach (var p in parts)
        {
            string id = ShapeId(p.Id);
            var w = p.Box.Width; var h = p.Box.Height;
            var at = p.Path.Length > 0 ? p.Path[0] : p.Box.Center + Matrix.CreateRotation(p.Angle).Transform(new Point(-w / 2, -h / 2));
            string color = Nearest(p.Shape == "plain" && p.TextColor != "" ? p.TextColor : p.Color);
            string size = p.Size switch { <= 20 => "s", <= 24 => "m", <= 29 => "l", _ => "xl" };
            string dash = p.Dash, fill = "none";
            if (p.Fill != "transparent" && p.Shape is not ("ink" or "plain" or "line"))
            {
                var target = Composite(p.Fill, p.Opacity);
                // tldraw ties the border and fill to one hue. Fit both, keeping the outline recognizable.
                var best = Palette.Keys.SelectMany(key => new[] { "solid", "fill", "semi" }.Select(mode => (key, mode)))
                    .MinBy(x => Distance(p.Color, Palette[x.key]) + 1.4 * Distance(target, TlFill(x.key, x.mode)));
                (color, fill) = best;
                if (p.Tone != null && p.Opacity == 100) (color, fill) = (p.Tone, darkPaper ? "fill" : "solid");
            }
            var labelColor = Nearest(p.TextColor);
            if (fill != "none" && (Distance(Palette[labelColor], TlFill(color, fill)) < 12000 || labelColor == "white" && !BoardPalette.DarkColor(TlFill(color, fill))))
                labelColor = BoardPalette.DarkColor(TlFill(color, fill)) ? "white" : "black";
            double textShift = 0;
            string font = p.Font switch { "Consolas" or "Courier New" => "mono", "Georgia" or "Times New Roman" => "serif", "Segoe Print" or "Comic Sans MS" => "draw", _ => "sans" };
            string align = p.Align switch { "left" => "start", "right" => "end", _ => "middle" };
            string verticalAlign = p.Vertical switch { "top" => "start", "bottom" => "end", _ => "middle" };
            var richText = RichDocument(p.Text);
            string type = "geo";
            var geo = p.Shape switch { "ellipse" or "diamond" or "triangle" or "hexagon" or "star" or "trapezoid" or "pentagon" or "octagon" => p.Shape, _ => "rectangle" };
            var props = Obj(new { geo, w, h, color, labelColor, fill, dash, size, font, align, verticalAlign, richText, url = p.Url, growY = 0, scale = 1, flipX = false, flipY = false });
            if (p.Shape == "plain")
            {
                var textHeight = p.Text.Split('\n').Length * p.Size * 1.35;
                textShift = p.Vertical switch { "top" => 0, "bottom" => h - textHeight, _ => (h - textHeight) / 2 };
                at += Matrix.CreateRotation(p.Angle).Transform(new Point(0, textShift));
                type = "text"; props = Obj(new { color, size, font, textAlign = align, w, richText, scale = 1, autoSize = false });
            }
            else if (p.Shape == "sticky" && Math.Abs(w - h) < .01 && p.Fill != "transparent" && p.Opacity == 100)
            {
                type = "note";
                // Prefer a similar hue when the source is a lighter tint than any SDK note.
                var target = Avalonia.Media.Color.Parse(p.Fill);
                color = Colors.MinBy(pair =>
                {
                    var note = Avalonia.Media.Color.Parse(pair.Value.Note);
                    double r = target.R - note.R, g = target.G - note.G, b = target.B - note.B;
                    double lightness = (r + g + b) / 3;
                    return r*r + g*g + b*b - 2*lightness*lightness;
                }).Key;
                var scale = w / 200;
                size = (p.Size / scale) switch { <= 20 => "s", <= 24 => "m", <= 29 => "l", _ => "xl" };
                props = Obj(new { color, richText, size, font, align, verticalAlign, labelColor, growY = 0,
                    fontSizeAdjustment = 1, url = p.Url, scale, textLastEditedBy = (string?)null });
            }
            else if (p.Shape == "frame") { type = "frame"; props = Obj(new { w, h, color, name = p.Text }); }
            else if (p.Shape == "image")
            {
                type = "image"; var assetId = "asset:" + p.Id;
                assets.Add(Obj(new { typeName = "asset", id = assetId, type, meta = new { }, props = new { w, h, name = "image.png", isAnimated = false, mimeType = "image/png", src = p.Image } }));
                props = Obj(new { w, h, playing = true, url = p.Url, assetId, crop = (string?)null, flipX = false, flipY = false, altText = "" });
            }
            else if (p.Highlighter && p.Path.Length > 0)
            {
                type = "highlight";
                props = Obj(new
                {
                    color,
                    size,
                    isComplete = true,
                    isPen = p.Pressure != null,
                    scale = 1,
                    scaleX = 1,
                    scaleY = 1,
                    segments = new[] { new { type = "free", dim = p.Pressure == null ? 2 : 3, path = EncodeInk(p.Path, at, p.Pressure) } }
                });
            }
            else if (p.Shape == "line" && p.Path.Length >= 2 && p.From == "" && !p.Start && !p.End && p.Text == "")
            {
                type = "line";
                var points = new JsonObject();
                for (int i = 0; i < p.Path.Length; i++)
                {
                    var v = p.Path[i] - at;
                    points[Index(i)] = Obj(new { id = Index(i), index = Index(i), x = v.X, y = v.Y });
                }
                props = Obj(new { color, dash, size, spline = p.Spline ? "cubic" : "line", points, scale = 1 });
            }
            else if (p.Shape == "ink" && p.Path.Length > 0)
            {
                type = "draw"; props = Obj(new
                {
                    color,
                    fill = "none",
                    dash,
                    size,
                    isComplete = true,
                    isClosed = false,
                    isPen = p.Pressure != null,
                    scale = 1,
                    scaleX = 1,
                    scaleY = 1,
                    segments = new[] { new { type = "free", dim = p.Pressure == null ? 2 : 3, path = EncodeInk(p.Path, at, p.Pressure) } }
                });
            }
            else if (p.Shape == "line" && p.Path.Length > 0)
            {
                type = "arrow";
                var chord = p.Path[^1] - at;
                var length = ((Vector)chord).Length;
                var mid = p.Path[p.Path.Length / 2] - at;
                double bend = p.Spline && length > .001 ? (mid.Y * chord.X - mid.X * chord.Y) / length : 0;
                props = Obj(new
                {
                    kind = p.Elbow ? "elbow" : "arc",
                    color,
                    labelColor,
                    fill = "none",
                    dash,
                    size,
                    arrowheadStart = p.Start ? "arrow" : "none",
                    arrowheadEnd = p.End ? "arrow" : "none",
                    font,
                    start = Vec(default),
                    end = Vec(p.Path[^1] - at),
                    bend,
                    richText,
                    labelPosition = .5,
                    scale = 1,
                    elbowMidPoint = .5
                });
                void Bind(string target, string terminal, string side)
                {
                    if (target == "") return;
                    bindings.Add(Obj(new
                    {
                        typeName = "binding",
                        id = "binding:" + Id(),
                        type,
                        fromId = id,
                        toId = ShapeId(target),
                        meta = new { },
                        props = new { terminal, normalizedAnchor = Vec(Anchor(side)), isExact = false, isPrecise = true, snap = "edge" }
                    }));
                }
                Bind(p.From, "start", p.StartSide); Bind(p.To, "end", p.EndSide);
            }
            shapes.Add(Obj(new
            {
                id,
                typeName = "shape",
                type,
                x = at.X,
                y = at.Y,
                rotation = p.Angle,
                index = Index(shapes.Count),
                parentId = groups.GetValueOrDefault(p.Group, "page:main"),
                isLocked = false,
                opacity = 1,
                meta = new { studio = new { transfer = p.Transfer, color, labelColor, fill, size, font, textShift, boxHeight = h, vertical = p.Vertical, family = p.Font, opacity = p.Opacity, stroke = p.Color, background = p.Fill, text = p.TextColor, fontSize = p.Size, weight = p.Weight } },
                props
            }));
        }
        if (clipboard)
        {
            var other = Obj(new { shapes, bindings, schema, rootShapeIds = shapes.Where(s => S(s, "parentId") == "page:main").Select(s => S(s, "id")) });
            var payload = Obj(new { type = "application/tldraw", kind = "content", version = 3, data = new { assets, otherCompressed = ClipboardCompression.Pack(other.ToJsonString()) } });
            return "<div data-tldraw>" + payload.ToJsonString() + "</div>";
        }
        var records = new List<JsonObject>{Obj(new {typeName="document",id="document:document",gridSize=10,name="",meta=new {}}),
            Obj(new {typeName="page",id="page:main",name="Page 1",index="a1",meta=new {}})};
        records.AddRange(assets); records.AddRange(shapes); records.AddRange(bindings);
        return Obj(new { tldrawFileFormatVersion = 1, schema, records }).ToJsonString();
    }

    static JsonObject RichDocument(string source)
    {
        IEnumerable<JsonObject> Runs(string line)
        {
            int at = 0;
            foreach (System.Text.RegularExpressions.Match m in Scene.Inline.Matches(line))
            {
                if (m.Index > at) yield return Obj(new { type = "text", text = line[at..m.Index] });
                var mark = m.Groups[1].Value switch { "**" => "bold", "__" => "underline", _ => "italic" };
                yield return Obj(new { type = "text", text = m.Groups[2].Value, marks = new[] { new { type = mark } } });
                at = m.Index + m.Length;
            }
            if (at < line.Length) yield return Obj(new { type = "text", text = line[at..] });
        }
        return Obj(new { type = "doc", content = source.Split('\n').Select(line => new { type = "paragraph", attrs = new { dir = "auto" }, content = Runs(line) }) });
    }

    static string Rich(JsonNode? n)
    {
        if (n == null) return "";
        var type = S(n, "type");
        if (type == "text")
        {
            var mark = Items(n["marks"]).Select(m => S(m, "type") switch { "bold" => "**", "italic" => "~", "underline" => "__", _ => "" }).FirstOrDefault(m => m != "") ?? "";
            return mark + S(n, "text") + mark;
        }
        if (type == "hardBreak") return "\n";
        var children = Items(n["content"]).Select(Rich);
        if (type == "bulletList") return string.Join("\n", children.Select(line => "• " + line));
        if (type == "orderedList") return string.Join("\n", children.Select((line, i) => $"{i + (int)N(n["attrs"], "start", 1)}. {line}"));
        return string.Join(type == "doc" ? "\n" : "", children);
    }
    public static Board ReadTldraw(string data, Func<string, string?>? saveImage = null)
    {
        JsonObject[] records;
        int marker = data.IndexOf("<div data-tldraw", StringComparison.Ordinal);
        if (marker >= 0)
        {
            var start = data.IndexOf('>', marker) + 1;
            var json = System.Net.WebUtility.HtmlDecode(data[start..data.IndexOf("</div>", start, StringComparison.Ordinal)]);
            if (!json.TrimStart().StartsWith('{')) json = ClipboardCompression.Unpack(json.Trim());
            var envelope = JsonNode.Parse(json)!;
            if (S(envelope, "type") != "application/tldraw") throw new InvalidDataException("Invalid tldraw clipboard.");
            var packet = envelope["data"]!;
            var content = packet is JsonObject && packet["otherCompressed"] != null ? JsonNode.Parse(ClipboardCompression.Unpack(S(packet, "otherCompressed")))! : packet;
            records = [.. Items(content["shapes"]), .. Items(content["bindings"]), .. Items(packet["assets"] ?? content["assets"])];
        }
        else
        {
            var root = JsonNode.Parse(data)!;
            if (root["document"]?["pages"] is JsonObject pages) return ReadPages(pages, saveImage);
            if (root["records"] is not JsonArray) throw new InvalidDataException("Missing tldraw records.");
            records = Items(root["records"]);
        }
        var all = records.ToDictionary(r => S(r, "id"));
        var links = records.Where(r => S(r, "typeName") == "binding").ToLookup(r => S(r, "fromId"));
        var parts = new List<Part>();
        foreach (var r in records.Where(r => S(r, "typeName") == "shape" && S(r, "type") != "group"))
        {
            var props = r["props"]!.AsObject(); string type = S(r, "type");
            var origin = XY(r); double angle = N(r, "rotation");
            string group = "";
            var parent = S(r, "parentId");
            for (int i = 0; all.TryGetValue(parent, out var outer) && S(outer, "typeName") == "shape"; i++)
            {
                if (i > 100) throw new InvalidDataException();
                group = parent;
                origin = XY(outer) + Matrix.CreateRotation(N(outer, "rotation")).Transform(origin);
                angle += N(outer, "rotation"); parent = S(outer, "parentId");
            }
            Point World(Point v) => origin + Matrix.CreateRotation(angle).Transform(v);
            int step = S(props, "size") switch { "m" => 1, "l" => 2, "xl" => 3, _ => 0 };
            var size = (type switch { "text" => new[] { 18, 24, 36, 44 }, "arrow" => new[] { 18, 20, 24, 28 }, _ => new[] { 18, 22, 26, 32 } })[step];
            var text = props["richText"] != null ? Rich(props["richText"]) : S(props, "text", S(props, "name"));
            var half = new Point(N(props, "w", 200), N(props, "h", type == "text" ? size * 1.35 * text.Split('\n').Length : 200) + N(props, "growY")) / 2;
            var noteScale = type == "note" ? N(props, "scale", 1) : 1;
            if (type == "note") half *= noteScale;
            var color = Palette.GetValueOrDefault(S(props, "color"), "#1d1d1d");
            var p = new Part
            {
                Id = S(r, "id"),
                Page = marker >= 0 ? "" : parent,
                Highlighter = type == "highlight",
                Group = group,
                Text = text,
                Angle = angle,
                Size = size * noteScale,
                Color = color,
                Shape = type switch { "geo" => S(props, "geo"), "note" => "sticky", "text" => "plain", "arrow" or "line" => "line", "draw" or "highlight" => "ink", "frame" or "image" => type, _ => "rectangle" },
                Box = new Rect(World(half) - half, new Size(half.X * 2, half.Y * 2)),
                Dash = S(props, "dash", "solid"),
                TextColor = Palette.GetValueOrDefault(S(props, "labelColor"), color),
                Fill = TlFill(S(props, "color"), type == "note" ? "note" : S(props, "fill", "none")),
                Font = S(props, "font") switch { "mono" => "Consolas", "serif" => "Georgia", "draw" => "Segoe Print", _ => "Segoe UI" },
                Vertical = S(props, "verticalAlign") switch { "start" => "top", "end" => "bottom", _ => "middle" },
                Weight = new[] { 2, 3.5, 5, 10 }[step],
                Align = S(props, "align", S(props, "textAlign")) switch { "start" => "left", "end" => "right", _ => "center" }
            };
            if (r["meta"]?["studio"] is JsonObject style)
            {
                if (type == "text" && style["boxHeight"] != null)
                {
                    var height = N(style, "boxHeight");
                    var offset = N(style, "textShift");
                    var center = World(new Point(half.X, height / 2 - offset));
                    p.Box = new Rect(center.X - half.X, center.Y - height / 2, half.X * 2, height);
                    p.Vertical = S(style, "vertical", "middle");
                }
                if (S(style, "color") == S(props, "color"))
                {
                    p.Color = S(style, "stroke", p.Color);
                    if (type == "note" || S(style, "fill") == S(props, "fill"))
                    {
                        p.Fill = S(style, "background", p.Fill);
                        p.Opacity = (int)Math.Clamp(N(style, "opacity", 100), 0, 100);
                    }
                }
                if (type == "text" ? S(style, "color") == S(props, "color") : S(style, "labelColor") == S(props, "labelColor"))
                    p.TextColor = S(style, "text", p.TextColor);
                if (S(style, "font") == S(props, "font"))
                {
                    p.Font = S(style, "family", p.Font);
                }
                if (S(style, "size") == S(props, "size"))
                {
                    p.Size = N(style, "fontSize", p.Size);
                    p.Weight = N(style, "weight", p.Weight);
                }
            }
            if (type == "image" && all.TryGetValue(S(props, "assetId"), out var asset)) p.Image = S(asset["props"], "src");
            p.Restore(r["meta"]?["studio"]?["transfer"], S(props, "url"));
            if (type == "arrow")
            {
                p.Start = S(props, "arrowheadStart", "none") != "none"; p.End = S(props, "arrowheadEnd") != "none";
                p.Elbow = S(props, "kind") == "elbow";
                // Some tldraw documents store the binding on the terminal itself.
                p.From = S(props["start"], "boundShapeId");
                p.To = S(props["end"], "boundShapeId");
                Point Terminal(string name, string target)
                {
                    if (target.Length == 0 || !all.TryGetValue(target, out var bound)) return World(XY(props[name]!));
                    var shape = bound["props"]!;
                    var anchor = XY(props[name]!["normalizedAnchor"]!);
                    return XY(bound) + new Point(anchor.X * N(shape, "w"), anchor.Y * N(shape, "h"));
                }
                p.Path = [Terminal("start", p.From), Terminal("end", p.To)];
                var chord = p.Path[1] - p.Path[0];
                var length = ((Vector)chord).Length;
                var bend = N(props, "bend");
                if (!p.Elbow && length > .001 && Math.Abs(bend) > .001)
                {
                    var mid = (p.Path[0] + p.Path[1]) / 2 + new Point(-chord.Y, chord.X) * (bend / length);
                    p.Path = [p.Path[0], mid, p.Path[1]];
                    p.Spline = true;
                }
                foreach (var link in links[p.Id])
                {
                    var v = XY(link["props"]!["normalizedAnchor"]!);
                    var side = v.X == 0 ? "left" : v.X == 1 ? "right" : v.Y == 0 ? "top" : v.Y == 1 ? "bottom" : "";
                    if (S(link["props"], "terminal") == "start") { p.From = S(link, "toId"); p.StartSide = side; }
                    else { p.To = S(link, "toId"); p.EndSide = side; }
                }
            }
            if (type == "line") p.Spline = S(props, "spline") == "cubic";
            if (type == "line" && props["points"] is JsonObject points) p.Path = points.Select(k => k.Value!).OrderBy(v => S(v, "index"), StringComparer.Ordinal).Select(v => World(XY(v))).ToArray();
            if (type is "draw" or "highlight")
            {
                var pressure = new List<double>();
                p.Path = DecodeInk(props, pressure).Select(World).ToArray();
                if ((bool?)props["isPen"] == true) p.Pressure = pressure.ToArray();
            }
            if (p.Path.Length > 0) p.Angle = 0;
            parts.Add(p);
        }
        return BuildPages(parts, saveImage);
    }

    static Board ReadPages(JsonObject pages, Func<string, string?>? saveImage)
    {
        static Point Pair(JsonNode? n) => n is JsonArray { Count: >= 2 } pair
            ? new Point((double)pair[0]!, (double)pair[1]!) : default;
        var parts = new List<Part>();
        foreach (var (pageId, page) in pages)
        {
            if (page?["shapes"] is not JsonObject shapes) continue;
            foreach (var (id, shape) in shapes.OrderBy(x => N(x.Value, "childIndex")))
            {
                var type = S(shape, "type");
                if (type is not ("rectangle" or "ellipse" or "triangle" or "arrow" or "text" or "sticky"))
                    throw new InvalidDataException($"Unsupported tldraw page shape: {type}");
                var at = Pair(shape!["point"]);
                var size = Pair(shape["size"]);
                var style = shape["style"];
                string tone = S(style, "color");
                var item = new Part
                {
                    Id = id, Page = pageId, Text = S(shape, "label", S(shape, "text")),
                    Shape = type switch { "text" => "plain", "arrow" => "line", _ => type },
                    Box = new Rect(at, new Size(Math.Max(1, size.X), Math.Max(1, size.Y))),
                    Angle = N(shape, "rotation"), Color = Palette.GetValueOrDefault(tone, "#1d1d1d"),
                    Fill = (bool?)style?["isFilled"] == true ? TlFill(tone, "solid") : "transparent",
                    Dash = S(style, "dash", "solid")
                };
                if (type == "arrow")
                {
                    var handles = shape["handles"]!;
                    Point Handle(string name) => at + Pair(handles[name]?["point"]);
                    string Bound(string name)
                    {
                        var binding = page["bindings"]?[S(handles[name], "bindingId")];
                        return S(binding, "fromId") == id ? S(binding, "toId") : "";
                    }
                    item.From = Bound("start"); item.To = Bound("end");
                    item.Spline = handles["bend"] != null && Math.Abs(N(shape, "bend")) > .001;
                    item.Path = item.Spline ? [Handle("start"), Handle("bend"), Handle("end")] : [Handle("start"), Handle("end")];
                    item.PreserveEnds = true;
                    item.Start = shape["decorations"]?["start"] != null;
                    item.End = shape["decorations"]?["end"] != null;
                }
                parts.Add(item);
            }
        }
        return BuildPages(parts, saveImage);
    }

    static Board BuildPages(List<Part> parts, Func<string, string?>? saveImage)
    {
        // Pages have independent coordinates. Keep their contents apart on the infinite canvas.
        double? next = null;
        foreach (var page in parts.GroupBy(p => p.Page))
        {
            var xs = page.SelectMany(p => p.Path.Length > 0 ? p.Path.Select(v => v.X) : new[] { p.Box.Left, p.Box.Right }).ToArray();
            double shift = next.HasValue ? next.Value - xs.Min() : 0;
            next = xs.Max() + shift + 160;
            if (shift == 0) continue;
            foreach (var part in page)
            {
                part.Box = part.Box.Translate(new Vector(shift, 0));
                part.Path = part.Path.Select(v => v + new Point(shift, 0)).ToArray();
            }
        }
        return Build(parts, saveImage);
    }
}
