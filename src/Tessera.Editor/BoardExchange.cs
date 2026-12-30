using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Tessera.Canvas;
using System.Text;
using System.Text.Json;
using Avalonia.Media.Imaging;

namespace Tessera.Editor;

public partial class BoardWindow
{
    readonly BoardFiles exchangeFiles;
    public static readonly DataFormat<Board> LocalDrawing = DataFormat.CreateInProcessFormat<Board>("studio-canvas-snapshot");
    static readonly DataFormat<string> NativeDrawing = DataFormat.CreateStringApplicationFormat("studio-canvas");
    static readonly DataFormat<byte[]> DrawingImages = DataFormat.CreateBytesApplicationFormat("tessera-images");
    static readonly DataFormat<byte[]> HtmlFormat = DataFormat.CreateBytesPlatformFormat(
        OperatingSystem.IsWindows() ? "HTML Format" : OperatingSystem.IsMacOS() ? "public.html" : "text/html");

    // CF_HTML offsets refer to UTF-8 bytes from the start of the header.
    public static byte[] ClipboardHtml(string fragment)
    {
        const string prefix = "<html><body><!--StartFragment-->", suffix = "<!--EndFragment--></body></html>";
        static string Header(int start, int end) => FormattableString.Invariant($"Version:1.0\r\nStartHTML:{start:D10}\r\nEndHTML:{end + suffix.Length:D10}\r\nStartFragment:{start + prefix.Length:D10}\r\nEndFragment:{end:D10}\r\n");
        int start = Header(0, 0).Length;
        return Encoding.UTF8.GetBytes(Header(start, start + prefix.Length + Encoding.UTF8.GetByteCount(fragment)) + prefix + fragment + suffix + "\0");
    }

    // Rasterization needs the UI thread. Keep only the distinct icons for this transfer.
    static Func<Card, byte[]?> PrepareIcons(Board source)
    {
        static (string?, string, double) Key(Card c) => (c.Symbol, c.SymbolColor, c.SymbolWeight);
        var icons = source.Cards.Where(c => c.Symbol != null).DistinctBy(Key).ToDictionary(Key, DrawingExchange.SymbolPng);
        return c => icons.GetValueOrDefault(Key(c));
    }

    async Task CopyExternal(BoardView view, bool tldraw)
    {
        try
        {
            if (Clipboard is not { } clipboard || view.SelectionCount == 0) return;
            var source = view.SelectionBoard();
            var symbols = PrepareIcons(source);
            var text = tldraw
                ? DrawingExchange.Tldraw(source, true, exchangeFiles.ExportImage, symbols, view.IsDarkPaper)
                : DrawingExchange.Excalidraw(source, true, exchangeFiles.ExportImage, symbols, view.IsDarkPaper);
            var item = DataTransferItem.CreateText(text);
            if (tldraw) item.Set(HtmlFormat, OperatingSystem.IsWindows() ? ClipboardHtml(text) : Encoding.UTF8.GetBytes(text));
            await PublishClipboard(clipboard, item);
        }
        catch (Exception ex) { await Dialogs.Warn(this, T("Clipboard", "Portapapeles"), ex.Message); }
    }

    void PastePng(BoardView view, byte[] png)
    {
        var asset = exchangeFiles.StoreRaster(png)
            ?? throw new InvalidDataException(T("Invalid or oversized image.", "Imagen inválida o demasiado grande."));
        InsertImages(view, [asset], view.World(view.ViewCenter));
        view.Focus();
    }

