using Avalonia;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tessera.Core;

internal sealed class Edge
{
    internal sealed class ExtraData
    {
        public JsonObject? Original;
        public JsonObject? Route;
        public JsonObject? Stroke;
        public string Mode = "straight";
        public Point[] Controls = [];
        public int Weight = 2;
        public string StrokeStyle = "solid";
        public bool HasHeadSize;
        public bool Jumps;
        public Card? LineCard;
    }

    public string Id { get; }
    public string FromNode { get; }
    public string ToNode { get; }
    public string? Color { get; }
    public string? Label { get; }
    readonly ushort flags;
    readonly ExtraData? extra;

    Edge(string id, string fromNode, string toNode, string? color, string? label, ushort flags, ExtraData? extra)
    {
        Id = id;
        FromNode = fromNode;
        ToNode = toNode;
        Color = color;
        Label = label;
        this.flags = flags;
        this.extra = extra;
    }

    internal Edge(JsonObject original)
    {
        Id = (string)original["id"]!;
        FromNode = (string)original["fromNode"]!;
        ToNode = (string)original["toNode"]!;
        Color = (string?)original["color"];
        Label = (string?)original["label"];
        var route = original[Scene.RouteKey] as JsonObject;
        var stroke = original[Scene.StrokeKey] as JsonObject;
        extra = BuildExtra(original, route, stroke);
    }

    public string? FromSide => extra?.Original != null ? (string?)extra.Original["fromSide"] : DecodeSide(flags & 7);
    public string? ToSide => extra?.Original != null ? (string?)extra.Original["toSide"] : DecodeSide((flags >> 3) & 7);
    public string? FromEnd => extra?.Original != null ? (string?)extra.Original["fromEnd"] : DecodeEnd((flags >> 6) & 3);
    public string? ToEnd => extra?.Original != null ? (string?)extra.Original["toEnd"] : DecodeEnd((flags >> 8) & 3);
    public bool HasToArrow => extra?.Original != null ? (string?)extra.Original["toEnd"] != "none" : ((flags >> 8) & 3) != 1;
    public bool HasFromArrow => extra?.Original != null ? (string?)extra.Original["fromEnd"] == "arrow" : ((flags >> 6) & 3) == 2;

    internal Point Anchor(Rect box, string side, bool start)
    {
        if (extra?.Route?[start ? "fromAnchor" : "toAnchor"] is JsonArray { Count: 2 } pair &&
            pair[0] is JsonValue x && pair[1] is JsonValue y &&
            x.TryGetValue<double>(out var u) && y.TryGetValue<double>(out var v) &&
            Math.Abs(u) <= 1000 && Math.Abs(v) <= 1000)
            return new Point(box.X + u * box.Width, box.Y + v * box.Height);
        return Scene.Anchor(box, side);
    }
    public bool HasRouteKey => extra?.Route != null;
    public bool HasStrokeKey => extra?.Stroke != null;
    public bool HasHeadSize => extra?.HasHeadSize ?? false;
    public bool Jumps => extra?.Jumps ?? false;
    public string Mode => extra?.Mode ?? "straight";
    public Point[] Controls => extra?.Controls ?? [];
    public int Weight => extra?.Weight ?? 2;
    public string StrokeStyle => extra?.StrokeStyle ?? "solid";
    public string LightColor => Color == null ? "#486080" : Scene.Paint(Color, "#486080");
    public string DarkColor => Color == null ? "#A4B5CB" : Scene.Paint(Color, "#A4B5CB");
    internal bool IsCompact => extra == null;

    // Default label layout and arrow rendering need only formatting. Keep the
    // actual edge identity and text in GetLineCard for editing and selection.
    static readonly Lazy<Card> defaultLineStyle = new(() => Create("", "", id: "default").BuildLineCard());
    internal Card? RenderStyle => HasStrokeKey ? GetLineCard() : Label != null ? defaultLineStyle.Value : null;

    internal Card GetLineCard()
    {
        if (extra != null)
        {
            return extra.LineCard ??= BuildLineCard();
        }
        return BuildLineCard();
    }

