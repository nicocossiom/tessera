using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using Svg.Skia;

namespace Tessera.Editor;

public static partial class VectorImages
{
    public readonly record struct RasterizedBitmap(Bitmap Bitmap, int Width, int Height, float Scale);


    // Excalidraw embeds the editable scene in comments. Never pass it to the renderer.
    public const int MaxDrawingSize = 16_000_000;
    static readonly XmlReaderSettings SafeXml = new()
    {
        IgnoreComments = true,
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = 1_000_000
    };

    [GeneratedRegex(@"^url\(#[\w-]+\)$")]
    private static partial Regex LocalUrlRefRegex();

    static bool IsAllowedElement(string localName) => localName is "svg" or "g" or "defs" or "rect" or "path"
        or "circle" or "ellipse" or "line" or "polyline" or "polygon" or "text" or "tspan"
        or "linearGradient" or "radialGradient" or "stop" or "clipPath" or "marker" or "title" or "desc" or "a";

    static bool IsPaintOrRefContainer(string localName) => localName is "marker" or "clipPath" or "linearGradient" or "radialGradient";

    static void CountRemovedSubtree(XElement element, int depth, ref int remaining)
    {
        for (var node = element.FirstNode; node != null; node = node.NextNode)
        {
            if (node is not XElement child) continue;
            int childDepth = depth + 1;
            if (--remaining < 0 || childDepth >= 32) throw new InvalidDataException();
            CountRemovedSubtree(child, childDepth, ref remaining);
        }
    }

    static void Sanitize(XElement element, int depth, ref int remaining, bool inPaintOrRef, ref int images)
    {
        if (--remaining < 0 || depth >= 32) throw new InvalidDataException();
        var localName = element.Name.LocalName;
        // Accept only bounded, embedded PNGs. Rebuild the element without other attributes or children.
        if (localName == "image" && images-- > 0 && !inPaintOrRef && !element.HasElements)
        {
            XNamespace link = "http://www.w3.org/1999/xlink";
            const string prefix = "data:image/png;base64,";
            if ((string?)element.Attribute(link + "href") is { Length: < 3200000 } uri &&
                uri.StartsWith(prefix, StringComparison.Ordinal))
            {
                using var data = SKData.CreateCopy(Convert.FromBase64String(uri[prefix.Length..]));
                using var codec = SKCodec.Create(data);
                if (codec is { EncodedFormat: SKEncodedImageFormat.Png, Info.Width: <= 768, Info.Height: <= 768 })
                {
                    var geometry = new[] { "x", "y", "width", "height" }.Select(k =>
                        new XAttribute(k, (double?)element.Attribute(k) ?? 0)).ToArray();
                    element.RemoveAll();
                    element.Add(geometry, new XAttribute(link + "href", uri));
                    return;
                }
            }
        }
        if (!IsAllowedElement(localName))
        {
            CountRemovedSubtree(element, depth, ref remaining);
            element.Remove();
            return;
        }
        bool nextInPaintOrRef = inPaintOrRef || IsPaintOrRefContainer(localName);
        for (var attr = element.FirstAttribute; attr != null;)
        {
            var next = attr.NextAttribute;
            if (!attr.IsNamespaceDeclaration)
            {
                var name = attr.Name.LocalName;
                if (name is "href" or "src" or "style" or "base" or "filter"
                    || name.StartsWith("on", StringComparison.OrdinalIgnoreCase)
                    || (attr.Value.Contains("url", StringComparison.OrdinalIgnoreCase)
                        && (nextInPaintOrRef || !LocalUrlRefRegex().IsMatch(attr.Value))))
                {
                    attr.Remove();
                }
            }
            attr = next;
        }
        for (var node = element.FirstNode; node != null;)
        {
            var next = node.NextNode;
            if (node is XElement child)
                Sanitize(child, depth + 1, ref remaining, nextInPaintOrRef, ref images);
            node = next;
        }
    }

    // Only static drawing primitives. No external resources, CSS, scripts or nested documents.
    public static RasterizedBitmap RasterizeToBitmap(string svg, float density, bool drawing = false, int maxWidth = 2400, int maxHeight = 1800)
    {
        var settings = SafeXml.Clone();
        if (drawing) settings.MaxCharactersInDocument = MaxDrawingSize;
        using var reader = XmlReader.Create(new StringReader(svg.TrimStart('\uFEFF')), settings);
        return RasterizeReaderToBitmap(reader, density, maxWidth, maxHeight, drawing ? 16 : 0);
    }

    public static RasterizedBitmap RasterizeFileToBitmap(string filePath, float density, bool drawing = false, int maxWidth = 2400, int maxHeight = 1800)
    {
        var settings = SafeXml.Clone();
        if (drawing) settings.MaxCharactersInDocument = MaxDrawingSize;
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = XmlReader.Create(stream, settings);
        return RasterizeReaderToBitmap(reader, density, maxWidth, maxHeight,
            filePath.EndsWith(".canvas.svg", StringComparison.OrdinalIgnoreCase) ? 16 : 0);
    }

    private static RasterizedBitmap RasterizeReaderToBitmap(XmlReader reader, float density, int maxWidth, int maxHeight, int images = 0)
    {
        var root = XElement.Load(reader);
        if (root.Name.LocalName != "svg") throw new InvalidDataException();
        int remaining = 4000;
        Sanitize(root, 0, ref remaining, false, ref images);
        // Empty SVGs are valid transparent assets. Give Skia a drawable viewport.
        if (!root.HasElements && root.Attribute("width") != null && root.Attribute("height") != null)
            root.Add(new XElement(root.Name.Namespace + "rect", new XAttribute("width", "1"),
                new XAttribute("height", "1"), new XAttribute("fill", "transparent")));

        using var vector = new SKSvg();
        using var sanitizedReader = root.CreateReader();
        var picture = vector.Load(sanitizedReader) ?? throw new InvalidDataException();
        var rect = picture.CullRect;
        if (!(rect.Width > 0 && rect.Height > 0 && rect.Width <= 8192 && rect.Height <= 8192)) throw new InvalidDataException();
        int capW = Math.Clamp(maxWidth, 1, 4096);
        int capH = Math.Clamp(maxHeight, 1, 4096);
        float scale = Math.Min(density, Math.Min(capW / rect.Width, capH / rect.Height));
        int width = (int)Math.Ceiling(rect.Width * scale);
        int height = (int)Math.Ceiling(rect.Height * scale);
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096) throw new InvalidDataException();

        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var skBitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(skBitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(scale);
            canvas.Translate(-rect.Left, -rect.Top);
            canvas.DrawPicture(picture);
        }
        var bitmap = new Bitmap(
            PixelFormat.Bgra8888,
            AlphaFormat.Premul,
            skBitmap.GetPixels(),
            new PixelSize(width, height),
            new Vector(96, 96),
            skBitmap.RowBytes);
        return new RasterizedBitmap(bitmap, width, height, scale);
    }
}
