using Avalonia;
using System.Text.Json.Nodes;

namespace Tessera.Exchange;

public static partial class DrawingExchange
{
    public static Board ReadExcalidraw(string data, Func<string, string?>? saveImage = null)
    {
        var root = JsonNode.Parse(data)!;
        var paper = S(root["appState"], "viewBackgroundColor", "#ffffff");
        var elements = Items(root["elements"]).Where(e => (bool?)e["isDeleted"] != true).ToArray();
        var ids = elements.Select(e => S(e, "id")).ToHashSet();
        var labels = elements.Where(e => S(e, "type") == "text").ToLookup(e => S(e, "containerId"));
        var parts = new List<Part>();
        foreach (var e in elements)
        {
            var id = S(e, "id"); var type = S(e, "type");
            if (type == "text" && ids.Contains(S(e, "containerId"))) continue;
            var label = labels[id].FirstOrDefault() ?? e;
            var origin = XY(e);
            var p = new Part
            {
                SourcePaper = paper,
                Id = id,
                Shape = type switch { "stickynote" => "sticky", "text" => "plain", "freedraw" => "ink", "arrow" or "line" => "line", "magicframe" => "frame", _ => type },
                Box = new Rect(origin, new Size(N(e, "width", 100), N(e, "height", 60))),
                // Excalidraw stores soft wraps in text. originalText is the input before wrapping.
                Text = S(label, "text", S(label, "originalText", S(e, "name"))).ReplaceLineEndings("\n"),
                LineHeight = Math.Clamp(N(label, "lineHeight", 1.25), .5, 4),
                Size = N(label, "fontSize", 16),
                Align = S(label, "textAlign", "center"),
                Vertical = S(label, "verticalAlign", "middle"),
                Font = (int)N(label, "fontFamily", 2) switch { 1 or 5 => "Segoe Print", 3 or 8 => "Consolas", _ => "Segoe UI" },
                TextColor = S(label, "strokeColor"),
                Angle = N(e, "angle"),
                Color = S(e, "strokeColor", "#1d1d1d"),
                Fill = S(e, "backgroundColor", "transparent"),
                Dash = S(e, "strokeStyle", "solid"),
                Weight = N(e, "strokeWidth", 2),
                Group = (e["groupIds"] as JsonArray)?.LastOrDefault()?.ToString() ?? "",
                From = S(e["startBinding"], "elementId"),
                To = S(e["endBinding"], "elementId"),
                Start = e["startArrowhead"] != null,
                End = e["endArrowhead"] != null || type == "arrow" && !e.ContainsKey("endArrowhead"),
                Elbow = (bool?)e["elbowed"] == true
            };
            if (label["customData"]?["studioText"] is JsonValue original && original.TryGetValue<string>(out var markup)
                && Scene.Inline.Replace(markup, "$2") == p.Text) p.Text = markup;
            if (e["customData"]?["studio"] is JsonObject style && S(style, "background") == p.Fill)
            {
                if (type == "text" && style["boxHeight"] != null)
                    p.Box = new Rect(p.Box.X, p.Box.Y - N(style, "textShift"), p.Box.Width, N(style, "boxHeight"));
                p.Fill = S(style, "fill", p.Fill);
                p.Opacity = (int)Math.Clamp(N(style, "opacity", 100), 0, 100);
            }
            if (type == "freedraw" && e["pressures"] is JsonArray pressures)
                p.Pressure = pressures.Select(z => Math.Clamp((double)z!, 0, 1)).ToArray();
            if (type == "image") p.Image = S(root["files"]?[S(e, "fileId")], "dataURL");
            if (p.Shape is "line" or "ink" && e["points"] is JsonArray pts)
                p.Path = pts.Select(v => origin + new Point((double)v![0]!, (double)v[1]!)).ToArray();
            if (p.Shape == "line")
            {
                p.PreserveEnds = true;
                p.Spline = !p.Elbow && p.Path.Length > 2 && e["roundness"] != null;
            }
            p.Restore(e["customData"]?["studio"]?["transfer"], S(e, "link"));
            if (type == "rectangle")
            {
                var side = Math.Min(p.Box.Width, p.Box.Height);
                p.Radius = e["roundness"] is JsonObject curve
                    ? (int)Math.Round(Math.Clamp(N(curve, "value", Math.Min(32, side / 4)), 0, Math.Max(0, side / 2)))
                    : 0;
            }
            if (type == "line" && S(e["customData"]?["studio"], "polygon") is
                "triangle" or "hexagon" or "star" or "pentagon" or "octagon" or "chevron" or "arrow" or "cross" or "trapezoid" or "parallelogram" or "callout"
                && p.Path.Length >= 4 && p.Path[0] == p.Path[^1])
            {
                var shape = S(e["customData"]?["studio"], "polygon");
                var box = new Rect(p.Path.Min(v => v.X), p.Path.Min(v => v.Y), p.Box.Width, p.Box.Height);
                var expected = Scene.Outline(Card.Create(box, "", shape), box);
                if (expected.Length == p.Path.Length - 1 && expected.Zip(p.Path).All(pair => ((Vector)(pair.First - pair.Second)).Length < .1))
                {
                    p.Box = box;
                    p.Shape = shape;
                    p.Path = [];
                    parts.Add(p);
                    continue;
                }
            }
            if (p.Shape is not ("sticky" or "rectangle" or "ellipse" or "diamond" or "frame" or "image" or "symbol" or "link" or "plain" or "line" or "ink"))
            { p.Shape = "rectangle"; p.Text = S(e, "link", "[" + type + "]"); }
            parts.Add(p);
        }
        return Build(parts, saveImage);
    }