    Card BuildLineCard()
    {
        var ext = new JsonObject { ["version"] = 1, ["shape"] = "ink", ["instrument"] = "line" };
        if (extra?.Stroke is { } style)
            foreach (var key in new[] { "align", "verticalAlign", "font", "size", "textColor", "head", "headSize", "jump" })
                if (style[key] != null) ext[key] = style[key]!.DeepClone();
        ext["weight"] = Weight;
        ext["dash"] = StrokeStyle;
        return new Card(new JsonObject
        {
            ["id"] = Id,
            ["type"] = "text",
            ["text"] = Label ?? "",
            ["x"] = 0,
            ["y"] = 0,
            ["width"] = 1,
            ["height"] = 1,
            ["color"] = Color,
            [Card.Extension] = ext
        });
    }

    static string? DecodeSide(int code) => code switch { 1 => "left", 2 => "right", 3 => "top", 4 => "bottom", _ => null };
    static int EncodeSide(string? s) => s switch { null => 0, "left" => 1, "right" => 2, "top" => 3, "bottom" => 4, _ => -1 };
    static string? DecodeEnd(int code) => code switch { 1 => "none", 2 => "arrow", _ => null };
    static int EncodeEnd(string? s) => s switch { null => 0, "none" => 1, "arrow" => 2, _ => -1 };

    static ushort PackFlags(int fromSide, int toSide, int fromEnd, int toEnd) =>
        (ushort)(fromSide | (toSide << 3) | (fromEnd << 6) | (toEnd << 8));

    static ExtraData BuildExtra(JsonObject? original, JsonObject? route, JsonObject? stroke)
    {
        var data = new ExtraData { Original = original, Route = route, Stroke = stroke };
        if (route != null)
        {
            data.Mode = route["mode"]?.ToString() ?? "straight";
            if (route["points"] is JsonArray pts && pts.Count > 0)
            {
                int n = Math.Min(pts.Count, 128);
                var arr = new Point[n];
                for (int i = 0; i < n; i++)
                {
                    var p = pts[i]!;
                    arr[i] = new Point((double)p[0]!, (double)p[1]!);
                }
                data.Controls = arr;
            }
        }
        if (stroke != null)
        {
            data.Weight = int.TryParse(stroke["weight"]?.ToString(), out var w) ? Math.Clamp(w, 1, 12) : 2;
            data.StrokeStyle = stroke["style"]?.ToString() ?? "solid";
            data.HasHeadSize = stroke["headSize"] != null;
            data.Jumps = stroke["jump"]?.ToString() == "1";
        }
        return data;
    }

    internal static Edge Create(string from, string to, string? fromSide = null, string? toSide = null,
        string? label = null, string? color = null, string? fromEnd = null, string? toEnd = "arrow",
        JsonObject? route = null, JsonObject? stroke = null, string? id = null)
    {
        int fs = EncodeSide(fromSide), ts = EncodeSide(toSide), fe = EncodeEnd(fromEnd), te = EncodeEnd(toEnd);
        if (fs < 0 || ts < 0 || fe < 0 || te < 0)
        {
            var obj = new JsonObject
            {
                ["id"] = id ?? Guid.NewGuid().ToString("N"),
                ["fromNode"] = from,
                ["toNode"] = to
            };
            if (toEnd != null) obj["toEnd"] = toEnd;
            if (fromSide != null) obj["fromSide"] = fromSide;
            if (toSide != null) obj["toSide"] = toSide;
            if (fromEnd != null) obj["fromEnd"] = fromEnd;
            if (color != null) obj["color"] = color;
            if (label != null) obj["label"] = label;
            if (route != null) obj[Scene.RouteKey] = route;
            if (stroke != null) obj[Scene.StrokeKey] = stroke;
            return new Edge(obj);
        }
        ExtraData? ex = route != null || stroke != null ? BuildExtra(null, route, stroke) : null;
        return new Edge(id ?? Guid.NewGuid().ToString("N"), from, to, color, label, PackFlags(fs, ts, fe, te), ex);
    }

