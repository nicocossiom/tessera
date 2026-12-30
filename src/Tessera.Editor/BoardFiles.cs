using Tessera.Canvas;
using SkiaSharp;

namespace Tessera.Editor;

public sealed class BoardFiles
{
    string svg = "", source = "", docs = "";
    readonly Dictionary<string, byte[]> staged = [];
    readonly object assetLock = new();
    public string? SourcePath => source.Length == 0 ? null : source;

    public BoardFiles() => Board = new Board();

    // Stable relative names also keep images referenced by undo history valid.
    string? Stage(byte[] bytes, string extension)
    {
        lock (assetLock)
        {
            if (SourcePath != null) return null;
            var name = $"images/diagram-{Guid.NewGuid():N}{extension}";
            staged.Add(name, bytes);
            return name;
        }
    }

    public void SaveFirst(string path) => WriteDraft(path, Board, true);

    internal void WriteDraft(string path, Board snapshot, bool adopt)
    {
        lock (assetLock)
        {
            if (SourcePath != null) throw new InvalidOperationException("Already saved.");
            path = Path.GetFullPath(path);
            var target = new BoardFiles(Path.GetDirectoryName(path)!, path + ".svg", true);
            if (Path.Exists(path) || Path.Exists(target.svg))
                throw new IOException("That name is already in use. Choose a new name.");
            var created = new List<string>();
            try
            {
                foreach (var (name, bytes) in staged)
                {
                    if (!adopt && !snapshot.Cards.Any(c => c.Type == "file" && c.Text == name)) continue;
                    var file = Path.Combine(target.docs, name);
                    if (!target.Inside(file)) throw new IOException("Invalid images folder.");
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    if (File.Exists(file) && new FileInfo(file).Length == bytes.Length &&
                        bytes.AsSpan().SequenceEqual(File.ReadAllBytes(file))) continue;
                    using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
                    created.Add(file);
                    output.Write(bytes);
                }
                target.Write(snapshot);
            }
            catch
            {
                foreach (var file in created)
                    try { File.Delete(file); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { System.Diagnostics.Trace.TraceWarning(ex.Message); }
                throw;
            }
            if (!adopt) return;
            (docs, source, svg) = (target.docs, target.source, target.svg);
            (sourceDigest, previewDigest) = (target.sourceDigest, target.previewDigest);
            staged.Clear();
        }
        Board.MarkSaved();
    }
    string? sourceDigest, previewDigest;

    static string Digest(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }
    public Board Board { get; }

    public static bool ValidName(string name) =>
        name.Length is > 0 and <= 120 && name == name.Trim() && name[0] != '.' && name[^1] != '.' &&
        name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.') &&
        !System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static string Create(string docs, string stem)
    {
        if (!ValidName(stem)) throw new ArgumentException(nameof(stem));
        var folder = Directory.CreateDirectory(Path.Combine(docs, "images")).FullName;
        int n = 2;
        var file = Path.Combine(folder, stem + ".canvas.svg");
        while (Path.Exists(file) || Path.Exists(file[..^4]))
            file = Path.Combine(folder, $"{stem}-{n++}.canvas.svg");
        new BoardFiles(docs, file, true).Save();
        return file;
    }

    public BoardFiles(string docs, string file, bool create = false)
    {
        this.docs = Path.GetFullPath(docs);
        svg = Path.GetFullPath(file);
        if (!svg.EndsWith(".canvas.svg", StringComparison.OrdinalIgnoreCase) || !Inside(svg))
            throw new InvalidDataException(file);
        source = svg[..^4];
        if (!Inside(source)) throw new InvalidDataException(source);
        if (create) Board = new Board();
        else
        {
            var bytes = File.ReadAllBytes(source);
            sourceDigest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            previewDigest = File.Exists(svg) ? Digest(svg) : null;
            Board = Board.ParseUtf8(bytes);
        }
    }

    bool Inside(string file)
    {
        var relative = Path.GetRelativePath(docs, file);
        if (Path.IsPathRooted(relative) || relative.StartsWith("..") || relative.Contains(':')) return false;
        for (string? p = file; p != null && !p.Equals(docs, StringComparison.OrdinalIgnoreCase); p = Path.GetDirectoryName(p))
            if ((File.Exists(p) || Directory.Exists(p)) && File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)) return false;
        return true;
    }

    public static readonly string[] ImagePatterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif"];
    public record ImageAsset(string Path, int Width, int Height);

    public string? StoreImage(string url)
    {
        if (!url.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) || url.Length > 16_000_000) return null;
        int offset = url.IndexOf(";base64,", StringComparison.OrdinalIgnoreCase);
        if (offset < 0) return null;
        var bytes = Convert.FromBase64String(url[(offset+8)..]);
        if (url.StartsWith("data:image/svg+xml;", StringComparison.OrdinalIgnoreCase))
        {
            using var raster = VectorImages.RasterizeToBitmap(System.Text.Encoding.UTF8.GetString(bytes), 2).Bitmap;
            using var encoded = new MemoryStream();
            raster.Save(encoded, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            bytes = encoded.ToArray();
        }
        return StoreRaster(bytes)?.Path;
    }

