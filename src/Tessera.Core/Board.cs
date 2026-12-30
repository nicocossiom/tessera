using Tessera.Symbols;
using Avalonia;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;

namespace Tessera.Core;

public sealed partial class Card
{
    internal const string Extension = "tessera";
    // Identity and geometry change frequently. Keep them outside the immutable style payload.
    readonly JsonObject? original;
    JsonObject? styles;
    internal bool UnsupportedStyle => original?[Extension] != null && styles == null;
    public string Id { get; private set; }
    public string Type { get; }
    public Rect Box { get; private set; }
    public string Text { get; }
    public string Shape { get; }
    public string Layer { get; } = "";
    public string? Style(string name) => styles?[name]?.ToString() ?? (original == null && name == "shape" ? Shape : null);
    public string OutlineColor => Scene.Paint(Color);
    public string? TextColor => Style("textColor") is string hex ? Scene.Paint(hex) : null;
    public string? Symbol { get; }
    public string SymbolColor => Style("symbolColor") is { } hex ? Scene.Paint(hex) : Symbol is { } id && SymbolCatalog.Logo(id) is { } brand ? brand.Color : OutlineColor;
    public int SymbolSize => int.TryParse(Style("symbolSize"), out var size) ? Math.Clamp(size, 12, 200) : 24;
    public double SymbolWeight => int.TryParse(Style("symbolWeight"), out var w) ? Math.Clamp(w, 0, 50) / 10d : Symbol is { } id && SymbolCatalog.Logo(id) != null ? 0 : 1.8;
    public string Placement => Style("placement") ?? "top";
    public string FillColor => Scene.Fill(this);
    internal double LineHeight => double.TryParse(Style("lineHeight"), System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out var height) && height is >= .5 and <= 4 ? height : 1.25;
    public int FillOpacity => int.TryParse(Style("fillOpacity"), out var percent) ? Math.Clamp(percent, 0, 100) : 100;
    public string Align => IsFrame ? "left" : Shape is "entity" or "class" or "marker" ? "center" : Style("align") switch { "left" => "left", "right" => "right", _ => "center" };
    public string VerticalAlign => Shape is "entity" or "class" or "marker" ? "middle" : Style("verticalAlign") ?? "middle";
    public double AnchorFraction => Align switch { "left" => 0, "right" => 1, _ => .5 };
    public static bool ValidFont(string? name) => name is { Length: > 0 and <= 100 } && name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '(' or ')');
    public string Font => Style("font") is { } name && ValidFont(name) ? name : "Segoe UI";
    public bool StartArrow => Style("fromEnd") == "arrow";
    public bool EndArrow => Style("toEnd") == "arrow";
    public int FontSize => int.TryParse(Style("size"), out var size) ? Math.Clamp(size, 8, 96) : 15;
    public double Weight => int.TryParse(Style("weight"), out var w) ? Math.Clamp(w, 0, 12) : Shape == "highlight" ? 3 : 2;
    public string StrokeStyle => Style("dash") switch
    {
        "1" or "dashed" => "dashed",
        "dotted" => "dotted",
        "draw" => "draw",
        _ => "solid"
    };
    public bool Dashed => StrokeStyle is "dashed" or "dotted";
    public bool IsHighlighter => Style("instrument") == "highlighter";
    public bool IsLine => Style("instrument") == "line";
    public bool IsFrame => Shape == "frame";
    public Uri? WebLink => WebUri(Type == "link" ? Text : Style("url"));
    internal static Uri? WebUri(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme is "http" or "https" && !string.IsNullOrEmpty(uri.Host) ? uri : null;
    public string? Group { get; }
    public string? Color { get; private set; }
    internal double InkSpacing { get; } = 4;
    readonly double[]? pressure;
    internal double[]? Pressure => Dashed || IsHighlighter || Style("dash") == "solid" ? null : pressure;
    internal Point[] Ink { get; } = [];
    string Field => Type switch { "file" => "file", "link" => "url", "text" => "text", _ => "label" };

    internal Card(JsonObject data) : this(
        (string?)data["id"] ?? throw new JsonException("Missing id"),
        (string?)data["type"] ?? throw new JsonException("Missing type"),
        new Rect((int)data["x"]!, (int)data["y"]!, (int)data["width"]!, (int)data["height"]!),
        null, null, null, data[Extension] as JsonObject, data) { }

    Card(string id, string type, Rect box, string? text, string? color, string? shape, JsonObject? extension, JsonObject? data)
    {
        Id = id;
        Type = type;
        Box = box;
        if (Box.Width <= 0 || Box.Height <= 0) throw new JsonException("Invalid dimensions");
        Text = text ?? (string?)data?[Field] ?? "";
        Color = color ?? (string?)data?["color"];
        Shape = shape ?? Type;
        original = data;
        if (extension is { } ext && ext["version"]?.ToString() == "1")
        {
            styles = ext;
            Shape = (string?)ext["shape"] ?? Type;
            Layer = (string?)ext["layer"] ?? "";
            Group = (string?)ext["group"];
            if (ext["inkSpacing"] is JsonValue spacing && spacing.TryGetValue<double>(out var step)) InkSpacing = step;
            if (ext["points"] is JsonArray points)
                Ink = points.Select(p => new Point((double)p![0]!, (double)p[1]!)).ToArray();
            if (Shape == "ink" && Ink.Length > 1 && Ink.Any(p => p != Ink[0]) && ext["pressure"] is JsonArray levels && levels.Count == Ink.Length)
                pressure = levels.Select(n => Math.Clamp((double)n!, 0, 1)).ToArray();
        }
        if (styles != null)
        {
            if (Shape == "ink" && !IsLine && StrokeStyle == "draw" && pressure == null && Ink.Length > 1)
                pressure = InkPath.Simulate(Ink, Box.Size);
            Rotation = int.TryParse(Style("rotation"), out var degrees) ? (degrees % 360 + 360) % 360 : 0;
            FlipX = Style("flipX") == "1";
            FlipY = Style("flipY") == "1";
            VisualBox = Rotation == 0 ? Box : Box.TransformToAABB(MatrixFor(Box));
            if (IsLine)
                foreach (var point in Scene.FreeRoute(this, Box))
                    VisualBox = VisualBox.Union(new Rect(Global(point), new Size(1, 1)));
            var symbol = Style("symbol") ?? Shape;
            Symbol = SymbolCatalog.Path(symbol) != null ? symbol : null;
        }
        else
        {
            VisualBox = Box;
            Symbol = Shape == "text" ? null : SymbolCatalog.Path(Shape) != null ? Shape : null;
        }
    }

    internal static bool TryReadCompact(ref Utf8JsonReader reader, ReadOnlyMemory<byte> buffer, ref Dictionary<string, (JsonObject Ext, string Shape)>? sharedStyles, out Card? card)
    {
        card = null;
        if (reader.TokenType != JsonTokenType.StartObject) return false;
        string? id = null, text = null, color = null, shape = null;
        JsonObject? extObj = null;
        int x = 0, y = 0, width = 0, height = 0;
        int mask = 0; // bits: 0=id, 1=type, 2=x, 3=y, 4=width, 5=height, 6=text, 7=ext, 8=color
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                if ((mask & 255) != 255) return false;
                card = new Card(id ?? throw new JsonException("Missing id"), "text",
                    new Rect(x, y, width, height), text, color, shape, extObj, null);
                return true;
            }
            if (reader.TokenType != JsonTokenType.PropertyName) return false;
            if (reader.ValueTextEquals("id"u8))
            {
                if ((mask & 1) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                id = reader.GetString(); mask |= 1;
            }
            else if (reader.ValueTextEquals("type"u8))
            {
                if ((mask & 2) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String || !reader.ValueTextEquals("text"u8)) return false;
                mask |= 2;
            }
            else if (reader.ValueTextEquals("x"u8))
            {
                if ((mask & 4) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out x)) return false;
                mask |= 4;
            }
            else if (reader.ValueTextEquals("y"u8))
            {
                if ((mask & 8) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out y)) return false;
                mask |= 8;
            }
            else if (reader.ValueTextEquals("width"u8))
            {
                if ((mask & 16) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out width)) return false;
                mask |= 16;
            }
            else if (reader.ValueTextEquals("height"u8))
            {
                if ((mask & 32) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out height)) return false;
                mask |= 32;
            }
            else if (reader.ValueTextEquals("text"u8))
            {
                if ((mask & 64) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                text = reader.GetString(); mask |= 64;
            }
            else if (reader.ValueTextEquals("color"u8))
            {
                if ((mask & 256) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                color = reader.GetString(); mask |= 256;
            }
            else if (reader.ValueTextEquals("tessera"u8))
            {
                if ((mask & 128) != 0) throw new JsonException("Duplicate property");
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
                var extStartReader = reader;
                int extStart = (int)reader.TokenStartIndex;
                int extMask = 0;
                bool hasExtra = false;
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndObject) break;
                    if (reader.TokenType != JsonTokenType.PropertyName) return false;
                    if (reader.ValueTextEquals("version"u8))
                    {
                        if ((extMask & 1) != 0) throw new JsonException("Duplicate property");
                        if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int v) || v != 1) return false;
                        extMask |= 1;
                    }
                    else if (reader.ValueTextEquals("shape"u8))
                    {
                        if ((extMask & 2) != 0) throw new JsonException("Duplicate property");
                        if (!reader.Read() || reader.TokenType != JsonTokenType.String) return false;
                        shape = reader.ValueTextEquals("text"u8) ? "text"
                            : reader.ValueTextEquals("rectangle"u8) ? "rectangle"
                            : reader.ValueTextEquals("rounded"u8) ? "rounded"
                            : reader.ValueTextEquals("ellipse"u8) ? "ellipse"
                            : reader.ValueTextEquals("diamond"u8) ? "diamond"
                            : reader.ValueTextEquals("sticky"u8) ? "sticky"
                            : reader.GetString();
                        extMask |= 2;
                    }
                    else { hasExtra = true; break; }
                }
                if (hasExtra)
                {
                    reader = extStartReader;
                    reader.Skip();
                    int extLen = (int)reader.BytesConsumed - extStart;
                    if (extLen > 256) return false;
                    string rawKey = System.Text.Encoding.UTF8.GetString(buffer.Span.Slice(extStart, extLen));
                    sharedStyles ??= [];
                    if (sharedStyles.TryGetValue(rawKey, out var cached))
                    {
                        extObj = cached.Ext;
                        shape = cached.Shape;
                        mask |= 128;
                        continue;
                    }
                    using var extDoc = JsonDocument.Parse(buffer.Slice(extStart, extLen), new JsonDocumentOptions { AllowDuplicateProperties = false });
                    var root = extDoc.RootElement;
                    if (!root.TryGetProperty("version", out var vEl) || vEl.ValueKind != JsonValueKind.Number || !vEl.TryGetInt32(out int ver) || ver != 1) return false;
                    if (!root.TryGetProperty("shape", out var sEl) || sEl.ValueKind != JsonValueKind.String) return false;
                    shape = sEl.GetString()!;
                    extObj = JsonObject.Create(root.Clone())!;
                    _ = extObj.Count;
                    sharedStyles[rawKey] = (extObj, shape);
                    mask |= 128;
                    continue;
                }
                if (extMask != 3) return false;
                mask |= 128;
            }
            else return false;
        }
        return false;
    }

    internal static Card Read(JsonElement node, Dictionary<string, JsonObject>? sharedStyles = null)
    {
        // Only compact the exact Studio schema. Any additional property, including
        // a null field, takes the lossless JSON path.
        string? id = null, text = null, color = null, shape = null;
        int x = 0, y = 0, width = 0, height = 0;
        int mask = 0; // bits: 0=id, 1=type, 2=x, 3=y, 4=width, 5=height, 6=text, 7=ext
        bool compact = true;
        bool hasExtraStyle = false;
        JsonElement extElement = default;
        foreach (var prop in node.EnumerateObject())
        {
            var val = prop.Value;
            if (prop.NameEquals("id"u8))
            {
                if (val.ValueKind != JsonValueKind.String) { compact = false; break; }
                id = val.GetString(); mask |= 1;
            }
            else if (prop.NameEquals("type"u8))
            {
                if (!val.ValueEquals("text"u8)) { compact = false; break; }
                mask |= 2;
            }
            else if (prop.NameEquals("x"u8))
            {
                if (val.ValueKind != JsonValueKind.Number || !val.TryGetInt32(out x)) { compact = false; break; }
                mask |= 4;
            }
            else if (prop.NameEquals("y"u8))
            {
                if (val.ValueKind != JsonValueKind.Number || !val.TryGetInt32(out y)) { compact = false; break; }
                mask |= 8;
            }
            else if (prop.NameEquals("width"u8))
            {
                if (val.ValueKind != JsonValueKind.Number || !val.TryGetInt32(out width)) { compact = false; break; }
                mask |= 16;
            }
            else if (prop.NameEquals("height"u8))
            {
                if (val.ValueKind != JsonValueKind.Number || !val.TryGetInt32(out height)) { compact = false; break; }
                mask |= 32;
            }
            else if (prop.NameEquals("text"u8))
            {
                if (val.ValueKind != JsonValueKind.String) { compact = false; break; }
                text = val.GetString(); mask |= 64;
            }
            else if (prop.NameEquals("color"u8))
            {
                if (val.ValueKind != JsonValueKind.String) { compact = false; break; }
                color = val.GetString();
            }
            else if (prop.NameEquals("tessera"u8))
            {
                if (val.ValueKind != JsonValueKind.Object) { compact = false; break; }
                int extMask = 0;
                foreach (var ep in val.EnumerateObject())
                {
                    if (ep.NameEquals("version"u8))
                    {
                        if (ep.Value.ValueKind != JsonValueKind.Number || !ep.Value.TryGetInt32(out int v) || v != 1) { compact = false; break; }
                        extMask |= 1;
                    }
                    else if (ep.NameEquals("shape"u8))
                    {
                        if (ep.Value.ValueKind != JsonValueKind.String) { compact = false; break; }
                        shape = ep.Value.GetString();
                        extMask |= 2;
                    }
                    else
                    {
                        hasExtraStyle = true;
                    }
                }
                if (!compact || extMask != 3) { compact = false; break; }
                extElement = val;
                mask |= 128;
            }
            else
            {
                compact = false; break;
            }
        }
        if (compact && mask == 255)
        {
            if (!hasExtraStyle)
            {
                return new Card(id ?? throw new JsonException("Missing id"), "text",
                    new Rect(x, y, width, height), text, color, shape, null, null);
            }
            JsonObject? extObj;
            if (sharedStyles != null)
            {
                var raw = extElement.GetRawText();
                if (raw.Length <= 256)
                {
                    if (!sharedStyles.TryGetValue(raw, out extObj))
                    {
                        extObj = JsonObject.Create(extElement.Clone())!;
                        _ = extObj.Count;
                        sharedStyles[raw] = extObj;
                    }
                }
                else extObj = JsonObject.Create(extElement.Clone())!;
            }
            else extObj = JsonObject.Create(extElement.Clone())!;
            return new Card(id ?? throw new JsonException("Missing id"), "text",
                new Rect(x, y, width, height), text, color, shape, extObj, null);
        }
        return new Card(JsonObject.Create(node.Clone())!);
    }

    static Rect Integral(Rect b) => new(checked((int)Math.Round(b.X)), checked((int)Math.Round(b.Y)),
        checked((int)Math.Round(b.Width)), checked((int)Math.Round(b.Height)));

    public static Card Create(Rect box, string text, string shape = "text", string? color = null) =>
        new(Guid.NewGuid().ToString("N"), shape == "frame" ? "group" : shape is "file" or "link" or "group" ? shape : "text",
            Integral(box), text, color, shape, null, null);

    JsonObject CopyStyle() => (JsonObject?)styles?.DeepClone() ?? new JsonObject { ["version"] = 1, ["shape"] = Shape };

    internal JsonObject CopyData()
    {
        if (original != null)
        {
            var copy = original.DeepClone().AsObject();
            copy["id"] = Id;
            copy["x"] = (int)Box.X;
            copy["y"] = (int)Box.Y;
            copy["width"] = (int)Box.Width;
            copy["height"] = (int)Box.Height;
            if (Color != null) copy["color"] = Color;
            return copy;
        }
        var fresh = new JsonObject { ["id"] = Id, ["type"] = Type, ["x"] = (int)Box.X, ["y"] = (int)Box.Y, ["width"] = (int)Box.Width, ["height"] = (int)Box.Height, [Field] = Text };
        if (Color != null) fresh["color"] = Color;
        fresh[Extension] = CopyStyle();
        return fresh;
    }

    static readonly JsonEncodedText PropId = JsonEncodedText.Encode("id");
    static readonly JsonEncodedText PropType = JsonEncodedText.Encode("type");
    static readonly JsonEncodedText PropX = JsonEncodedText.Encode("x");
    static readonly JsonEncodedText PropY = JsonEncodedText.Encode("y");
    static readonly JsonEncodedText PropWidth = JsonEncodedText.Encode("width");
    static readonly JsonEncodedText PropHeight = JsonEncodedText.Encode("height");
    static readonly JsonEncodedText PropText = JsonEncodedText.Encode("text");
    static readonly JsonEncodedText PropFile = JsonEncodedText.Encode("file");
    static readonly JsonEncodedText PropUrl = JsonEncodedText.Encode("url");
    static readonly JsonEncodedText PropLabel = JsonEncodedText.Encode("label");
    static readonly JsonEncodedText PropColor = JsonEncodedText.Encode("color");
    static readonly JsonEncodedText PropExt = JsonEncodedText.Encode(Extension);
    static readonly JsonEncodedText PropVersion = JsonEncodedText.Encode("version");
    static readonly JsonEncodedText PropShape = JsonEncodedText.Encode("shape");
    JsonEncodedText FieldName => Type switch { "file" => PropFile, "link" => PropUrl, "text" => PropText, _ => PropLabel };

    internal void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString(PropId, Id);
        writer.WriteString(PropType, Type);
        writer.WriteNumber(PropX, (int)Box.X);
        writer.WriteNumber(PropY, (int)Box.Y);
        writer.WriteNumber(PropWidth, (int)Box.Width);
        writer.WriteNumber(PropHeight, (int)Box.Height);
        if (original != null)
        {
            foreach (var (key, value) in original)
            {
                if (key is "id" or "type" or "x" or "y" or "width" or "height") continue;
                writer.WritePropertyName(key);
                if (value == null) writer.WriteNullValue(); else value.WriteTo(writer);
            }
        }
        else
        {
            writer.WriteString(FieldName, Text);
            if (Color != null) writer.WriteString(PropColor, Color);
            writer.WritePropertyName(PropExt);
            if (styles != null) styles.WriteTo(writer);
            else
            {
                writer.WriteStartObject();
                writer.WriteNumber(PropVersion, 1);
                writer.WriteString(PropShape, Shape);
                writer.WriteEndObject();
            }
        }
        writer.WriteEndObject();
    }

    internal bool IsCompact => original == null && styles == null;
    internal bool CanShareStyle => original == null;
    internal JsonObject? StyleObject => styles;
    internal JsonObject CloneStyle() => CopyStyle();

    internal Card WithSharedStyle(JsonObject sharedStyle, string? color = null, bool setColor = false)
    {
        var copy = (Card)MemberwiseClone();
        copy.styles = sharedStyle;
        if (setColor) copy.Color = color;
        return copy;
    }

    internal Card WithStyleObject(JsonObject nextStyle, string? color) =>
        new(Id, Type, Box, Text, color, Shape, nextStyle, null);

    internal Card Relocate(Rect box, string id)
    {
        var bounds = Integral(box);
        if (bounds.Size != Box.Size) return new(id, Type, bounds, Text, Color, Shape, styles, original);
        var copy = (Card)MemberwiseClone();
        copy.Id = id;
        copy.Box = bounds;
        copy.VisualBox = VisualBox.Translate((Vector)(bounds.Position - Box.Position));
        return copy;
    }

    internal Card Change(Rect? box = null, string? text = null, string? color = null, Action<JsonObject>? style = null)
    {
        if (style == null && text == null && color == null) return Relocate(box ?? Box, Id);
        var bounds = box is Rect r ? Integral(r) : Box;
        if (original == null)
        {
            var next = styles;
            if (style != null) { next = CopyStyle(); style(next); }
            return new(Id, Type, bounds, text ?? Text, color ?? Color, Shape, next, null);
        }
        var copy = CopyData();
        if (text != null) copy[Field] = text;
        if (color != null) copy["color"] = color;
        if (style != null)
        {
            var ext = (copy[Extension] ??= new JsonObject { ["version"] = 1 }).AsObject();
            if (ext["version"]?.ToString() != "1") throw new InvalidOperationException("Unsupported extension version");
            style(ext);
        }
        return new(Id, Type, bounds, null, null, null, copy[Extension] as JsonObject, copy);
    }
}