    internal static Edge FromObject(JsonObject obj)
    {
        string? id = null, from = null, to = null, color = null, label = null;
        int fs = 0, ts = 0, fe = 0, te = 0;
        JsonObject? route = null, stroke = null;
        foreach (var (key, value) in obj)
        {
            if (value == null) return new Edge(obj);
            switch (key)
            {
                case "id":
                    if (value is not JsonValue idVal || !idVal.TryGetValue<string>(out id)) return new Edge(obj);
                    break;
                case "fromNode":
                    if (value is not JsonValue fVal || !fVal.TryGetValue<string>(out from)) return new Edge(obj);
                    break;
                case "toNode":
                    if (value is not JsonValue tVal || !tVal.TryGetValue<string>(out to)) return new Edge(obj);
                    break;
                case "fromSide":
                    if (value is not JsonValue fsVal || !fsVal.TryGetValue<string>(out var fsStr) || (fs = EncodeSide(fsStr)) < 0) return new Edge(obj);
                    break;
                case "toSide":
                    if (value is not JsonValue tsVal || !tsVal.TryGetValue<string>(out var tsStr) || (ts = EncodeSide(tsStr)) < 0) return new Edge(obj);
                    break;
                case "fromEnd":
                    if (value is not JsonValue feVal || !feVal.TryGetValue<string>(out var feStr) || (fe = EncodeEnd(feStr)) < 0) return new Edge(obj);
                    break;
                case "toEnd":
                    if (value is not JsonValue teVal || !teVal.TryGetValue<string>(out var teStr) || (te = EncodeEnd(teStr)) < 0) return new Edge(obj);
                    break;
                case "color":
                    if (value is not JsonValue cVal || !cVal.TryGetValue<string>(out color)) return new Edge(obj);
                    break;
                case "label":
                    if (value is not JsonValue lVal || !lVal.TryGetValue<string>(out label)) return new Edge(obj);
                    break;
                case Scene.RouteKey:
                    if (value is not JsonObject rObj) return new Edge(obj);
                    route = rObj;
                    break;
                case Scene.StrokeKey:
                    if (value is not JsonObject sObj) return new Edge(obj);
                    stroke = sObj;
                    break;
                default:
                    return new Edge(obj);
            }
        }
        if (id == null || from == null || to == null) return new Edge(obj);
        // Detach child JsonObjects from the discarded wrapper so they can be written cleanly.
        if (route != null) obj.Remove(Scene.RouteKey);
        if (stroke != null) obj.Remove(Scene.StrokeKey);
        ExtraData? ex = route != null || stroke != null ? BuildExtra(null, route, stroke) : null;
        return new Edge(id, from, to, color, label, PackFlags(fs, ts, fe, te), ex);
    }

    internal JsonObject CopyData()
    {
        if (extra?.Original is { } orig) return orig.DeepClone().AsObject();
        var fresh = new JsonObject
        {
            ["id"] = Id,
            ["fromNode"] = FromNode,
            ["toNode"] = ToNode
        };
        if (ToEnd is { } toEnd) fresh["toEnd"] = toEnd;
        if (FromSide is { } fromSide) fresh["fromSide"] = fromSide;
        if (ToSide is { } toSide) fresh["toSide"] = toSide;
        if (FromEnd is { } fromEnd) fresh["fromEnd"] = fromEnd;
        if (Color is { } color) fresh["color"] = color;
        if (Label is { } label) fresh["label"] = label;
        if (extra?.Route is { } route) fresh[Scene.RouteKey] = route.DeepClone();
        if (extra?.Stroke is { } stroke) fresh[Scene.StrokeKey] = stroke.DeepClone();
        return fresh;
    }

    internal Edge Change(Action<JsonObject> mutate)
    {
        var copy = CopyData();
        mutate(copy);
        return FromObject(copy);
    }

