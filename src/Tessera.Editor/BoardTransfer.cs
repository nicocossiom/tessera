using Avalonia.Platform.Storage;
using Tessera.Canvas;
using System.Text.Json.Nodes;

namespace Tessera.Editor;

public partial class BoardWindow
{
    async Task Import(Board board, BoardView view, bool canvas, bool tl = false)
    {
        var title = T("Import a copy", "Importar una copia");
        try
        {
            var picked = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = title,
                FileTypeFilter = [new FilePickerFileType(canvas?"JSON Canvas":tl?"tldraw":"Excalidraw")
                    { Patterns=canvas?["*.canvas"]:tl?["*.tldr"]:["*.excalidraw","*.excalidraw.svg"] }]
            });
            if (picked.FirstOrDefault()?.TryGetLocalPath() is not string path) return;
            if (new FileInfo(path).Length > 80_000_000) throw new InvalidDataException(T("File too large", "Archivo demasiado grande"));
            var data = await File.ReadAllTextAsync(path);
            bool native = path.EndsWith(".canvas", StringComparison.OrdinalIgnoreCase);

            string limits = native ? T("File paths resolve from the asset folder.", "Las rutas se resuelven desde la carpeta de recursos.") :
                T("Fonts, custom shapes, colors and routes may change. Pages share a canvas. Remote images become placeholders.",
                  "Pueden cambiar las fuentes, formas, colores y rutas. Las páginas comparten un lienzo. Las imágenes remotas se sustituyen por marcadores.");
            if (await Dialogs.Confirm(this, title, $"{limits}\n\n" + T("Replace this board with a copy? Original file stays unchanged.",
                "¿Sustituir la pizarra por una copia? Se conserva el archivo original."), title))
            {
                var copy = native ? Board.Parse(data) : tl ? DrawingExchange.ReadTldraw(data, exchangeFiles.StoreImage) : DrawingExchange.ReadExcalidrawFile(data, exchangeFiles.StoreImage);
                if (copy.Cards.Count == 0) throw new InvalidDataException(T("No supported cards.", "No hay tarjetas compatibles."));
                board.ReplaceFrom(copy);
                view.Fit();
            }
        }
        catch (Exception ex) { await Dialogs.Warn(this, title, ex.Message); }
    }

    public sealed record Difference(string Summary, string Detail, Func<Board> Restore);
    public static List<Difference> Changes(Board current, Board head)
    {
        var result = new List<Difference>();
        var live = JsonNode.Parse(current.Serialize())!;
        var old = JsonNode.Parse(head.Serialize())!;
        static string Id(JsonNode? n) => (string)n!["id"]!;
        static string Describe(JsonNode? n)
        {
            if (n == null) return "∅";
            var text = (n["text"] ?? n["file"] ?? n["url"] ?? n["label"])?.ToString() ?? "";
            if (text.Length > 50) text = text[..50] + "…";
            return n["x"] != null ? $"{text} ({n["x"]}, {n["y"]}) {n["width"]}×{n["height"]} {n["color"]}" :
                $"{text} {n["fromNode"]} → {n["toNode"]} {n["toEnd"]}";
        }
        foreach (var key in new[] { "nodes", "edges" })
        {
            var entries = live[key]!.AsArray();
            var original = old[key]!.AsArray();
            var before = original.ToDictionary(Id);
            var after = entries.ToDictionary(Id);
            foreach (var id in before.Keys.Union(after.Keys))
            {
                var a = before.GetValueOrDefault(id);
                var b = after.GetValueOrDefault(id);
                if (JsonNode.DeepEquals(a, b)) continue;
                Board Restore()
                {
                    var copy = live.DeepClone();
                    var items = copy[key]!.AsArray();
                    var edges = copy["edges"]!.AsArray();
                    if (a == null)
                    {
                        items.RemoveAt(entries.IndexOf(b));
                        if (key == "nodes")
                            foreach (var edge in edges.Where(e => (string?)e!["fromNode"] == id || (string?)e["toNode"] == id).ToArray())
                                edges.Remove(edge);
                    }
                    else
                    {
                        if (key == "edges" && new[] { "fromNode", "toNode" }.Any(k => !copy["nodes"]!.AsArray().Any(n => Id(n) == (string)a[k]!)))
                            throw new InvalidOperationException(T("Restore the endpoint cards first.", "Restaura primero las tarjetas conectadas."));
                        if (b != null) items[entries.IndexOf(b)] = a.DeepClone();
                        else items.Insert(Math.Min(original.IndexOf(a), items.Count), a.DeepClone());
                    }
                    return Board.Parse(copy.ToJsonString());
                }
                result.Add(new($"{(a == null ? "+" : b == null ? "−" : "Δ")} {key} · {id}", $"{Describe(a)}   →   {Describe(b)}", Restore));
            }
        }
        return result;
    }
}