public sealed partial class Board
{
    // Published states share immutable cards and edges. A gesture commits only on pointer release.
    sealed record State(Card[] Cards, Edge[] Edges, JsonObject Metadata);
    State current = new([], [], new());
    State saved;
    JsonObject metadata => current.Metadata;
    readonly List<State> past = [], future = [];
    public IReadOnlyList<Card> Cards => current.Cards;
    internal Edge[] Edges => current.Edges;
    const string PaletteKey = "tessera.palette.v1";
    public IReadOnlyList<string> CustomColors => (metadata[PaletteKey] as JsonArray ?? []).Select(n => n?.ToString() ?? "").Where(hex => hex.Length == 7 && hex.StartsWith('#') && Avalonia.Media.Color.TryParse(hex, out _)).Take(8).ToArray();
    public void RememberColor(string hex)
    {
        if (hex.Length != 7 || !hex.StartsWith('#') || !Avalonia.Media.Color.TryParse(hex, out _)) return;
        var copy = metadata.DeepClone().AsObject();
        var palette = new JsonArray();
        foreach (var value in CustomColors.Prepend(hex).Distinct(StringComparer.OrdinalIgnoreCase).Take(8)) palette.Add(value);
        copy[PaletteKey] = palette;
        Commit(current.Cards, Edges, copy);
    }
    internal const string LayerKey = "tessera.layers.v1";
    internal const string NoMain = "tessera.noMain.v1";
    internal bool MainRemoved => metadata[NoMain]?.ToString() == "1";
    public IEnumerable<string> Layers
    {
        get
        {
            var names = (metadata[LayerKey] as JsonArray ?? []).Select(x => x?.ToString() ?? "").ToList();
            if (!names.Contains("") && (names.Count == 0 || metadata[NoMain]?.ToString() != "1")) names.Insert(0, "");
            return names.Concat(Cards.Select(c => c.Layer)).Distinct();
        }
    }