    internal Edge Relocate(string newId, string newFrom, string newTo, Vector delta)
    {
        if (extra == null)
            return new Edge(newId, newFrom, newTo, Color, Label, flags, null);

        if (extra.Original == null)
        {
            if (delta == default || extra.Controls.Length == 0)
            {
                var nextExtra = new ExtraData
                {
                    Route = extra.Route,
                    Stroke = extra.Stroke,
                    Mode = extra.Mode,
                    Controls = extra.Controls,
                    Weight = extra.Weight,
                    StrokeStyle = extra.StrokeStyle,
                    HasHeadSize = extra.HasHeadSize,
                    Jumps = extra.Jumps
                };
                return new Edge(newId, newFrom, newTo, Color, Label, flags, nextExtra);
            }
            var routeCopy = extra.Route!.DeepClone().AsObject();
            var nextControls = new Point[extra.Controls.Length];
            var transformed = new JsonArray();
            for (int i = 0; i < extra.Controls.Length; i++)
            {
                var pt = extra.Controls[i] + delta;
                nextControls[i] = pt;
                transformed.Add(new JsonArray(pt.X, pt.Y));
            }
            routeCopy["points"] = transformed;
            var movedExtra = new ExtraData
            {
                Route = routeCopy,
                Stroke = extra.Stroke,
                Mode = extra.Mode,
                Controls = nextControls,
                Weight = extra.Weight,
                StrokeStyle = extra.StrokeStyle,
                HasHeadSize = extra.HasHeadSize,
                Jumps = extra.Jumps
            };
            return new Edge(newId, newFrom, newTo, Color, Label, flags, movedExtra);
        }

        var copy = extra.Original.DeepClone().AsObject();
        copy["id"] = newId;
        copy["fromNode"] = newFrom;
        copy["toNode"] = newTo;
        if (delta != default && extra.Controls.Length > 0 && copy[Scene.RouteKey] is JsonObject rObj)
        {
            var transformed = new JsonArray();
            for (int i = 0; i < extra.Controls.Length; i++)
            {
                var pt = extra.Controls[i] + delta;
                transformed.Add(new JsonArray(pt.X, pt.Y));
            }
            rObj["points"] = transformed;
        }
        return new Edge(copy);
    }

    internal Edge TransformControls(Matrix matrix)
    {
        if (extra == null || extra.Controls.Length == 0) return this;
        var copy = CopyData();
        if (copy[Scene.RouteKey] is JsonObject rObj)
        {
            var transformed = new JsonArray();
            for (int i = 0; i < extra.Controls.Length; i++)
            {
                var at = matrix.Transform(extra.Controls[i]);
                transformed.Add(new JsonArray(at.X, at.Y));
            }
            rObj["points"] = transformed;
        }
        return extra.Original != null ? new Edge(copy) : FromObject(copy);
    }

    static readonly JsonEncodedText PropId = JsonEncodedText.Encode("id");
    static readonly JsonEncodedText PropFromNode = JsonEncodedText.Encode("fromNode");
    static readonly JsonEncodedText PropToNode = JsonEncodedText.Encode("toNode");
    static readonly JsonEncodedText PropToEnd = JsonEncodedText.Encode("toEnd");
    static readonly JsonEncodedText PropFromSide = JsonEncodedText.Encode("fromSide");
    static readonly JsonEncodedText PropToSide = JsonEncodedText.Encode("toSide");
    static readonly JsonEncodedText PropFromEnd = JsonEncodedText.Encode("fromEnd");
    static readonly JsonEncodedText PropColor = JsonEncodedText.Encode("color");
    static readonly JsonEncodedText PropLabel = JsonEncodedText.Encode("label");
    static readonly JsonEncodedText PropRoute = JsonEncodedText.Encode(Scene.RouteKey);
    static readonly JsonEncodedText PropStroke = JsonEncodedText.Encode(Scene.StrokeKey);

    internal void Write(Utf8JsonWriter writer)
    {
        if (extra?.Original is { } orig)
        {
            orig.WriteTo(writer);
            return;
        }
        writer.WriteStartObject();
        writer.WriteString(PropId, Id);
        writer.WriteString(PropFromNode, FromNode);
        writer.WriteString(PropToNode, ToNode);
        if (ToEnd is { } toEnd) writer.WriteString(PropToEnd, toEnd);
        if (FromSide is { } fromSide) writer.WriteString(PropFromSide, fromSide);
        if (ToSide is { } toSide) writer.WriteString(PropToSide, toSide);
        if (FromEnd is { } fromEnd) writer.WriteString(PropFromEnd, fromEnd);
        if (Color is { } color) writer.WriteString(PropColor, color);
        if (Label is { } label) writer.WriteString(PropLabel, label);
        if (extra?.Route is { } route) { writer.WritePropertyName(PropRoute); route.WriteTo(writer); }
        if (extra?.Stroke is { } stroke) { writer.WritePropertyName(PropStroke); stroke.WriteTo(writer); }
        writer.WriteEndObject();
    }

