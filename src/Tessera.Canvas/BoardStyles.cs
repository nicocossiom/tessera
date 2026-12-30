using Avalonia;
using System.Text.Json.Nodes;

namespace Tessera.Canvas;

public sealed partial class BoardView
{
    // Keep an independent style snapshot across windows without retaining document objects.
    sealed record StyleSample(string? Color, Dictionary<string, string?> Fields);
    static StyleSample? sample;
    public bool CanCopyStyle => selected.Count == 1 && CanStyle && StyleTarget != null;
    public bool CanPasteStyle => sample != null && CanStyle && selected.Count > 0;

    public void CopyStyle()
    {
        if (!CanCopyStyle || StyleTarget is not { } c) return;
        var fields = new Dictionary<string, string?>();
        void Include(params string[] names)
        {
            foreach (var name in names) fields[name] = c.Style(name);
        }
        Include("dash", "weight", "font", "size", "textColor", "align", "verticalAlign");
        if (c.Shape is not ("ink" or "plain" or "symbol")) Include("fill", "fillOpacity");
        if (c.Symbol != null) Include("symbolColor", "symbolSize", "symbolWeight", "placement");
        if (c.SupportsRadius) fields["radius"] = c.CornerRadius.ToString();
        if (c.IsLine)
        {
            Include("head", "headSize", "jump");
            fields["fromEnd"] = StartsWithArrow ? "arrow" : "none";
            fields["toEnd"] = EndsWithArrow ? "arrow" : "none";
        }
        sample = new(c.Color, fields);
    }

    sealed class PasteStyleComparer : IEqualityComparer<(JsonObject? Style, string Shape, int Flags)>
    {
        public static readonly PasteStyleComparer Instance = new();
        public bool Equals((JsonObject? Style, string Shape, int Flags) x, (JsonObject? Style, string Shape, int Flags) y) =>
            ReferenceEquals(x.Style, y.Style) && x.Shape == y.Shape && x.Flags == y.Flags;
        public int GetHashCode((JsonObject? Style, string Shape, int Flags) obj) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Style), obj.Shape, obj.Flags);
    }

    public void PasteStyle()
    {
        if (!CanPasteStyle || sample is not { } style) return;
        static void Set(JsonObject obj, string key, string? value)
        {
            if (value == null) obj.Remove(key);
            else obj[key] = value;
        }
        void ApplyExt(JsonObject ext, Card target, bool wire, JsonObject? wireData = null)
        {
            foreach (var (key, value) in style.Fields)
            {
                if (key == "radius" && !target.SupportsRadius) continue;
                if (key is "fill" or "fillOpacity" && target.Shape is "ink" or "plain" or "symbol") continue;
                if (key is "symbolColor" or "symbolSize" or "symbolWeight" or "placement" && target.Symbol == null) continue;
                if (key is "head" or "headSize" or "jump" or "fromEnd" or "toEnd" && !target.IsLine) continue;
                if (wire && key is "fromEnd" or "toEnd") Set(wireData!, key, value);
                else Set(ext, wire && key == "dash" ? "style" : key, value);
            }
        }
        void Apply(JsonObject data, Card target, bool wire)
        {
            Set(data, "color", style.Color);
            var extension = wire ? Scene.StrokeKey : Card.Extension;
            data[extension] ??= wire ? new JsonObject() : new JsonObject { ["version"] = 1 };
            if (data[extension] is not JsonObject ext) return;
            ApplyExt(ext, target, wire, wire ? data : null);
        }
        if (WireCard is { } wire) ChangeEdges(edge => Apply(edge, wire, true));
        else
        {
            Dictionary<(JsonObject?, string, int), JsonObject>? shared = null;
            board.Update(selected, c =>
            {
                if (c.CanShareStyle)
                {
                    if (c.Shape == "ink")
                    {
                        var ext = c.CloneStyle();
                        ApplyExt(ext, c, false);
                        return c.WithStyleObject(ext, style.Color);
                    }
                    shared ??= new(PasteStyleComparer.Instance);
                    int flags = (c.Symbol != null ? 1 : 0) | (c.IsLine ? 2 : 0) | (c.SupportsRadius ? 4 : 0);
                    var groupKey = (c.StyleObject, c.Shape, flags);
                    if (!shared.TryGetValue(groupKey, out var sharedExt))
                    {
                        sharedExt = c.CloneStyle();
                        ApplyExt(sharedExt, c, false);
                        _ = sharedExt.Count;
                        shared[groupKey] = sharedExt;
                    }
                    return c.WithSharedStyle(sharedExt, style.Color, setColor: true);
                }
                var data = c.CopyData();
                Apply(data, c, false);
                return new Card(data);
            });
        }
    }

    bool ShowRadiusGrip(Card c, Rect box) => c.SupportsRadius && Math.Min(box.Width, box.Height) * Zoom >= 44;
    double DisplayRadius(Card c, Rect box) => drag == "radius" && Selection == c ? PreviewRadius(c) : Scene.Radius(c, box);
    const double GripScale = .65;
    Point RadiusGrip(Card c, Rect box)
    {
        var offset = 11 / Zoom + Math.Min(DisplayRadius(c, box), Math.Min(box.Width, box.Height) / 2) * GripScale;
        return box.TopLeft + new Point(offset, offset);
    }
    bool OnRadiusGrip(Point at, double tolerance = 8) =>
        tool == Tool.Select && Selection is { } c && ShowRadiusGrip(c, c.Box) &&
        ((Vector)(c.Local(at) - RadiusGrip(c, c.Box))).Length * Zoom <= tolerance && CanStyle;

    int PreviewRadius(Card c)
    {
        var d = c.Local(last) - c.Local(start);
        var delta = Math.Abs(d.X) > Math.Abs(d.Y) ? d.X : d.Y;
        return Math.Clamp(c.CornerRadius + (int)Math.Round(delta / GripScale), 0, c.MaxRadius);
    }
}