    // Layer metadata and JSON Canvas nodes both run from back to front.
    public void ShiftLayer(string name, bool forward)
    {
        var order = Layers.ToList();
        int i = order.IndexOf(name), j = i + (forward ? 1 : -1);
        if (i < 0 || j < 0 || j >= order.Count) return;
        (order[i], order[j]) = (order[j], order[i]);
        var copy = metadata.DeepClone().AsObject();
        copy[LayerKey] = new JsonArray(order.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray());
        Commit(current.Cards, Edges, copy);
    }
    public void DeleteLayer(string name, bool deleteContents = false)
    {
        var order = Layers.ToList();
        if (!order.Remove(name) || order.Count == 0) return;
        var destination = order.Contains("") ? "" : order[0];
        var copy = metadata.DeepClone().AsObject();
        if (name == "") copy[NoMain] = 1;
        copy[LayerKey] = new JsonArray(order.Select(layer => (JsonNode?)JsonValue.Create(layer)).ToArray());
        if (deleteContents)
        {
            var ids = Cards.Where(c => c.Layer == name).Select(c => c.Id).ToHashSet();
            Commit(Cards.Where(c => !ids.Contains(c.Id)).ToArray(), RemainingEdges(ids), copy);
            return;
        }
        Commit(Cards.Select(c => c.Layer == name ? c.Change(style: x => { if (destination == "") x.Remove("layer"); else x["layer"] = destination; }) : c).ToArray(), Edges, copy);
    }
    public void AddLayer(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || Layers.Contains(name)) return;
        var copy = metadata.DeepClone().AsObject();
        (copy[LayerKey] ??= new JsonArray()).AsArray().Add(name);
        Commit(current.Cards, Edges, copy);
    }
    public bool Modified => saved != current;
    public event Action? Changed;
    public Board() => saved = current;
    // States are immutable after publication. A save may finish after the next edit.
    public Board Snapshot() => new Board { current = this.current, saved = this.current };
    public void MarkSaved() => MarkSaved(this);
    public void MarkSaved(Board written) { saved = written.current; Changed?.Invoke(); }

    static readonly JsonDocumentOptions StrictJsonOptions = new() { AllowDuplicateProperties = false };

    public static Board Parse(string json)
    {
        int maxBytes = System.Text.Encoding.UTF8.GetByteCount(json);
        byte[] rented = System.Buffers.ArrayPool<byte>.Shared.Rent(maxBytes);
        try
        {
            int byteCount = System.Text.Encoding.UTF8.GetBytes(json, rented);
            return ParseUtf8(rented.AsMemory(0, byteCount));
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(rented);
        }
    }

    // Recognize only the exact retired namespace. Other vendors may also use
    // .studio keys, and text values must never be rewritten during migration.
    static ReadOnlyMemory<byte> UpgradeExtensions(ReadOnlyMemory<byte> buffer)
    {
        if (buffer.Span.IndexOf(".studio"u8) < 0) return buffer;
        const int prefixLength = 13;
        const string fingerprint = "1263CE2128196C67A2C46FA75E1939B83CDC243AF07AA6E6D01802F6F31318B6";
        var reader = new Utf8JsonReader(buffer.Span);
        MemoryStream? output = null;
        int copied = 0;
        string? section = null, legacy = null;
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            if (reader.CurrentDepth == 1) section = reader.GetString();
            if (reader.CurrentDepth is not (1 or 3) || reader.ValueSpan.IndexOf(".studio"u8) < 0) continue;
            var key = reader.GetString()!;
            if (key.Length < prefixLength) continue;
            var suffix = key[prefixLength..];
            bool known = reader.CurrentDepth == 1
                ? suffix is ".layers.v1" or ".noMain.v1" or ".palette.v1"
                : section == "nodes" && suffix == "" || section == "edges" && suffix is ".route.v1" or ".stroke.v1";
            if (!known) continue;
            if (legacy == null)
            {
                var prefix = key[..prefixLength];
                var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(prefix));
                if (Convert.ToHexString(hash) != fingerprint) continue;
                legacy = prefix;
            }
            if (!key.StartsWith(legacy, StringComparison.Ordinal)) continue;
            output ??= new MemoryStream(buffer.Length);
            int start = (int)reader.TokenStartIndex + 1;
            output.Write(buffer.Span[copied..start]);
            output.Write(System.Text.Encoding.UTF8.GetBytes(Card.Extension + suffix));
            copied = start + reader.ValueSpan.Length;
        }
        if (output == null) return buffer;
        output.Write(buffer.Span[copied..]);
        return output.GetBuffer().AsMemory(0, (int)output.Length);
    }

    public static Board ParseUtf8(ReadOnlyMemory<byte> buffer)
    {
        if (buffer.Span.StartsWith(System.Text.Encoding.UTF8.Preamble)) buffer = buffer[3..];
        buffer = UpgradeExtensions(buffer);
        int byteCount = buffer.Length;
        var reader = new Utf8JsonReader(buffer.Span, isFinalBlock: true, state: default);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new JsonException();

        var board = new Board();
        var topKeys = new HashSet<string>();
        List<Card>? cardList = null;
        List<Edge>? edgeList = null;
        HashSet<string>? cardIds = null;
        Dictionary<string, JsonObject>? sharedStyles = null;
        Dictionary<string, (JsonObject Ext, string Shape)>? compactStyles = null;
        Dictionary<string, JsonObject>? sharedStrokes = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject) break;
            if (reader.TokenType != JsonTokenType.PropertyName) throw new JsonException();
            string propName = reader.GetString()!;
            if (!topKeys.Add(propName)) throw new JsonException("Duplicate property");
            if (!reader.Read()) throw new JsonException();

            if (propName == "nodes")
            {
                if (reader.TokenType == JsonTokenType.Null) continue;
                if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException();
                cardList = new List<Card>(Math.Max(16, byteCount / 240));
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndArray) break;
                    var nodeStart = reader;
                    int sliceStart = (int)reader.TokenStartIndex;
                    if (Card.TryReadCompact(ref reader, buffer, ref compactStyles, out var compactCard))
                    {
                        cardList.Add(compactCard!);
                        continue;
                    }
                    reader = nodeStart;
                    reader.Skip();
                    int sliceEnd = (int)reader.BytesConsumed;
                    using var nodeDoc = JsonDocument.Parse(buffer.Slice(sliceStart, sliceEnd - sliceStart), StrictJsonOptions);
                    sharedStyles ??= [];
                    cardList.Add(Card.Read(nodeDoc.RootElement, sharedStyles));
                }
                cardIds = new HashSet<string>(cardList.Count);
                for (int i = 0; i < cardList.Count; i++)
                    if (!cardIds.Add(cardList[i].Id)) throw new JsonException("Duplicate id");
            }
            else if (propName == "edges")
            {
                if (reader.TokenType == JsonTokenType.Null) continue;
                if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException();
                int remaining = Math.Max(0, byteCount - (int)reader.BytesConsumed);
                edgeList = new List<Edge>(Math.Max(16, remaining / 100));
                bool hasCardLookup = cardIds != null && cardIds.Count > 0;
                var cardLookup = hasCardLookup ? cardIds!.GetAlternateLookup<ReadOnlySpan<char>>() : default;
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndArray) break;
                    var edgeStart = reader;
                    int sliceStart = (int)reader.TokenStartIndex;
                    if (Tessera.Core.Edge.TryReadCompact(ref reader, buffer, hasCardLookup, cardLookup, ref sharedStrokes, out var compactEdge))
                    {
                        edgeList.Add(compactEdge!);
                        continue;
                    }
                    reader = edgeStart;
                    reader.Skip();
                    int sliceEnd = (int)reader.BytesConsumed;
                    using var edgeDoc = JsonDocument.Parse(buffer.Slice(sliceStart, sliceEnd - sliceStart), StrictJsonOptions);
                    edgeList.Add(Tessera.Core.Edge.ReadLossless(edgeDoc.RootElement));
                }
            }
            else
            {
                int sliceStart = (int)reader.TokenStartIndex;
                reader.Skip();
                int sliceEnd = (int)reader.BytesConsumed;
                using var metaDoc = JsonDocument.Parse(buffer.Slice(sliceStart, sliceEnd - sliceStart), StrictJsonOptions);
                board.metadata[propName] = JsonNode.Parse(metaDoc.RootElement.GetRawText());
            }
        }
        if (reader.Read()) throw new JsonException();

        var cards = cardList == null ? [] : cardList.ToArray();
        var edges = edgeList == null ? [] : edgeList.ToArray();
        if (edges.Length > 0)
        {
            var seenIds = cardIds ?? new HashSet<string>(edges.Length);
            seenIds.EnsureCapacity(cards.Length + edges.Length);
            for (int i = 0; i < edges.Length; i++)
                if (!seenIds.Add(edges[i].Id)) throw new JsonException("Duplicate id");
        }
        board.saved = board.current = new(cards, edges, board.metadata);
        return board;
    }

    sealed class PooledByteBuffer(int initialCapacity) : System.Buffers.IBufferWriter<byte>, IDisposable
    {
        byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(initialCapacity);
        int written;
        public ReadOnlySpan<byte> WrittenSpan => buffer.AsSpan(0, written);
        public void Advance(int count) => written += count;
        public Memory<byte> GetMemory(int sizeHint = 0) { Ensure(sizeHint); return buffer.AsMemory(written); }
        public Span<byte> GetSpan(int sizeHint = 0) { Ensure(sizeHint); return buffer.AsSpan(written); }
        void Ensure(int sizeHint)
        {
            int needed = written + Math.Max(sizeHint, 256);
            if (needed <= buffer.Length) return;
            var next = System.Buffers.ArrayPool<byte>.Shared.Rent(Math.Max(needed, buffer.Length * 2));
            Buffer.BlockCopy(buffer, 0, next, 0, written);
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
            buffer = next;
        }
        public void Dispose() { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); buffer = []; }
    }

    static readonly JsonEncodedText PropNodes = JsonEncodedText.Encode("nodes");
    static readonly JsonEncodedText PropEdges = JsonEncodedText.Encode("edges");

    public string Serialize()
    {
        using var buffer = new PooledByteBuffer(Math.Max(256, Cards.Count * 280 + Edges.Length * 160));
        WriteJson(buffer);
        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public void WriteUtf8(Stream destination)
    {
        using var buffer = new PooledByteBuffer(Math.Max(256, Cards.Count * 280 + Edges.Length * 160));
        WriteJson(buffer);
        destination.Write(buffer.WrittenSpan);
    }

    void WriteJson(PooledByteBuffer buffer)
    {
        using (var writer = new Utf8JsonWriter(buffer, new()
        {
            Indented = true,
            NewLine = "\n",
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }))
        {
            writer.WriteStartObject();
            foreach (var (key, value) in metadata)
            {
                writer.WritePropertyName(key);
                if (value == null) writer.WriteNullValue(); else value.WriteTo(writer);
            }
            writer.WriteStartArray(PropNodes);
            var cards = current.Cards;
            for (int i = 0; i < cards.Length; i++) cards[i].Write(writer);
            writer.WriteEndArray();
            writer.WriteStartArray(PropEdges);
            var edges = current.Edges;
            for (int i = 0; i < edges.Length; i++) edges[i].Write(writer);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        buffer.GetSpan(1)[0] = 10;
        buffer.Advance(1);
    }

    public void ReplaceFrom(Board other) => Commit(other.current.Cards, other.Edges, other.metadata);

    internal void Commit(Card[] cards, Edge[] edges, JsonObject? root = null)
    {
        var meta = root ?? metadata;
        bool LayerOrderChanged()
        {
            if (root != null || cards.Length != Cards.Count) return true;
            for (int i = 0; i < cards.Length; i++)
                if (!ReferenceEquals(cards[i], current.Cards[i]) && cards[i].Layer != current.Cards[i].Layer) return true;
            return false;
        }
        if (meta[LayerKey] is JsonArray layers && LayerOrderChanged())
        {
            var rank = layers.Select(x => x?.ToString() ?? "").Distinct().Select((key, i) => (key, i))
                .ToDictionary(pair => pair.key, pair => pair.i);
            int Rank(Card c) => rank.GetValueOrDefault(c.Layer, c.Layer == "" ? -1 : rank.Count);
            for (int i = 1; i < cards.Length; i++)
            {
                if (Rank(cards[i - 1]) <= Rank(cards[i])) continue;
                cards = cards.OrderBy(Rank).ToArray();
                break;
            }
        }
        past.Add(current);
        if (past.Count > 64) past.RemoveAt(0);
        future.Clear();
        current = new(cards, edges, root ?? metadata);
        ClearJumps();
        Changed?.Invoke();
    }

    void Restore(List<State> source, List<State> target)
    {
        if (source.Count == 0) return;
        target.Add(current);
        current = source[^1];
        source.RemoveAt(source.Count - 1);
        ClearJumps();
        Changed?.Invoke();
    }
    public void Undo() => Restore(past, future);
    public void Redo() => Restore(future, past);
    void ValidateAdd(params Card[] cards)
    {
        // Existing IDs have already been validated. Avoid rebuilding a full set for one insertion.
        if (cards.Length == 1)
        {
            string id = cards[0].Id;
            foreach (var existing in current.Cards) if (existing.Id == id) throw new ArgumentException("Duplicate id");
            foreach (var edge in Edges) if (edge.Id == id) throw new ArgumentException("Duplicate id");
            return;
        }
        var seen = new HashSet<string>(current.Cards.Length + cards.Length + Edges.Length);
        for (int i = 0; i < current.Cards.Length; i++) seen.Add(current.Cards[i].Id);
        for (int i = 0; i < Edges.Length; i++) seen.Add(Edges[i].Id);
        for (int i = 0; i < cards.Length; i++)
            if (!seen.Add(cards[i].Id)) throw new ArgumentException("Duplicate id");
    }
    public void Add(params Card[] cards)
    {
        ValidateAdd(cards);
        if (cards.Length == 1 && cards[0].IsFrame) Commit([.. cards, .. Cards], Edges);
        else Commit([.. Cards, .. cards], Edges);
    }
    internal void Update(ISet<string> ids, Func<Card, Card> change)
    {
        if (ids.Count == 0) return;
        var copy = (Card[])current.Cards.Clone();
        if (ids.Count == 1)
        {
            var id = ids.First();
            for (int i = 0; i < copy.Length; i++)
            {
                if (copy[i].Id != id) continue;
                copy[i] = change(copy[i]);
                Commit(copy, Edges);
                return;
            }
            return;
        }
        for (int i = 0; i < copy.Length; i++) if (ids.Contains(copy[i].Id)) copy[i] = change(copy[i]);
        Commit(copy, Edges);
    }
    public void Move(ISet<string> ids, Vector delta) => Update(ids, c => c.Change(c.Box.Translate(delta)));
    public void Delete(ISet<string> ids) => Commit(Cards.Where(c => !ids.Contains(c.Id)).ToArray(),
        RemainingEdges(ids));
    Edge[] RemainingEdges(ISet<string> ids) =>
        Edges.Where(e => !ids.Contains(e.Id) && !ids.Contains(e.FromNode)
            && !ids.Contains(e.ToNode)).ToArray();
    internal static Edge Edge(string from, string to, string? start = null, string? end = null, string? label = null) =>
        Tessera.Core.Edge.Create(from, to, start, end, label);
    public void Connect(string from, string to, string? start = null, string? end = null) =>
        Commit(current.Cards, [.. Edges, Edge(from, to, start, end)]);
    public void AddDiagram(Card[] cards, params (int From, int To, string? Label)[] links)
    {
        ValidateAdd(cards);
        var edges = new Edge[links.Length];
        for (int i = 0; i < links.Length; i++)
            edges[i] = Edge(cards[links[i].From].Id, cards[links[i].To].Id, label: links[i].Label);
        Commit([.. Cards, .. cards], [.. Edges, .. edges]);
    }
    public string Svg(Func<string, byte[]?>? image = null, bool includeViewerData = false) => Scene.Export(this, image, includeViewerData);
}