    static readonly string[] EdgeFields = ["fromNode", "toNode", "fromSide", "toSide", "fromEnd", "toEnd", "label", "color"];
    static readonly JsonDocumentOptions StrictJsonOptions = new() { AllowDuplicateProperties = false };

    static string ReadInternedId(ref Utf8JsonReader reader, bool hasLookup, HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup)
    {
        if (hasLookup && !reader.ValueIsEscaped && reader.ValueSpan.Length <= 128)
        {
            Span<char> chars = stackalloc char[128];
            int count = reader.CopyString(chars);
            if (lookup.TryGetValue(chars[..count], out var existing)) return existing;
        }
        return reader.GetString()!;
    }

    static void ValidateRouteElement(JsonElement routeEl)
    {
        if (routeEl.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid route");
        if (routeEl.TryGetProperty("points", out var ptsEl) && ptsEl.ValueKind == JsonValueKind.Array)
        {
            int n = 0;
            foreach (var pt in ptsEl.EnumerateArray())
            {
                if (++n > 128) break;
                if (pt.ValueKind != JsonValueKind.Array || pt.GetArrayLength() < 2) throw new JsonException("Invalid route");
                double px = pt[0].GetDouble(), py = pt[1].GetDouble();
                if (!(Math.Abs(px) < 1e9 && Math.Abs(py) < 1e9)) throw new JsonException("Invalid route");
            }
        }
    }

    internal static bool TryReadCompact(
        ref Utf8JsonReader reader,
        ReadOnlyMemory<byte> buffer,
        bool hasCardLookup,
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> cardLookup,
        ref Dictionary<string, JsonObject>? sharedStrokes,
        out Edge? edge)
    {
        edge = null;
        if (reader.TokenType != JsonTokenType.StartObject) return false;
        string? id = null, from = null, to = null, color = null, label = null;
        int fs = 0, ts = 0, fe = 0, te = 0;
        JsonObject? routeObj = null, strokeObj = null;
        int mask = 0; // 0:id 1:fromNode 2:toNode 3:fromSide 4:toSide 5:fromEnd 6:toEnd 7:color 8:label 9:route 10:stroke

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                if ((mask & 7) != 7) return false;
                ExtraData? ex = routeObj != null || strokeObj != null ? BuildExtra(null, routeObj, strokeObj) : null;
                edge = new Edge(id!, from!, to!, color, label, PackFlags(fs, ts, fe, te), ex);
                return true;
            }
            if (reader.TokenType != JsonTokenType.PropertyName) return false;

            if (reader.ValueTextEquals("id"u8))
            {
                if ((mask & 1) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                id = reader.GetString(); mask |= 1;
            }
            else if (reader.ValueTextEquals("fromNode"u8))
            {
                if ((mask & 2) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                from = ReadInternedId(ref reader, hasCardLookup, cardLookup); mask |= 2;
            }
            else if (reader.ValueTextEquals("toNode"u8))
            {
                if ((mask & 4) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                to = ReadInternedId(ref reader, hasCardLookup, cardLookup); mask |= 4;
            }
            else if (reader.ValueTextEquals("fromSide"u8))
            {
                if ((mask & 8) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                fs = reader.ValueTextEquals("left"u8) ? 1 : reader.ValueTextEquals("right"u8) ? 2 : reader.ValueTextEquals("top"u8) ? 3 : reader.ValueTextEquals("bottom"u8) ? 4 : -1;
                if (fs < 0) return false;
                mask |= 8;
            }
            else if (reader.ValueTextEquals("toSide"u8))
            {
                if ((mask & 16) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                ts = reader.ValueTextEquals("left"u8) ? 1 : reader.ValueTextEquals("right"u8) ? 2 : reader.ValueTextEquals("top"u8) ? 3 : reader.ValueTextEquals("bottom"u8) ? 4 : -1;
                if (ts < 0) return false;
                mask |= 16;
            }
            else if (reader.ValueTextEquals("fromEnd"u8))
            {
                if ((mask & 32) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                fe = reader.ValueTextEquals("none"u8) ? 1 : reader.ValueTextEquals("arrow"u8) ? 2 : -1;
                if (fe < 0) return false;
                mask |= 32;
            }
            else if (reader.ValueTextEquals("toEnd"u8))
            {
                if ((mask & 64) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                te = reader.ValueTextEquals("none"u8) ? 1 : reader.ValueTextEquals("arrow"u8) ? 2 : -1;
                if (te < 0) return false;
                mask |= 64;
            }
            else if (reader.ValueTextEquals("color"u8))
            {
                if ((mask & 128) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                color = reader.ValueTextEquals("1"u8) ? "1" : reader.ValueTextEquals("2"u8) ? "2" : reader.ValueTextEquals("3"u8) ? "3"
                    : reader.ValueTextEquals("4"u8) ? "4" : reader.ValueTextEquals("5"u8) ? "5" : reader.ValueTextEquals("6"u8) ? "6"
                    : reader.GetString();
                mask |= 128;
            }
            else if (reader.ValueTextEquals("label"u8))
            {
                if ((mask & 256) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                label = reader.GetString(); mask |= 256;
            }
            else if (reader.ValueTextEquals("tessera.route.v1"u8))
            {
                if ((mask & 512) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
                int start = (int)reader.TokenStartIndex;
                reader.Skip();
                int len = (int)reader.BytesConsumed - start;
                using var routeDoc = JsonDocument.Parse(buffer.Slice(start, len), StrictJsonOptions);
                ValidateRouteElement(routeDoc.RootElement);
                routeObj = JsonObject.Create(routeDoc.RootElement.Clone())!;
                _ = routeObj.Count;
                mask |= 512;
            }
            else if (reader.ValueTextEquals("tessera.stroke.v1"u8))
            {
                if ((mask & 1024) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
                int start = (int)reader.TokenStartIndex;
                reader.Skip();
                int len = (int)reader.BytesConsumed - start;
                if (len <= 256)
                {
                    string rawKey = System.Text.Encoding.UTF8.GetString(buffer.Span.Slice(start, len));
                    sharedStrokes ??= [];
                    if (!sharedStrokes.TryGetValue(rawKey, out strokeObj))
                    {
                        using var strokeDoc = JsonDocument.Parse(buffer.Slice(start, len), StrictJsonOptions);
                        strokeObj = JsonObject.Create(strokeDoc.RootElement.Clone())!;
                        _ = strokeObj.Count;
                        sharedStrokes[rawKey] = strokeObj;
                    }
                }
                else
                {
                    using var strokeDoc = JsonDocument.Parse(buffer.Slice(start, len), StrictJsonOptions);
                    strokeObj = JsonObject.Create(strokeDoc.RootElement.Clone())!;
                    _ = strokeObj.Count;
                }
                mask |= 1024;
            }
            else return false;
        }
        return false;
    }

    internal static Edge ReadLossless(JsonElement edge)
    {
        if (edge.ValueKind != JsonValueKind.Object) throw new JsonException();
        if (!edge.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String) throw new JsonException();
        if (!edge.TryGetProperty("fromNode", out var fromEl) || fromEl.ValueKind == JsonValueKind.Null ||
            !edge.TryGetProperty("toNode", out var toEl) || toEl.ValueKind == JsonValueKind.Null)
            throw new JsonException("Missing edge endpoint");
        if (fromEl.ValueKind != JsonValueKind.String) throw new JsonException("Invalid edge fromNode");
        if (toEl.ValueKind != JsonValueKind.String) throw new JsonException("Invalid edge toNode");
        for (int f = 2; f < EdgeFields.Length; f++)
            if (edge.TryGetProperty(EdgeFields[f], out var prop) && prop.ValueKind != JsonValueKind.Null && prop.ValueKind != JsonValueKind.String)
                throw new JsonException("Invalid edge " + EdgeFields[f]);
        if (edge.TryGetProperty(Scene.RouteKey, out var routeEl) && routeEl.ValueKind != JsonValueKind.Null)
            ValidateRouteElement(routeEl);
        var obj = JsonObject.Create(edge.Clone()) ?? throw new JsonException();
        return new Edge(obj);
    }
}