    public static string Excalidraw(Board board, bool clipboard = false, Func<string, byte[]?>? image = null, Func<Card, byte[]?>? symbol = null, bool darkPaper = false)
    {
        var elements = new List<JsonObject>();
        var files = new JsonObject();
        var parents = new Dictionary<string, JsonObject>();
        void Bind(string id, string child, string type)
        {
            if (parents.TryGetValue(id, out var target)) target["boundElements"]!.AsArray().Add(Obj(new { id = child, type }));
        }
        foreach (var p in Parts(board, image, symbol, darkPaper))
        {
            bool polygon = p.Polygon.Length >= 3;
            var path = polygon ? [.. p.Polygon, p.Polygon[0]] : p.Path;
            var at = path.Length > 0 ? path[0] : p.Box.TopLeft;
            var type = p.Shape switch
            {
                "plain" => "text",
                "line" => p.Start || p.End || p.From != "" ? "arrow" : "line",
                "ink" => "freedraw",
                "ellipse" or "diamond" or "frame" or "image" => p.Shape,
                _ => polygon ? "line" : "rectangle"
            };
            var formatted = p.Text;
            p.Text = Scene.Inline.Replace(formatted, "$2");
            var background = path.Length > 0 && !polygon || type == "text" ? "transparent" : Composite(p.Fill, p.Opacity);
            var el = Obj(new
            {
                id = p.Id,
                type,
                x = at.X,
                y = at.Y,
                width = p.Box.Width,
                height = p.Box.Height,
                angle = p.Angle,
                strokeColor = p.Color,
                backgroundColor = background,
                customData = new { studio = new { transfer = p.Transfer, background, fill = p.Fill, opacity = p.Opacity, polygon = polygon ? p.Shape : null } },
                fillStyle = "solid",
                strokeWidth = p.Weight,
                strokeStyle = p.Dash == "draw" ? "solid" : p.Dash,
                roughness = p.Dash == "draw" ? 1 : 0,
                opacity = 100,
                groupIds = p.Group == "" ? Array.Empty<string>() : new[] { p.Group },
                frameId = (string?)null,
                roundness = type == "rectangle" && p.Radius is > 0 ? new { type = 3, value = p.Radius.Value } : null,
                seed = Random.Shared.Next(),
                version = 1,
                versionNonce = Random.Shared.Next(),
                isDeleted = false,
                boundElements = Array.Empty<object>(),
                updated = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                link = p.Url == "" ? null : p.Url,
                locked = false
            });
            parents[p.Id] = el; elements.Add(el);
            if (type == "frame") { el["name"] = p.Text; continue; }
            if (type == "image")
            {
                el["fileId"] = p.Id; el["status"] = "saved"; el["scale"] = new JsonArray(1, 1); el["crop"] = null;
                files[p.Id] = Obj(new { id = p.Id, mimeType = "image/png", dataURL = p.Image, created = 0 });
                continue;
            }
            var center = p.Box.Center;
            if (path.Length > 0)
            {
                if (p.Spline) el["roundness"] = Obj(new { type = 2 });
                el["points"] = System.Text.Json.JsonSerializer.SerializeToNode(path.Select(v => new[] { v.X - at.X, v.Y - at.Y }));
                el["width"] = path.Max(v => v.X) - path.Min(v => v.X); el["height"] = path.Max(v => v.Y) - path.Min(v => v.Y);
                if (!polygon) center = (at + path[^1]) / 2;
                if (type == "freedraw") { el["pressures"] = System.Text.Json.JsonSerializer.SerializeToNode(p.Pressure ?? []); el["simulatePressure"] = p.Pressure == null; continue; }
                JsonObject? Binding(string id, string side)
                {
                    if (id == "") return null;
                    Bind(id, p.Id, "arrow");
                    var anchor = Anchor(side);
                    return Obj(new { elementId = id, focus = 0, gap = 1, mode = "orbit", fixedPoint = new[] { anchor.X, anchor.Y } });
                }
                el["startBinding"] = Binding(p.From, p.StartSide); el["endBinding"] = Binding(p.To, p.EndSide);
                el["startArrowhead"] = p.Start ? "arrow" : null; el["endArrowhead"] = p.End ? "arrow" : null;
                if (type == "arrow") el["elbowed"] = p.Elbow;
            }
            if (type != "text" && p.Text == "") continue;
            var text = el;
            if (type != "text")
            {
                string id = Id();
                double width = Math.Max(1, p.Text.Split('\n').Max(s => s.Length) * p.Size * .56), height = p.Size * p.LineHeight * p.Text.Split('\n').Length;
                text = Obj(new
                {
                    id,
                    type = "text",
                    x = path.Length > 0 ? center.X - width / 2 : p.Align switch { "left" => p.Box.Left + 8, "right" => p.Box.Right - width - 8, _ => center.X - width / 2 },
                    y = path.Length > 0 ? center.Y - height / 2 : p.Vertical switch { "top" => p.Box.Top + 8, "bottom" => p.Box.Bottom - height - 8, _ => center.Y - height / 2 },
                    width,
                    height,
                    containerId = p.Id,
                    angle = p.Angle,
                    backgroundColor = "transparent",
                    strokeColor = p.TextColor,
                    version = 1,
                    seed = Random.Shared.Next(),
                    groupIds = el["groupIds"]
                });
                Bind(p.Id, id, "text"); elements.Add(text);
            }
            if (formatted != p.Text)
            {
                var custom = (text["customData"] ??= new JsonObject()).AsObject();
                custom["studioText"] = formatted;
            }
            if (type == "text")
            {
                double height = Math.Max(1, p.Text.Split('\n').Length) * p.Size * p.LineHeight;
                double shift = p.Vertical switch { "top" => 0, "bottom" => p.Box.Height - height, _ => (p.Box.Height - height) / 2 };
                text["height"] = height;
                text["y"] = p.Box.Y + shift;
                text["customData"]!["studio"]!["textShift"] = shift;
                text["customData"]!["studio"]!["boxHeight"] = p.Box.Height;
            }
            text["text"] = p.Text; text["originalText"] = p.Text;
            text["strokeColor"] = p.TextColor == "" ? p.Color : p.TextColor;
            text["fontSize"] = p.Size; text["fontFamily"] = p.Font switch { "Consolas" or "Courier New" => 3, "Segoe Print" or "Comic Sans MS" => 1, _ => 2 }; text["textAlign"] = p.Align; text["verticalAlign"] = p.Vertical;
            text["lineHeight"] = p.LineHeight; text["autoResize"] = true;
        }
        return Obj(new { type = clipboard ? "excalidraw/clipboard" : "excalidraw", version = 2, source = "Tessera", elements, files, appState = new { viewBackgroundColor = "#ffffff" } }).ToJsonString();
    }
    static Point Anchor(string side) => side switch
    {
        "left" => new(0, .5),
        "right" => new(1, .5),
        "top" => new(.5, 0),
        "bottom" => new(.5, 1),
        _ => new(.5, .5)
    };
}