    async Task ExchangeClipboard(BoardView view, bool paste)
    {
        try
        {
            if (Clipboard is not { } clipboard || view.IsInteracting) return;
            if (!paste)
            {
                if (view.SelectionCount == 0) return;
                var source = view.SelectionBoard();
                var item = new DataTransferItem();
                item.Set(LocalDrawing, source);
                item.Set(NativeDrawing, source.Serialize);
                var images = source.Cards.Where(c => c.Type == "file").Select(c => c.Text)
                    .Distinct().ToDictionary(path => path, exchangeFiles.ExportImage);
                if (images.Count != 0) item.Set(DrawingImages, () => JsonSerializer.SerializeToUtf8Bytes(images));
                await PublishClipboard(clipboard, item);
                return;
            }
            Board incoming;
            Dictionary<string, string>? replacements = null;
            bool nativeCopy = true;
            if (await clipboard.TryGetValueAsync(LocalDrawing) is { } snapshot) incoming = snapshot;
            else if (await clipboard.TryGetValueAsync(NativeDrawing) is { Length: > 0 } native) incoming = Board.Parse(native);
            else
            {
                nativeCopy = false;
                var bytes = await clipboard.TryGetValueAsync(HtmlFormat);
                var html = bytes == null ? "" : Encoding.UTF8.GetString(bytes);
                var text = await clipboard.TryGetTextAsync() ?? "";
                if (html.Contains("<div data-tldraw", StringComparison.Ordinal)) incoming = DrawingExchange.ReadTldraw(html, exchangeFiles.StoreImage);
                else if (text.Contains("<div data-tldraw", StringComparison.Ordinal) || text.Contains("\"tldrawFileFormatVersion\"", StringComparison.Ordinal))
                    incoming = DrawingExchange.ReadTldraw(text, exchangeFiles.StoreImage);
                else if (text.TrimStart().StartsWith('{') && text.Contains("\"elements\"", StringComparison.Ordinal)) incoming = DrawingExchange.ReadExcalidrawFile(text, exchangeFiles.StoreImage);
                else if (await clipboard.TryGetValueAsync(PngFormat) is { Length: > 0 } png) { PastePng(view, png); return; }
                else if (await clipboard.TryGetBitmapAsync() is { } bitmap)
                {
                    using var data = new MemoryStream();
                    bitmap.Save(data, PngBitmapEncoderOptions.Default);
                    PastePng(view, data.ToArray());
                    return;
                }
                else return;
            }
            if (nativeCopy && incoming.Cards.Any(c => c.Type == "file") &&
                await clipboard.TryGetValueAsync(DrawingImages) is { Length: > 0 } assets)
            {
                var images = JsonSerializer.Deserialize<Dictionary<string, byte[]?>>(assets);
                replacements = [];
                foreach (var path in incoming.Cards.Where(c => c.Type == "file").Select(c => c.Text).Distinct())
                {
                    if (images?.GetValueOrDefault(path) is not { } image) continue;
                    if (exchangeFiles.ExportImage(path) is { } existing && image.AsSpan().SequenceEqual(existing)) continue;
                    replacements[path] = exchangeFiles.StoreRaster(image)?.Path
                        ?? throw new InvalidDataException(T("Could not paste image.", "No se pudo pegar la imagen."));
                }
            }
            if (incoming.Cards.Count == 0) throw new InvalidDataException(T("No supported shapes.", "No hay formas compatibles."));
            view.Paste(incoming, replacements);
            view.Focus();
        }
        catch (Exception ex) { await Dialogs.Warn(this, T("Clipboard", "Portapapeles"), ex.Message); }
    }

    async Task ExportDrawing(Board board, BoardView view, bool selection, bool tl)
    {
        try
        {
            view.Finish();
            var source = selection ? view.SelectionBoard() : board.Snapshot();
            var extension = tl ? "tldr" : "excalidraw";
            var target = await StorageProvider.SaveFilePickerAsync(new()
            {
                SuggestedFileName = (selection ? "selection" : "diagram") + "." + extension,
                DefaultExtension = extension,
                FileTypeChoices = [new FilePickerFileType(tl ? "tldraw" : "Excalidraw") { Patterns = ["*." + extension] }]
            });
            if (target?.TryGetLocalPath() is not string path) return;
            bool darkPaper = view.IsDarkPaper;
            var symbolImage = PrepareIcons(source);
            var data = await Task.Run(() => tl ? DrawingExchange.Tldraw(source, false, exchangeFiles.ExportImage, symbolImage, darkPaper) : DrawingExchange.Excalidraw(source, false, exchangeFiles.ExportImage, symbolImage, darkPaper));
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            await file.WriteAsync(Encoding.UTF8.GetBytes(data));
        }
        catch (Exception ex) { await Dialogs.Warn(this, T("Export", "Exportar"), ex.Message); }
    }
}