    internal ImageAsset? StoreRaster(byte[] bytes)
    {
        if (bytes.Length is 0 or > 12_000_000) return null;
        using var codec = SKCodec.Create(new MemoryStream(bytes));
        if (codec == null || (long)codec.Info.Width * codec.Info.Height > 16_000_000) return null;
        using var bitmap = SKBitmap.Decode(codec);
        using var png = bitmap?.Encode(SKEncodedImageFormat.Png, 100);
        if (png == null || png.Size > 12_000_000) return null;
        if (SourcePath == null && Stage(png.ToArray(), ".png") is string stagedName) return new(stagedName, codec.Info.Width, codec.Info.Height);
        string folder = Path.Combine(docs, "images");
        if (!Inside(folder)) return null;
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "diagram-" + Guid.NewGuid().ToString("N") + ".png");
        using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
        png.SaveTo(output);
        return new("images/" + Path.GetFileName(file), codec.Info.Width, codec.Info.Height);
    }

    public ImageAsset? ImportImage(string path)
    {
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (!ImagePatterns.Contains("*" + ext) || new FileInfo(path).Length is <= 0 or > 12_000_000) return null;
            var bytes = File.ReadAllBytes(path);
            using var stream = new MemoryStream(bytes);
            using var codec = SKCodec.Create(stream);
            if (codec == null || (long)codec.Info.Width * codec.Info.Height > 16_000_000) return null;
            using var decoded = SKBitmap.Decode(codec);
            if (decoded == null) return null;

            if (Stage(bytes, ext) is string name) return new(name, decoded.Width, decoded.Height);

            // Keep manual assets linked. External originals are never moved or overwritten.
            if (!Inside(path))
            {
                var folder = Path.Combine(docs, "images");
                if (!Inside(folder)) return null;
                Directory.CreateDirectory(folder);
                var stem = Path.GetFileNameWithoutExtension(path);
                if (!ValidName(stem)) stem = "image";
                for (int n = 1; ; n++)
                {
                    path = Path.Combine(folder, stem + (n == 1 ? "" : "-" + n) + ext);
                    if (!Inside(path)) return null;
                    if (File.Exists(path))
                    {
                        if (new FileInfo(path).Length == bytes.Length && bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path))) break;
                        continue;
                    }
                    using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                    output.Write(bytes);
                    break;
                }
            }
            return new(Path.GetRelativePath(docs, path).Replace('\\', '/'), decoded.Width, decoded.Height);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    public byte[]? Image(string path) => Image(path, 768);
    public byte[]? ExportImage(string path) => Image(path, 4096);

    byte[]? Image(string path, int limit)
    {
        try
        {
            if (Path.IsPathRooted(path) || !ImagePatterns.Contains("*" + Path.GetExtension(path).ToLowerInvariant())) return null;
            byte[]? data;
            lock (assetLock)
            {
                staged.TryGetValue(path, out data);
                if (data == null && SourcePath == null) return null;
            }
            var file = data == null ? Path.GetFullPath(path, docs) : "";
            if (data == null && (!Inside(file) || !File.Exists(file) || new FileInfo(file).Length > 12_000_000)) return null;
            using var codec = data == null ? SKCodec.Create(file) : SKCodec.Create(new MemoryStream(data));
            if (codec == null || (long)codec.Info.Width * codec.Info.Height > 16_000_000) return null;
            using var original = SKBitmap.Decode(codec);
            if (original == null) return null;
            var k = Math.Min(1, (double)limit / Math.Max(original.Width, original.Height));
            using var thumb = original.Resize(new SKImageInfo(Math.Max(1, (int)(original.Width * k)), Math.Max(1, (int)(original.Height * k))),
                new SKSamplingOptions(SKFilterMode.Linear));
            using var png = thumb?.Encode(SKEncodedImageFormat.Png, 100);
            return png?.ToArray();
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    public void Save()
    {
        Write(Board);
        Board.MarkSaved();
    }

    public void Write(Board snapshot)
    {
        if (SourcePath == null) throw new InvalidOperationException("Choose a destination first.");
        var drawing = snapshot.Svg(Image, includeViewerData: true);
        string suffix = "." + Guid.NewGuid().ToString("N");
        string temp = source + suffix, render = svg + suffix, backup = temp + ".bak";
        try
        {
            if (!Inside(source) || !Inside(svg)) throw new InvalidDataException(source);
            using (var output = File.Create(temp)) snapshot.WriteUtf8(output);
            File.WriteAllText(render, drawing);
            var nextSource = Digest(temp);
            var nextPreview = Digest(render);
            if (!Inside(source) || !Inside(svg) ||
                (File.Exists(source) ? Digest(source) : null) != sourceDigest ||
                (File.Exists(svg) ? Digest(svg) : null) != previewDigest)
                throw new IOException(EditorDefaults.Language == "es" ? "Archivo modificado fuera de la pizarra." : "Board files changed on disk.");
            if (sourceDigest == null) File.Move(temp, source);
            else File.Replace(temp, source, backup);
            try { File.Move(render, svg, previewDigest != null); }
            catch
            {
                if (sourceDigest == null) File.Delete(source);
                else File.Move(backup, source, true);
                throw;
            }
            sourceDigest = nextSource;
            previewDigest = nextPreview;
            File.Delete(backup);
        }
        finally { File.Delete(temp); File.Delete(render); }
    }
}
