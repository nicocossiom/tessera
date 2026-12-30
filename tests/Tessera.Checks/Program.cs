using Tessera.Symbols;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tessera.Canvas;
using Tessera.Exchange;
using System.Diagnostics;
using System.Xml.Linq;

void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}
var schema = Schema.Import("CREATE TABLE device (id INT PRIMARY KEY, cost DECIMAL(8,2)); CREATE TABLE sensor (id INT PRIMARY KEY, device_id INT REFERENCES device(id));");
var ddl = Schema.Export(schema);
Check(Schema.Export(Schema.Import(ddl)) == ddl && schema.Serialize().Contains("fromNode"), "SQL roundtrip and relationship");
try { Schema.Import("CREATE TABLE bad (id INT DEFAULT unknown());"); throw new Exception("Unsupported SQL accepted"); } catch (FormatException) { }
var extended = Schema.Import("CREATE TABLE IF NOT EXISTS logs (id BIGSERIAL PRIMARY KEY, message NVARCHAR(256), amount INT DEFAULT 1, stamp TIMESTAMPTZ DEFAULT CURRENT_TIMESTAMP);");
Check(Schema.Export(extended).Contains("DEFAULT 1"), "Extended types and defaults");
Check(!schema.Svg().Contains("data-board"), "Static by default");
Check(schema.Svg(includeViewerData: true).Contains("data-board"), "Viewer metadata for publication");
var writeTest = new Board();
writeTest.Add(Card.Create(new(0, 0, 120, 40), "Saved"));
var snapshot = writeTest.Snapshot();
writeTest.Add(Card.Create(new(20, 50, 120, 40), "Next"));
writeTest.MarkSaved(snapshot);
Check(writeTest.Modified && snapshot.Cards.Count == 1, "Pending save cannot mark a later change clean");
writeTest.Undo();
Check(!writeTest.Modified, "Undo to saved snapshot");
var watch = Stopwatch.StartNew();
AppBuilder.Configure<Tessera.App.App>().WithInterFont().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();
if (args is ["--screenshots", var output])
{
    Screenshots.Capture(Path.GetFullPath(output));
    return;
}
if (args is ["--desktop"])
{
    DesktopChecks.Run();
    return;
}
if (args is ["--perf"])
{
    var host = new Window { Width = 900, Height = 600 };
    host.Show();
    void Measure(string name, Action run, Action? reset = null, int count = 7)
    {
        run(); reset?.Invoke();
        GC.Collect();
        var times = new double[count];
        long bytesUsed = 0;
        for (int i = 0; i < count; i++)
        {
            long startBytes = GC.GetAllocatedBytesForCurrentThread();
            long startTicks = Stopwatch.GetTimestamp();
            run();
            times[i] = Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;
            bytesUsed += GC.GetAllocatedBytesForCurrentThread() - startBytes;
            reset?.Invoke();
        }
        Array.Sort(times);
        Console.WriteLine(FormattableString.Invariant($"{name,-18} median {times[count/2],8:F2} ms p95 {times[(int)(.95*count)],8:F2} ms UI {bytesUsed / count / 1024d,10:F1} KiB/op"));
    }
    void Capture() { using var image = host.CaptureRenderedFrame() ?? throw new Exception("No rendered frame"); }
    var dataSet = new Board();
    var canvas = new BoardView(dataSet);
    host.Content = canvas; Capture();
    var initial = GC.GetTotalMemory(true);
    dataSet.Add(Enumerable.Range(0,10000).Select(i => Card.Create(new(i % 100 * 240, i / 100 * 140, 190, 90), "Item " + i)).ToArray());
    Capture();
    Console.WriteLine($"10k cards retained {(GC.GetTotalMemory(true)-initial)/1048576d:F2} MiB");
    int iteration = 0;
    Measure("pan + zoom", () => {
        var direction = ++iteration % 2 == 0;
        canvas.Pan(new Vector(direction ? 60 : -60, 0));
        canvas.ScaleAt(new Point(450,300), direction ? 1.1 : 1/1.1);
        Capture();
    }, count: 60);
    Measure("select all", () => canvas.SelectRows(dataSet.Cards), () => canvas.SelectRows([]));
    canvas.SelectRows(dataSet.Cards);
    Measure("copy subset", () => canvas.SelectionBoard());
    Measure("clipboard JSON", () => canvas.SelectionBoard().Serialize());
    Measure("bulk style", () => canvas.SetStyle("weight","5"), dataSet.Undo);
    var allIds = dataSet.Cards.Select(c => c.Id).ToHashSet();
    Measure("bulk move", () => dataSet.Move(allIds, new Vector(20,30)), dataSet.Undo);
    var copiedBoard = canvas.SelectionBoard();
    var encoded = copiedBoard.Serialize();
    var fileBytes = System.Text.Encoding.UTF8.GetBytes(encoded);
    Measure("file parse", () => Board.ParseUtf8(fileBytes), count: 3);
    Measure("file encode", () => copiedBoard.WriteUtf8(Stream.Null));
    Measure("native parse", () => Board.Parse(encoded), count: 3);
    Measure("paste", () => canvas.Paste(copiedBoard), dataSet.Undo);
    if (dataSet.Cards.Count != 10000 || dataSet.Serialize() != encoded) throw new Exception("Bulk undo changed the document");
    Measure("SVG", () => dataSet.Svg(includeViewerData:true), count: 3);

    // Stress: repeated chained bulk styles + outline + paste style on 10k cards.
    canvas.SelectRows(dataSet.Cards);
    var styleMemBefore = GC.GetTotalMemory(true);
    Measure("5x bulk style", () =>
    {
        canvas.SetStyle("weight", "4");
        canvas.SetStyle("fill", "#D9F5E9");
        canvas.SetStyle("dash", "dashed");
        canvas.SetStyle("size", "18");
        canvas.SetOutline("#2066AF");
    }, () => { for (int u = 0; u < 5; u++) dataSet.Undo(); }, count: 3);
    canvas.SetStyle("weight", "4");
    canvas.SetStyle("fill", "#D9F5E9");
    canvas.SetStyle("dash", "dashed");
    var styledJson = dataSet.Serialize();
    var styleRetained = (GC.GetTotalMemory(true) - styleMemBefore) / 1048576d;
    Console.WriteLine($"10k styled retained delta {styleRetained:F2} MiB");
    Measure("parse styled", () => Board.Parse(styledJson), count: 3);
    canvas.SelectRows([dataSet.Cards[0]]);
    canvas.CopyStyle();
    canvas.SelectRows(dataSet.Cards);
    Measure("bulk paste style", () => canvas.PasteStyle(), dataSet.Undo, count: 5);
    dataSet.Undo(); dataSet.Undo(); dataSet.Undo();

    // Stress: 10k cards + 15k edges SVG, bulk move, and subset paste with edges.
    var denseJsonObj = System.Text.Json.Nodes.JsonNode.Parse(encoded)!.AsObject();
    var denseEdges = denseJsonObj["edges"]!.AsArray();
    for (int i = 0; i < 15000; i++)
    {
        int src = i % 10000;
        int off = i < 10000 ? (src % 100 == 99 ? -1 : 1) : 100;
        denseEdges.Add(new System.Text.Json.Nodes.JsonObject
        {
            ["id"] = $"perfwire{i}",
            ["fromNode"] = dataSet.Cards[src].Id,
            ["toNode"] = dataSet.Cards[src + off].Id
        });
    }
    var denseJsonBytes = System.Text.Encoding.UTF8.GetBytes(denseJsonObj.ToJsonString());
    var denseMemBefore = GC.GetTotalMemory(true);
    var denseBoard = Board.ParseUtf8(denseJsonBytes);
    var denseBoardRetained = (GC.GetTotalMemory(true) - denseMemBefore) / 1048576d;
    var denseView = new BoardView(denseBoard);
    host.Content = denseView; Capture();
    var denseAttachedRetained = (GC.GetTotalMemory(true) - denseMemBefore) / 1048576d;
    Console.WriteLine($"10k+15k retained board {denseBoardRetained:F2} MiB, attached {denseAttachedRetained:F2} MiB");
    Measure("parse 10k+15k", () => Board.ParseUtf8(denseJsonBytes), count: 3);
    Measure("encode 10k+15k", () => denseBoard.WriteUtf8(Stream.Null), count: 3);
    var denseAllIds = denseBoard.Cards.Select(c => c.Id).ToHashSet();
    Measure("move 10k+15k", () => denseBoard.Move(denseAllIds, new Vector(20, 30)), denseBoard.Undo, count: 5);
    Measure("SVG 10k+15k", () => denseBoard.Svg(includeViewerData: true), count: 3);
    denseView.SelectRows(denseBoard.Cards.Take(1000));
    var subGraph = denseView.SelectionBoard();
    Measure("paste 1k+edges", () => denseView.Paste(subGraph), denseBoard.Undo, count: 5);
    GC.KeepAlive(denseView);

    // Stress: 200 crossing connectors with jumps enabled.
    var jumpBoard = new Board();
    var jumpCards = new Card[400];
    for (int i = 0; i < 100; i++)
    {
        jumpCards[i] = Card.Create(new(0, i * 16, 40, 12), "");
        jumpCards[100 + i] = Card.Create(new(1800, i * 16, 40, 12), "");
        jumpCards[200 + i] = Card.Create(new(100 + i * 16, 0, 12, 40), "");
        jumpCards[300 + i] = Card.Create(new(100 + i * 16, 1700, 12, 40), "");
    }
    var jumpLinks = new (int, int, string?)[200];
    for (int i = 0; i < 100; i++)
    {
        jumpLinks[i] = (i, 100 + i, null);
        jumpLinks[100 + i] = (200 + i, 300 + i, null);
    }
    jumpBoard.AddDiagram(jumpCards, jumpLinks);
    var jumpObj = System.Text.Json.Nodes.JsonNode.Parse(jumpBoard.Serialize())!.AsObject();
    foreach (var edgeNode in jumpObj["edges"]!.AsArray())
        edgeNode!.AsObject()["tessera.stroke.v1"] = new System.Text.Json.Nodes.JsonObject { ["jump"] = "1" };
    jumpBoard = Board.Parse(jumpObj.ToJsonString());
    var jumpView = new BoardView(jumpBoard);
    host.Content = jumpView; Capture();
    Measure("200 jump pan", () => { jumpView.Pan(new Vector(10, 0)); Capture(); jumpView.Pan(new Vector(-10, 0)); Capture(); }, count: 5);
    Measure("200 jump SVG", () => jumpBoard.Svg(), count: 3);
    int DarkPixels()
    {
        using var bitmap = host.CaptureRenderedFrame()!;
        using var pixels = bitmap.Lock();
        var row = new byte[pixels.RowBytes];
        int count = 0;
        for (int y = 50; y < 530; y++)
        {
            System.Runtime.InteropServices.Marshal.Copy(pixels.Address + y * pixels.RowBytes, row, 0, row.Length);
            for (int x = 70; x < 820; x++)
                if (row[x * 4 + 1] < 180) count++;
        }
        return count;
    }
    jumpView.SetPaper("#FFFFFF");
    jumpView.Pan(new Vector(1, 0)); Capture();
    jumpView.Pan(new Vector(-1, 0));
    var crossingsVisible = DarkPixels();
    Check(crossingsVisible > 5000, "Dense cached crossings remain visible");
    jumpView.ToggleLayer("", true);
    Check(DarkPixels() < 500, "Hiding the layer clears cached crossings");
    jumpView.ToggleLayer("", true);
    jumpView.ScaleAt(new Point(450, 300), 1.1);
    Check(DarkPixels() > 5000, "Showing and zooming restores dense crossings");
    jumpBoard.Delete(jumpBoard.Cards.Select(c => c.Id).ToHashSet());
    Check(DarkPixels() < 500, "Deleting the diagram clears cached crossings");

    // Stress: 500 hand-drawn ("draw") polygon/shape cards pan/zoom.
    var sketchBoard = new Board();
    var sketchCards = Enumerable.Range(0, 500).Select(i =>
        Card.Create(new(i % 25 * 120, i / 25 * 90, 96, 64), "S" + i, i % 2 == 0 ? "hexagon" : "rounded")).ToArray();
    sketchBoard.Add(sketchCards);
    var sketchView = new BoardView(sketchBoard);
    host.Content = sketchView;
    sketchView.SelectRows(sketchBoard.Cards);
    sketchView.SetStyle("dash", "draw");
    sketchView.SelectRows([]);
    Capture();
    Measure("500 sketch pan", () => { sketchView.Pan(new Vector(15, 0)); Capture(); sketchView.Pan(new Vector(-15, 0)); Capture(); }, count: 10);

    // Stress: 60 complex pressure ink strokes (300 pts each) render + SVG.
    var inkNodes = new System.Text.Json.Nodes.JsonArray();
    for (int s = 0; s < 60; s++)
    {
        var pts = new System.Text.Json.Nodes.JsonArray();
        var press = new System.Text.Json.Nodes.JsonArray();
        for (int p = 0; p < 300; p++)
        {
            double t = p / 299.0;
            pts.Add(new System.Text.Json.Nodes.JsonArray(Math.Round(t, 6), Math.Round(0.5 + 0.4 * Math.Sin(t * 18 + s), 6)));
            press.Add(Math.Round(0.3 + 0.6 * Math.Abs(Math.Sin(t * 9)), 3));
        }
        inkNodes.Add(new System.Text.Json.Nodes.JsonObject
        {
            ["id"] = $"ink{s}",
            ["type"] = "text",
            ["x"] = s % 10 * 160,
            ["y"] = s / 10 * 120,
            ["width"] = 140,
            ["height"] = 90,
            ["text"] = "",
            ["color"] = "#2066AF",
            ["tessera"] = new System.Text.Json.Nodes.JsonObject
            {
                ["version"] = 1,
                ["shape"] = "ink",
                ["points"] = pts,
                ["pressure"] = press,
                ["weight"] = 4,
                ["inkSpacing"] = 4.0
            }
        });
    }
    var inkStress = Board.Parse(new System.Text.Json.Nodes.JsonObject { ["nodes"] = inkNodes, ["edges"] = new System.Text.Json.Nodes.JsonArray() }.ToJsonString());
    var inkView = new BoardView(inkStress);
    host.Content = inkView; Capture();
    Measure("60 ink pan", () => { inkView.Pan(new Vector(10, 0)); Capture(); inkView.Pan(new Vector(-10, 0)); Capture(); }, count: 10);
    Measure("60 ink SVG", () => inkStress.Svg(), count: 3);

    host.Close();
    return;
}
if (args is ["--imports", var directory])
{
    var host = new Window { Width = 1100, Height = 750 };
    host.Show();
    int total = 0, importCurves = 0;
    foreach (var path in Directory.EnumerateFiles(directory, "*.excalidraw", SearchOption.AllDirectories))
    {
        var importInput = File.ReadAllText(path);
        var imported = DrawingExchange.ReadExcalidraw(importInput);
        var saved = imported.Serialize();
        var copy = Board.Parse(saved);
        Check(copy.Serialize() == saved, "Stable imported document");
        var importSurface = new BoardView(copy);
        host.Content = importSurface;
        Dispatcher.UIThread.RunJobs();
        importSurface.Fit();
        foreach (var color in new[] { "#171717", "#FFFFFF", "#1E1E1E" })
        {
            importSurface.SetPaper(color);
            Dispatcher.UIThread.RunJobs();
            using var frame = host.CaptureRenderedFrame();
            Check(frame != null, "Render imported file");
            foreach (var c in copy.Cards.Where(c => c.Shape == "plain" || c.FillOpacity == 0))
            {
                if (c.Text.Length > 0) Check(!importSurface.DisplayText(c).Equals(color, StringComparison.OrdinalIgnoreCase), "Visible label");
                Check(!importSurface.DisplayOutline(c).Equals(color, StringComparison.OrdinalIgnoreCase), "Visible outline");
            }
        }
        Check(copy.Serialize() == saved, "Changing paper leaves original data intact");
        var svg = XElement.Parse(copy.Svg());
        var originalElements = System.Text.Json.Nodes.JsonNode.Parse(importInput)!["elements"]!.AsArray();
        foreach (var sourceLabel in originalElements.Where(el => el!["type"]?.ToString() == "text" &&
            el["isDeleted"]?.ToString() != "true" && el["containerId"] == null && el["text"]?.ToString().Contains('\n') == true))
        {
            var labelCard = copy.Cards.Single(c => c.Id == sourceLabel!["id"]!.ToString());
            Check(labelCard.Text == sourceLabel!["text"]!.ToString().ReplaceLineEndings("\n"), "Excalidraw displayed lines");
        }
        var expected = originalElements.Count(e => e!["type"]!.ToString() == "arrow" && e["roundness"] != null &&
            e["points"]!.AsArray().Count > 2 && e["isDeleted"]?.ToString() != "true");
        var exported = System.Text.Json.Nodes.JsonNode.Parse(DrawingExchange.Excalidraw(copy))!["elements"]!.AsArray();
        var actual = exported.Count(e => e!["type"]!.ToString() == "arrow" && e["roundness"] != null && e["points"]!.AsArray().Count > 2);
        Check(actual == expected, $"Curved arrow count {actual}/{expected}");
        importCurves += actual;
        total++;
    }
    host.Close();
    Console.WriteLine($"Validated {total} imports, {importCurves} curved arrows");
    return;
}
if (args is ["--lab", var folder])
{
    DrawingLab.Run(folder);
    return;
}
var doc = Board.Parse("""
{"vendor":{"flag":true},"nodes":[{"id":"a","type":"text","x":10,"y":30,"width":200,"height":120,"text":"# A & <B>","extra":42,"tessera":{"version":1,"shape":"ellipse","custom":"abc"}},
{"id":"b","type":"link","x":360,"y":55,"width":200,"height":100,"url":"https://example.org"}],"edges":[{"id":"e","fromNode":"a","toNode":"b","label":"ok","opaque":true}]}
""");
var original = doc.Serialize();
{
    var wrapped = DrawingExchange.ReadExcalidraw("""
    {"type":"excalidraw","elements":[
      {"type":"text","id":"wrap","x":10,"y":50,"width":165,"height":54,"fontSize":20,"lineHeight":1.35,
       "text":"First row\nSecond row","originalText":"First row Second row","textAlign":"left","verticalAlign":"top"}]}
    """);
    var reopened = Board.Parse(wrapped.Serialize());
    var rows = XElement.Parse(reopened.Svg()).Descendants().Where(el => el.Name.LocalName == "text").ToArray();
    Check(rows.Select(el => el.Value).SequenceEqual(["First row", "Second row"]) &&
        Math.Abs((double)rows[1].Attribute("y")! - (double)rows[0].Attribute("y")! - 27) < .01, "Excalidraw displayed rows and line height");
    var returned = DrawingExchange.ReadExcalidraw(DrawingExchange.Excalidraw(reopened));
    Check(returned.Cards.Single().Text == "First row\nSecond row", "Excalidraw wrap survives round trip");
}
{
    var routedImport = DrawingExchange.ReadExcalidraw("""
    {"type":"excalidraw","appState":{"viewBackgroundColor":"#ffffff"},"elements":[
      {"type":"rectangle","id":"a","x":0,"y":0,"width":100,"height":100,"strokeColor":"#1e1e1e","backgroundColor":"#ffffff"},
      {"type":"rectangle","id":"b","x":300,"y":0,"width":100,"height":100},
      {"type":"arrow","id":"ab","x":101,"y":25,"width":198,"height":95,"points":[[0,0],[89,95],[198,50]],
       "roundness":{"type":2},"startBinding":{"elementId":"a"},"endBinding":{"elementId":"b"}}]}
    """);
    var reopenedCurve = Board.Parse(routedImport.Serialize());
    string[] CurvePoints() => XElement.Parse(reopenedCurve.Svg()).Descendants().First(el => el.Name.LocalName == "polyline")
        .Attribute("points")!.Value.Split(' ');
    var tlCurved = DrawingExchange.ReadTldraw(DrawingExchange.Tldraw(reopenedCurve));
    Check(tlCurved.Serialize().Contains("\"spline\""), "Keep arrow bend through tldraw");
    var pathPoints = CurvePoints();
    Check(pathPoints.Length > 3 && pathPoints[0] == "101,25" && pathPoints.Contains("190,120") && pathPoints[^1] == "299,75", "Bound spline passes through imported points");
    reopenedCurve.Move(new HashSet<string> { "a" }, new Vector(10, 0));
    Check(CurvePoints()[0] == "111,25" && CurvePoints()[^1] == "299,75", "Imported endpoints follow their shapes");
    var contrastView = new BoardView(reopenedCurve);
    var firstBox = reopenedCurve.Cards[0];
    contrastView.SetPaper("#1E1E1E");
    Check(contrastView.DisplayFill(firstBox) == contrastView.Paper && !contrastView.DisplayOutline(firstBox).Equals(contrastView.Paper, StringComparison.OrdinalIgnoreCase), "Adapt matching paper and outline");
    contrastView.SetPaper("#FFFFFF");
    Check(contrastView.DisplayOutline(firstBox).Equals("#1e1e1e", StringComparison.OrdinalIgnoreCase), "Restore original stroke on light paper");
}
using (var fileStream = new MemoryStream())
{
    doc.WriteUtf8(fileStream);
    var encodedDoc = fileStream.ToArray();
    Check(System.Text.Encoding.UTF8.GetString(encodedDoc) == original, "File and clipboard JSON match");
    byte[] withBom = [0xef, 0xbb, 0xbf, .. encodedDoc];
    var loaded = Board.ParseUtf8(withBom);
    Array.Clear(withBom);
    Check(loaded.Serialize() == original, "File reader accepts UTF-8 BOM and owns its parsed data");
}
var snapshotCheck = doc.Snapshot();
doc.Move(new HashSet<string> { "a" }, new Vector(15, 25));
var relocated = Board.Parse(doc.Serialize());
Check(relocated.Cards[0].Box.X == 25 && relocated.Serialize().Contains("custom") &&
    snapshotCheck.Serialize() == original, "Moving a shared card preserves its original snapshot and extension fields");
doc.Undo();
Check(Board.Parse(original).Serialize() == original && !original.Contains('\r'), "stable serialization");
var ids = new HashSet<string> { "a" };
doc.Move(ids, new Vector(12, -5));
var moved = doc.Serialize();
Check(moved.Contains("vendor") && moved.Contains("custom") && moved.Contains("opaque") && moved.Contains("extra"), "unknown fields");
doc.Undo();
Check(!doc.Modified && doc.Serialize() == original, "undo");
doc.Redo();
Check(doc.Serialize() == moved, "redo");
doc.Delete(ids);
Check(!doc.Serialize().Contains("fromNode"), "delete incident edges");
doc.Undo();
Check(XElement.Parse(doc.Svg()).Value.Contains("A & <B>"), "SVG escaping");
GestureChecks.Run();
var view = new BoardView(doc);
var window = new Window { Width = 900, Height = 600, Content = view };
window.Show();
void Pump() => Dispatcher.UIThread.RunJobs();
Pump();
void Frame()
{
    using var frame = window.CaptureRenderedFrame();
    Check(frame != null, "render");
}
Frame();
Console.WriteLine($"First rendered frame including headless startup {watch.ElapsedMilliseconds} ms");
void Drag(Point a, Point b)
{
    window.MouseDown(a, MouseButton.Left, RawInputModifiers.None);
    window.MouseMove(b, RawInputModifiers.LeftMouseButton);
    window.MouseUp(b, MouseButton.Left, RawInputModifiers.None);
    Pump();
}
Drag(new(100, 90), new(130, 100));
Check(doc.Cards[0].Box.X == 52, "pointer move");
Drag(doc.Cards[0].Box.BottomRight, doc.Cards[0].Box.BottomRight + new Point(30, 40));
Check(doc.Cards[0].Box.Width == 230, "resize");
// Compare the visible label area before and during editing, allowing only the caret to change.
byte[] Pixels()
{
    Pump();
    using var frame = window.CaptureRenderedFrame()!;
    using var data = frame.Lock();
    var bytes = new byte[data.RowBytes * data.Size.Height];
    System.Runtime.InteropServices.Marshal.Copy(data.Address, bytes, 0, bytes.Length);
    return bytes;
}
int Changes(byte[] first, byte[] second, Rect region)
{
    int count = 0;
    for (int y = (int)region.Top; y < region.Bottom; y++)
        for (int x = (int)region.Left; x < region.Right; x++)
        {
            var offset = (y * 900 + x) * 4;
            if (!first.AsSpan(offset, 4).SequenceEqual(second.AsSpan(offset, 4))) count++;
        }
    return count;
}
var oldFill = view.DisplayFill(view.Selection!);
view.SetOutline("#001122");
Check(view.Selection!.FillColor == oldFill && view.Selection.OutlineColor == "#001122", "Independent outline");
view.SetStyle("fill", "#ABCDEF");
view.SetStyle("fillOpacity", "37");
view.RememberColor("#ABCDEF");
view.SetStyle("align", "right");
var persisted = Board.Parse(doc.Serialize());
Check(persisted.CustomColors.Contains("#ABCDEF") && persisted.Cards[0].Align == "right" && persisted.Cards[0].FillOpacity == 37, "Palette, alignment and opacity round trip");
var export = view.ExportSvg(true);
Check(export.Contains("fill-opacity=\"0.37\"") && export.Contains("text-anchor=\"end\"") && export.Contains("#001122") && export.Contains("#ABCDEF"), "Styled SVG");
Check(view.SelectionBoard().Cards.Count == 1, "Editable selection copy");
view.SetStyle("align", "center");
var originalFrame = Pixels();
var beforeEdit = doc.Serialize();
view.EditSelection();
var input = view.GetVisualDescendants().OfType<TextBox>().Single();
input.CaretIndex = input.Text!.Length;
input.SelectionStart = input.SelectionEnd = input.CaretIndex;
var editingFrame = Pixels();
var interior = doc.Cards[0].Box.Deflate(14);
var difference = Changes(originalFrame, editingFrame, interior);
Console.WriteLine($"Editing ellipse changed {difference} interior pixels");
Check(difference < 120, "Keep original node appearance");
input.Text = "**Valve** ~Open~";
input.CaretIndex = input.Text.Length;
var typingFrame = Pixels();
Check(Changes(editingFrame, typingFrame, interior) > 120, "New label visible during edit");
var center = doc.Cards[0].Box.Center;
Drag(center - new Point(35, 0), center + new Point(30, 0));
Check(view.Editing && input.SelectionStart != input.SelectionEnd, "Select live text within ellipse");
Frame();
view.Finish(false);
Check(Changes(originalFrame, Pixels(), interior) == 0, "Cancel restores pixels");
Check(doc.Serialize() == beforeEdit, "Cancel restores original ellipse");
view.Tool = Tool.Text;
Drag(new(300, 350), new(300, 350));
var box = view.GetVisualDescendants().OfType<TextBox>().Single();
Check(box.Opacity == 0, "No visible rectangular text editor");
box.Text = "Edited card";
Pump(); Frame();
view.Finish();
Check(doc.Cards[^1].Text == "Edited card" && !view.GetVisualDescendants().OfType<TextBox>().Any(), "native edit");
view.Tool = Tool.Connect;
Drag(doc.Cards[^1].Box.Center, new(380, 140));
Check(XElement.Parse(doc.Svg()).Descendants().Count(e => e.Name.LocalName == "g") == 2, "pointer connection");
view.Tool = Tool.Ink;
Drag(new(500, 390), new(700, 500));
Check(Board.Parse(doc.Serialize()).Cards[^1].Shape == "ink", "freehand");
view.Tool = Tool.Select;
Drag(new(1, 1), new(800, 550));
Check(view.SelectionCount == 4, "marquee");
view.Group(true);
Check(doc.Cards.All(c => c.Group != null), "group");
var grouped = doc.Serialize();
view.Duplicate();
Check(doc.Cards.Count == 8 && doc.Cards[4].Group != doc.Cards[0].Group &&
    XElement.Parse(doc.Svg()).Descendants().Count(e => e.Name.LocalName == "g") == 4, "Duplicate keeps internal links and independent groups");
doc.Undo();
Check(grouped == doc.Serialize(), "Undo whole duplicate");
view.ArrangeCards(true);
view.Fit();
Frame();
var anchor = new Point(150, 90);
var before = view.World(anchor);
view.ScaleAt(anchor, 1.5);
Check(((Vector)(view.World(anchor) - before)).Length < .001, "anchored zoom");
if (args.Length > 0)
{
    var sample = new Board();
    sample.AddDiagram([Card.Create(new(0, 0, 180, 120), "Draft", "ellipse", "5"),
        Card.Create(new(250, 0, 220, 120), "Review?", "diamond", "2"),
        Card.Create(new(540, 0, 180, 120), "Publish", "ellipse", "4")], (0,1,null), (1,2,null));
    sample.Add(Card.Create(new(230, 185, 260, 116), "# Checklist\n- Verify links\n- Export HTML and PDF", "sticky"));
    File.WriteAllText(args[0], sample.Serialize());
    File.WriteAllText(args[0] + ".svg", sample.Svg());
}
view.Tool = Tool.Hexagon;
Drag(new(120, 200), new(390, 400));
Check(doc.Cards[^1].Shape == "hexagon" && doc.Svg().Contains("polygon"), "Draw polygon");
view.AssignLayer("Review");
Check(doc.Svg(includeViewerData: true).Contains("data-layer=\"Review\"") && Board.Parse(doc.Serialize()).Cards[^1].Layer == "Review", "Published layer");
view.ToggleLayer("Review", true);
Drag(new(160, 220), new(160, 220));
Check(view.Selection?.Layer != "Review", "Hidden shape cannot be selected");
view.ToggleLayer("Review", true);
view.ToggleLayer("Review", false);
view.Locate(doc.Cards[^1]);
Check(view.Selection == null, "Layer lock");
var portDoc = new Board();
portDoc.Add(Card.Create(new(80, 90, 160, 80), "Node"));
var portView = new BoardView(portDoc);
window.Content = portView;
Pump();
Drag(new(160, 130), new(160, 130));
Drag(new(240, 130), new(240, 130));
Check(portDoc.Cards.Count == 2 && portView.Editing && portDoc.Serialize().Contains("fromNode"), "Click port to extend");
portView.Finish();
portDoc.Undo();
Check(portDoc.Cards.Count == 1, "Undo connected creation");
Action<string, string?>? chooseNext = null;
portView.ChooseDestination += (_, pick) => chooseNext = pick;
Drag(new(160, 130), new(160, 130));
Drag(new(240, 130), new(500, 140));
Check(chooseNext != null && portDoc.Cards.Count == 1, "Pending destination is non-destructive");
chooseNext!("diamond", null);
portView.Finish();
Check(portDoc.Cards.Count == 2 && portView.Selection?.Shape == "diamond" && portDoc.Serialize().Contains("fromNode"), "Create a connected destination");
portDoc.Undo();
Check(portDoc.Cards.Count == 1 && !portDoc.Serialize().Contains("fromNode"), "Undo both destination and connector");
portView.Pan(new(9000, 9000));
portView.ScaleAt(portView.ViewCenter, .001);
Check(portView.Zoom == .05 && portView.Bounds.Contains(portView.Screen(portDoc.Cards[0].Box.Center)), "Zoom floor recovers lost content");
portView.ScaleAt(portView.ViewCenter, 1 / portView.Zoom);
portView.Pan(-(Vector)portView.Screen(default));
portView.Insert(Card.Create(new(400, 200, 200, 80), "Controller", "class"));
portView.SetContent("Controller\n+ start()\n+ stop()\n+ restart()");
Check(portView.Selection!.Box.Height >= 118 && portDoc.Svg().Contains("restart"), "Grow class");
foreach (var key in new[] { "cloud", "server", "database", "network", "cpu", "radio", "screen", "user", "box", "router", "shield", "mail", "sensor", "storage" })
{
    portView.Insert(Card.Create(new(200, 100, 170, 100), key, key));
    Frame();
}
Check(XElement.Parse(Board.Parse(portDoc.Serialize()).Svg()).Descendants().Count(e => e.Name.LocalName == "path") == 14, "Symbol round trips");
portView.Tool = Tool.Marker;
Drag(new(640, 350), new(640, 350));
Drag(new(700, 350), new(700, 350));
Check(portDoc.Cards[^1].Text == "2" && portDoc.Cards[^2].Text == "1", "Continuous numbering");
portView.Tool = Tool.Highlight;
Drag(new(470, 320), new(600, 400));
Frame();
var annotated = XElement.Parse(Board.Parse(portDoc.Serialize()).Svg());
Check(annotated.Descendants().Count(e => e.Name.LocalName == "ellipse") == 2 && annotated.Descendants().Any(e => e.Name.LocalName == "rect" && (string?)e.Attribute("stroke-width") == "3" && (string?)e.Attribute("fill") == "none"), "Annotation export");
portDoc.Undo();
Check(portDoc.Cards[^1].Shape == "marker", "Undo highlight");
var currentOrigin = portView.Screen(default);
portView.SetInsets(260, 240);
Check(portView.Screen(default) == currentOrigin, "Panels stay above canvas");
portDoc.AddLayer("Details");
Check(Board.Parse(portDoc.Serialize()).Layers.Contains("Details"), "Empty layer saved");
portView.ActiveLayer = "Details";
portView.Tool = Tool.Star;
window.MouseDown(new(440, 410), MouseButton.Left, RawInputModifiers.None);
window.MouseMove(new(610, 540), RawInputModifiers.LeftMouseButton);
Frame();
window.MouseUp(new(610, 540), MouseButton.Left, RawInputModifiers.None);
Pump();
Check(portView.Selection is { Shape: "star", Layer: "Details" }, "Preview and insert star");
portView.SetStyle("fill", "#EEFFAA");
portView.SetStyle("dash", "1");
portView.SetContent("**A** ~B~ __C__");
Frame();
var slice = portView.ExportSvg(true);
Check(slice.Contains("tspan") && slice.Contains("#EEFFAA") && slice.Contains("stroke-dasharray") && !slice.Contains("Controller"), "Styled selection only");
var instances = new Board();
var instanceView = new BoardView(instances);
window.Content = instanceView; Pump();
var pair = new[] { Card.Create(new Rect(30,40,120,90),"Same"), Card.Create(new Rect(280,40,120,90),"Same") };
instanceView.InsertTemplate(pair, [(0,1,"First")]);
instanceView.SelectRows(instances.Cards);
instanceView.Duplicate();
var cloneId = instances.Cards[2].Id;
instances.Connect(pair[1].Id, cloneId);
var reopenedBoard = Board.Parse(instances.Serialize());
instanceView = new BoardView(reopenedBoard);
window.Content = instanceView; Pump();
instanceView.SelectRows([reopenedBoard.Cards[0]]);
instanceView.SetStyle("fill", "#114477");
instanceView.SetBounds(new Rect(50,60,150,110));
var editSession = instanceView.OpenDiagram()!;
Check(editSession.Cards.Length == 2 && editSession.Links.Length == 1, "Duplicate has independent diagram identity after reopen");
var priorDiagram = reopenedBoard.Serialize();
var revised = editSession.Render([Card.Create(new Rect(0,0,20,20),"After"),pair[1]], [(1,0,"Updated")], [0,1], [0], true,true);
instanceView.ApplyDiagram(editSession,revised);
Check(reopenedBoard.Cards.Count == 4 && reopenedBoard.Cards[0].Id == pair[0].Id &&
    reopenedBoard.Cards[0].Box == new Rect(50,60,150,110) && reopenedBoard.Cards[0].FillColor == "#114477" &&
    reopenedBoard.Cards[2].Text == "Same" && reopenedBoard.Cards[2].Id == cloneId &&
    reopenedBoard.Serialize().Split("fromNode").Length == 4, "Edit retains styles, IDs, manual positions and external links");
reopenedBoard.Undo();
Check(reopenedBoard.Serialize() == priorDiagram, "Undo diagram edits in a single transaction");
var corners = new Board();
var rectangle = Card.Create(new(100, 100, 200, 120), "Source", "rectangle", "4");
var smallBox = Card.Create(new(400, 100, 90, 60), "Target", "rectangle", "2");
var circle = Card.Create(new(520, 100, 90, 90), "Circle", "ellipse", "3");
corners.Add(rectangle, smallBox, circle);
var rounding = new BoardView(corners);
window.Content = rounding; Pump();
rounding.SelectRows([rectangle]); Pump();
Drag(new(111,111), new(137,137));
Check(rounding.Selection?.CornerRadius == 40 && corners.Cards[0].Box == rectangle.Box, "Drag radius without moving the card");
Check(Board.Parse(corners.Serialize()).Svg().Contains("rx=\"40\""), "Rounded corner SVG after reload");
Check(DrawingExchange.ReadExcalidraw(DrawingExchange.Excalidraw(corners)).Cards[0].CornerRadius == 40 &&
    DrawingExchange.ReadTldraw(DrawingExchange.Tldraw(corners)).Cards[0].CornerRadius == 40, "Round-trip corner radius through drawing formats");
corners.Undo();
Check(corners.Cards[0].CornerRadius == 0, "One-step rounding undo");
corners.Redo();
rounding.SelectRows([corners.Cards[0]]);
rounding.SetStyle("dash", "dashed");
rounding.Focus();
window.KeyPress(Key.C, RawInputModifiers.Alt, PhysicalKey.C, null); Pump();
var beforeStyles = corners.Serialize();
rounding.SelectRows([smallBox, circle]);
window.KeyPress(Key.V, RawInputModifiers.Alt, PhysicalKey.V, null); Pump();
Check(corners.Cards[1].CornerRadius == 30 && corners.Cards[2].Style("radius") == null &&
    corners.Cards.Skip(1).All(c => c.Color == rectangle.Color && c.Dashed) &&
    corners.Cards[1].Text == smallBox.Text && corners.Cards[1].Box == smallBox.Box &&
    corners.Cards[2].Id == circle.Id, "Paste style preserves identity, content and geometry and clamps radius");
corners.Undo();
Check(beforeStyles == corners.Serialize(), "One-step multi-object style undo");
var wires = new Board();
wires.AddDiagram([Card.Create(new(50, 50, 100, 60), "A"), Card.Create(new(400, 50, 100, 60), "B"), Card.Create(new(650, 50, 100, 60), "C")], (0,1,null), (1,2,null));
var wireView = new BoardView(wires);
window.Content = wireView; Pump();
Drag(new(270, 80), new(270, 80));
Check(wireView.SelectionCount == 1 && wireView.Selection == null, "Pick wire");
wireView.SetEnds(true, false);
wireView.SetStyle("dash", "dotted");
wireView.SetStyle("weight", "5");
wireView.CopyStyle();
Drag(new(575, 80), new(575, 80));
wireView.PasteStyle();
Check(wireView.StartsWithArrow && !wireView.EndsWithArrow && wireView.WireStroke == "dotted" &&
    wireView.WireWeight == 5 && wireView.LineBounds.Left >= 400, "Connector style keeps destination endpoints");
Drag(new(270, 80), new(270, 80));
wires.Add(Card.Create(new(215, 60, 80, 54), "Blocker"));
Check(wireView.AvoidObstacles() && wires.Serialize().Contains("points"), "Route around blocker");
wireView.SetRoute("curve"); wireView.AddPoint();
Drag(new(275, 25), new(280, 170));
Check(wires.Serialize().Contains("170") && Board.Parse(wires.Serialize()).Svg() == wires.Svg(), "Drag curve point");
wireView.SetRoute("elbow"); wireView.AddPoint(); Frame();
wireView.RemovePoint(); wireView.SetRoute("straight");
Check(wireView.WireMode == "straight", "Reset wire");
Drag(new(275, 80), new(275, 140));
Check(wireView.SelectedPoint == 0 && wireView.PointCount == 1, "Insert attached point from segment");
wireView.AddPoint();
Drag(new(275, 140), new(275, 140));
Check(wireView.SelectedPoint == 0 && wireView.PointCount == 2, "Select first attached bend");
window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
Check(wireView.PointCount == 1 && wireView.SelectionCount == 1, "Delete only chosen vertex");
wires.Undo();
Check(wireView.PointCount == 2, "Undo vertex deletion");

var inputs = new Board();
var surface = new BoardView(inputs) { Tool = Tool.Ink };
window.Content = surface; Pump();
var f1 = new Pointer(200, PointerType.Touch, true);
var f2 = new Pointer(201, PointerType.Touch, false);
var stylus = new Pointer(202, PointerType.Pen, true);
void Contact(IPointer p, Point at, int phase, RawInputModifiers flags = RawInputModifiers.None, float force = .4f)
{
    var props = new PointerPointProperties(flags | (phase == 2 ? 0 : RawInputModifiers.LeftMouseButton),
        phase == 0 ? PointerUpdateKind.LeftButtonPressed : phase == 2 ? PointerUpdateKind.LeftButtonReleased : PointerUpdateKind.Other, force, 0, 0, 0);
    PointerEventArgs evt = phase switch
    {
        0 => new PointerPressedEventArgs(surface, p, window, at, 1, props, KeyModifiers.None, 1),
        2 => new PointerReleasedEventArgs(surface, p, window, at, 3, props, KeyModifiers.None, MouseButton.Left),
        _ => new PointerEventArgs(InputElement.PointerMovedEvent, surface, p, window, at, 2, props, KeyModifiers.None)
    };
    surface.RaiseEvent(evt);
}
Contact(f1, new(100, 100), 0);
Contact(f1, new(120, 100), 1);
Contact(f2, new(220, 100), 0);
Contact(f2, new(320, 100), 1);
Check(surface.Zoom == 2 && surface.World(new(220, 100)) == new Point(170, 100), "Pinch follows centroid");
Contact(f1, new(120, 100), 2);
Contact(f2, new(340, 120), 1);
Contact(f2, new(340, 120), 2);
Check(surface.World(new(240, 120)) == new Point(170, 100) && inputs.Cards.Count == 0 && !surface.Dragging, "Pan after pinch, no stray ink");
surface.DrawWithTouch = false;
Contact(f1, new(80, 90), 0); Contact(f1, new(90, 90), 1); Contact(f1, new(90, 90), 2);
Check(inputs.Cards.Count == 0 && surface.World(new(250, 120)) == new Point(170, 100), "Finger pans in pen mode");
Contact(stylus, new(50, 90), 0);
Contact(f1, new(300, 300), 0);
Contact(stylus, new(100, 90), 1, force: .85f);
Contact(f1, new(380, 300), 2);
Contact(stylus, new(150, 90), 2);
Check(inputs.Cards.Count == 1 && inputs.Serialize().Contains("pressure"), "Pressure stroke ignores palm");
Frame();
Contact(stylus, new(100, 90), 0, RawInputModifiers.PenEraser);
Contact(stylus, new(100, 90), 2, RawInputModifiers.PenEraser);
Check(inputs.Cards.Count == 0 && surface.Tool == Tool.Ink, "Temporary pen eraser");
var focusAt = new Point(380, 270);
var anchorAt = surface.World(focusAt);
surface.RaiseEvent(new PointerDeltaEventArgs(InputElement.PointerTouchPadGestureMagnifyEvent, surface, f1, window, focusAt, 4,
    new PointerPointProperties(), KeyModifiers.None, new Vector(0, .25)));
Check(surface.Zoom == 2.5 && surface.World(focusAt) == anchorAt, "Trackpad magnifies around pointer");
var iconCount = 0;
foreach (var (id, _) in SymbolCatalog.Catalog)
{
    try { Avalonia.Media.Geometry.Parse(SymbolCatalog.Path(id)!); }
    catch (Exception ex) { throw new Exception(id, ex); }
    iconCount++;
}
Check(iconCount == 5836 && SymbolCatalog.Brands.Count() == 254, "All imported symbol paths");
window.Content = portView;
Pump();
portView.Insert(Card.Create(new(400, 200, 172, 100), "Cloud upload", "lucide-cloud-upload"));
Check(Board.Parse(portDoc.Serialize()).Svg().Contains(SymbolCatalog.Path("lucide-cloud-upload")!), "Catalog SVG");
portView.Insert(Card.Create(new(400, 200, 180, 60), "Short", "ellipse"));
portView.EditSelection();
var growing = portView.GetVisualDescendants().OfType<TextBox>().Single();
growing.Text = "Line 1\nLine 2\nLine 3\nLine 4";
Pump(); Frame(); portView.Finish();
Check(portView.Selection is { Shape: "ellipse", Box.Height: > 60 } && portDoc.Svg().Contains("Line 4"), "Multiline text expands original shape");
foreach (var brand in SymbolCatalog.Brands)
{
    try { Avalonia.Media.Geometry.Parse(brand.Data); }
    catch (Exception ex) { throw new Exception(brand.Title, ex); }
}
// Inspect the inside of a thick stroke at fractional sample boundaries.
var paperBoard = new Board();
paperBoard.AddDiagram([Card.Create(new(100, 140, 120, 80), "A"), Card.Create(new(420, 140, 120, 80), "B")], (0, 1, "MQTT"));
var paperView = new BoardView(paperBoard) { ShowGrid = false };
window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
window.Content = paperView;
var originalPaper = paperBoard.Svg();
var paperPixels = Pixels();
Check(paperView.Paper == "#171717" && paperPixels[0] == 23 && paperPixels[1] == 23 && paperPixels[2] == 23, "Neutral dark canvas");
int white = 0;
for (int y = 158; y < 178; y++)
    for (int x = 290; x < 350; x++)
        if (paperPixels[(y * 900 + x) * 4] > 170) white++;
Check(white > 15 && white < 400, $"Contrasting MQTT text without white patch ({white})");
paperView.SetPaper("#FFFFFF");
var lightPixels = Pixels();
Check(lightPixels[0] == 255 && Changes(lightPixels, paperPixels, new Rect(290, 158, 60, 20)) > 850, "Canvas contrast follows custom color");
Check(originalPaper == paperBoard.Svg(), "Appearance does not change published SVG");

window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
var inkDoc = new Board();
var handwriting = new BoardView(inkDoc);
window.Content = handwriting;
Pump();
handwriting.Tool = Tool.Ink;
window.MouseDown(new(100, 180), MouseButton.Left, RawInputModifiers.None);
for (int i = 1; i < 80; i++)
    window.MouseMove(new(100 + i * 3.5, 180), RawInputModifiers.LeftMouseButton);
window.MouseMove(new(390, 175), RawInputModifiers.LeftMouseButton);
Frame();
window.MouseUp(new(400, 140), MouseButton.Left, RawInputModifiers.None);
Pump();
handwriting.SetStyle("weight", "12");
handwriting.SetOutline("#112233");
var inkSvg = inkDoc.Svg();
var strokePath = XElement.Parse(inkSvg).Descendants().Single(e => e.Name.LocalName == "path");
Check((string?)strokePath.Attribute("stroke-linejoin") == "round" &&
    (string?)strokePath.Attribute("stroke-linecap") == "round" &&
    ((string)strokePath.Attribute("d")!).Contains(" Q") &&
    ((string)strokePath.Attribute("d")!).EndsWith("400 140"), "Continuous ink and release endpoint");
var reopenedInk = Board.Parse(inkDoc.Serialize());
Check(reopenedInk.Svg() == inkSvg, "Ink SVG round trip");
window.Content = new BoardView(reopenedInk);
var strokePixels = Pixels();
for (int x = 106; x < 368; x++)
    Check(strokePixels.AsSpan((180 * 900 + x) * 4, 4).SequenceEqual(strokePixels.AsSpan((180 * 900 + 105) * 4, 4))
        && strokePixels[(180 * 900 + x) * 4] < 80, $"Ink seam at {x}");
window.Content = handwriting;
Pump();
handwriting.Tool = Tool.Ink;
Drag(new(475, 175), new(475, 175));
Check(inkDoc.Cards.Count == 2 && inkDoc.Svg().Contains("475.001"), "Tap produces a pen dot");
handwriting.Tool = Tool.Select;
Drag(new(330, 151), new(330, 151));
Check(handwriting.SelectionCount == 0, "Ink bounding box does not catch blank space");
Drag(new(250, 180), new(250, 180));
Check(handwriting.Selection?.Shape == "ink", "Select actual stroke");
handwriting.AssignLayer("Protected");
handwriting.ToggleLayer("Protected", false);
handwriting.Tool = Tool.Eraser;
Drag(new(240, 180), new(490, 175));
Check(inkDoc.Cards.Count == 1 && inkDoc.Cards[0].Layer == "Protected", "Swept eraser skips locked strokes");
inkDoc.Undo();
handwriting.ToggleLayer("Protected", false);
inkDoc.Add(Card.Create(new(215, 160, 50, 45), "Keep"));
Drag(new(240, 180), new(490, 175));
Check(inkDoc.Cards.Count == 0, "Erase ink and touched objects");
inkDoc.Undo();
Check(inkDoc.Cards.Count == 3, "One undo for eraser gesture");

var drafting = new Board();
var drawing = new BoardView(drafting);
window.Content = drawing; Pump();
foreach (var style in new[] { "draw", "dashed", "dotted", "solid" })
{
    drawing.StrokeStyle = style;
    drawing.Tool = Tool.Ellipse;
    Drag(new(120, 120), new(220, 200));
    drawing.Tool = Tool.Ink;
    window.MouseDown(new(260, 100), MouseButton.Left, RawInputModifiers.None);
    window.MouseMove(new(300, 160), RawInputModifiers.LeftMouseButton); Frame();
    window.MouseUp(new(380, 100), MouseButton.Left, RawInputModifiers.None); Pump(); Frame();
    var xml = XElement.Parse(drafting.Svg());
    Check(drafting.Cards.All(c => c.StrokeStyle == style) && Board.Parse(drafting.Serialize()).Svg() == drafting.Svg(), "Stroke style round trip " + style);
    Check(xml.Descendants().Count(e => e.Attribute("stroke-dasharray") != null) == (style is "dashed" or "dotted" ? 2 : 0), "Pattern export " + style);
    if (style == "draw") Check(xml.Descendants().Any(e => e.Name.LocalName == "polygon"), "Hand-drawn ellipse");
    drafting.Undo(); drafting.Undo(); Pump();
}
drawing.Tool = Tool.Line;
Drag(new(160, 185), new(310, 185));
Check(drafting.Cards.Single().IsLine, "Standalone line");
drawing.SetContent("Label"); drawing.SetEnds(true, true);
drawing.SetStyle("font", "Segoe Print");
Check(drawing.Selection!.Text == "Label" && drawing.Selection.StartArrow && drawing.Selection.EndArrow &&
    Board.Parse(drafting.Serialize()).Svg().Contains("Segoe Print") && drafting.Svg().Contains("Label"), "Free line label, ends and handwriting font");
drawing.EditSelection(); Pump(); Check(drawing.Editing, "Editable line"); drawing.Finish();
drawing.Tool = Tool.Highlighter;
Drag(new(200, 150), new(260, 240));
Check(drafting.Cards[1].IsHighlighter && drafting.Svg().Contains("opacity=\"0.42\""), "Highlighter opacity");
drawing.Tool = Tool.Frame;
Drag(new(100, 100), new(400, 280));
drawing.SetContent("Detail");
Check(drafting.Cards[0].IsFrame && drafting.Cards[0].Type == "group" && drafting.Cards[0].Text == "Detail", "Named JSON Canvas frame");
var beforeFrame = drafting.Serialize();
Drag(new(150, 100), new(170, 120));
Check(drafting.Cards[0].Box.X == 120 && drafting.Cards[1].Box.X == 179 && drafting.Cards[2].Box.X == 219, "Frame moves enclosed objects");
drafting.Undo();
Check(drafting.Serialize() == beforeFrame, "Undo frame move");
drawing.Tool = Tool.Eraser;
window.MouseDown(new(140, 180), MouseButton.Left, RawInputModifiers.None);
window.MouseMove(new(290, 180), RawInputModifiers.LeftMouseButton); Frame();
Check(drafting.Serialize() == beforeFrame, "Eraser preview is transient");
window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
window.MouseUp(new(290, 180), MouseButton.Left, RawInputModifiers.None); Pump();
Check(drafting.Serialize() == beforeFrame, "Escape cancels the eraser");
drawing.Tool = Tool.Eraser;
Drag(new(140, 180), new(290, 180));
Check(drafting.Cards.Count == 1 && drafting.Cards[0].IsFrame, "Frame interior remains clear for eraser");
drafting.Undo();
Check(drafting.Serialize() == beforeFrame, "Restore erased batch");

var connectors = new Board();
var wiping = new BoardView(connectors);
window.Content = wiping; Pump();
var leftNode = Card.Create(new Rect(30, 60, 100, 80), "A");
var rightNode = Card.Create(new Rect(350, 60, 100, 80), "B");
connectors.Add(leftNode, rightNode);
connectors.Connect(leftNode.Id, rightNode.Id, "right", "left");
wiping.Tool = Tool.Eraser;
Drag(new(230, 60), new(230, 150));
Check(System.Text.Json.Nodes.JsonNode.Parse(connectors.Serialize())!["edges"]!.AsArray().Count == 0 && connectors.Cards.Count == 2, "Erase only a crossing connector");
connectors.Undo();
Check(System.Text.Json.Nodes.JsonNode.Parse(connectors.Serialize())!["edges"]!.AsArray().Count == 1, "Restore erased connector");
wiping.Tool = Tool.Line; wiping.LineEndArrow = true;
wiping.SelectRows([leftNode]);
Drag(leftNode.Box.Center, rightNode.Box.Center);
Check(wiping.HasWire && wiping.EndsWithArrow && !wiping.StartsWithArrow, "Connect with source selected");
wiping.SetEnds(true, false);
Check(wiping.StartsWithArrow && !wiping.EndsWithArrow, "Change attached arrow direction");
wiping.Tool = Tool.Line;
Drag(new(160, 300), new(340, 340));
Check(wiping.Selection is { IsLine: true, EndArrow: true }, "Draw unattached arrow");
var jumpDoc = new Board();
var paths = new BoardView(jumpDoc);
window.Content = paths; Pump();
paths.Tool = Tool.Line;
Drag(new(260, 100), new(260, 350));
paths.Tool = Tool.Line; paths.LineEndArrow = true;
Drag(new(120, 200), new(400, 200));
paths.SetStyle("jump", "1");
paths.SetStyle("headSize", "24");
foreach (var head in new[] { "triangle", "circle", "diamond", "bar", "open" })
{
    paths.SetStyle("head", head);
    Frame();
    var saved = jumpDoc.Serialize();
    var svgJump = Board.Parse(saved).Svg();
    Check(svgJump.Contains("260,193") && svgJump == jumpDoc.Svg() && paths.Selection!.HeadType == head, "Crossing jump and head " + head);
}
paths.SetRoute("curve"); paths.AddPoint(); Frame();
Check(paths.WireMode == "curve" && paths.Selection!.VisualBox.Height > 40, "Standalone curved line");
paths.RemovePoint(); paths.SetRoute("straight");
paths.Tool = Tool.Line;
Drag(new(100, 400), new(400, 500));
Drag(new(250, 450), new(250, 470));
Check(paths.SelectedPoint == 0 && paths.PointCount == 1, "Insert at diagonal line midpoint");
paths.RemovePoint();
paths.SetRoute("elbow");
Check(paths.PointCount == 2, "Generated elbow corners");
Drag(new(250, 400), new(250, 400));
Check(paths.SelectedPoint == 0, "Select elbow corner");
window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
Check(paths.SelectedPoint == 0, "Nudge selected corner");
paths.RemovePoint();
Check(paths.PointCount == 1 && paths.Selection!.IsLine, "Remove first elbow");
paths.RemovePoint();
Check(paths.PointCount == 0 && paths.WireMode == "straight", "Remove final elbow");
paths.Delete();
Drag(new(180, 200), new(180, 200));
jumpDoc.Add(Card.Create(new(295, 164, 40, 75), "Obstacle"));
Check(paths.AvoidObstacles(), "Free line obstacle routing");
window.Content = wiping; Pump();
wiping.Tool = Tool.Line; wiping.LineEndArrow = true;
Drag(leftNode.Box.Center, rightNode.Box.Center);
wiping.SetStyle("head", "triangle"); wiping.SetStyle("headSize", "18"); wiping.SetStyle("size","22");
wiping.SetStyle("font", "Georgia"); wiping.SetStyle("textColor", "#5511DD"); wiping.SetContent("**Label**");
Frame();
Check(wiping.StyleTarget is { HeadType: "triangle", HeadSize: 18, FontSize: 22 } &&
    connectors.Svg().Contains("Georgia") && connectors.Svg().Contains("#5511DD") && connectors.Svg().Contains("tspan"), "Connector typography and marker");
connectors.Undo();
Check(wiping.WireLabel == "", "Undo connector label");

var curves = new Board();
var penView = new BoardView(curves) { Tool = Tool.Ink, PenWidth = 9, PenColor = "#3300CC" };
window.Content = penView; Pump();
var spiral = new List<Point>();
var random = new Random(215);
for (double t = 0; t < Math.PI * 4; t += .008 + random.NextDouble() * .045)
{
    double radius = 94 - 5 * t + random.NextDouble() * 4 - 2;
    spiral.Add(new Point(Math.Round(350 + radius * Math.Cos(t)), Math.Round(270 + radius * Math.Sin(t))));
}
window.MouseDown(spiral[0], MouseButton.Left, RawInputModifiers.None);
foreach (var pt in spiral.Skip(1)) window.MouseMove(pt, RawInputModifiers.LeftMouseButton);
var liveInk = Pixels();
window.MouseUp(spiral[^1], MouseButton.Left, RawInputModifiers.None); Pump();
Check(Changes(liveInk, Pixels(), new Rect(220, 140, 270, 270)) < 100, "Live and committed spiral agree");
Check(curves.Cards[0].Weight == 9 && curves.Cards[0].OutlineColor == "#3300CC", "Pen settings persist");
double Roughness(IReadOnlyList<Point> samples)
{
    // Mean absolute change of radial slope along an Archimedean spiral.
    var radii = samples.Select(pt => ((Vector)(pt - new Point(350, 270))).Length).ToArray();
    return Enumerable.Range(1, radii.Length - 2).Average(i => Math.Abs(radii[i - 1] + radii[i + 1] - 2 * radii[i]));
}
var pathData = (string)XElement.Parse(curves.Svg()).Descendants().Single(e => e.Name.LocalName == "path").Attribute("d")!;
var controls = pathData.Split(" Q").Skip(1).Select(part => part.Split(' ')).Select(pair => new Point(double.Parse(pair[0], System.Globalization.CultureInfo.InvariantCulture), double.Parse(pair[1], System.Globalization.CultureInfo.InvariantCulture))).ToArray();
Console.WriteLine($"Spiral radial roughness {Roughness(spiral):F3} -> {Roughness(controls):F3}");
Check(controls.Length > 120 && Roughness(controls) < Roughness(spiral) * .35, "Suppress noisy spiral jitter");
var pressureDoc = System.Text.Json.Nodes.JsonNode.Parse(curves.Serialize())!;
var inkData = pressureDoc["nodes"]![0]!["tessera"]!;
int sampleCount = inkData["points"]!.AsArray().Count;
inkData["pressure"] = new System.Text.Json.Nodes.JsonArray(Enumerable.Range(0, sampleCount).Select(i => (System.Text.Json.Nodes.JsonNode?)System.Text.Json.Nodes.JsonValue.Create(i / (double)sampleCount)).ToArray());
var pressureBoard = Board.Parse(pressureDoc.ToJsonString());
window.Content = new BoardView(pressureBoard); Frame();
Check(pressureBoard.Svg().Contains(" Z") && pressureBoard.Svg() == Board.Parse(pressureBoard.Serialize()).Svg(), "Stylus outline round trip");
var rotations = new Board();
var designer = new BoardView(rotations);
window.Content = designer; Pump();
var wide = Card.Create(new(100, 160, 200, 60), "Main", "arrow");
var other = Card.Create(new(500, 150, 100, 80), "Other", "ellipse", "4");
var third = Card.Create(new(630, 260, 90, 90), "Last", "rectangle");
rotations.Add(wide, other, third);
rotations.Connect(wide.Id, other.Id, "right", "left");
designer.SelectRows([wide]);
var originalTransform = rotations.Serialize();
var gripPoint = new Point(200, 132);
foreach (var (modifiers, expected, endpoint) in new[] {
    (RawInputModifiers.Alt, 88, new Point(258, 188)),
    (RawInputModifiers.Shift, 30, new Point(230, 140)),
    (RawInputModifiers.None, 45, new Point(240, 149)) })
{
    window.MouseDown(gripPoint, MouseButton.Left, modifiers);
    window.MouseMove(endpoint, RawInputModifiers.LeftMouseButton | modifiers); Frame();
    window.MouseUp(endpoint, MouseButton.Left, modifiers); Pump();
    Check(designer.Selection?.Rotation == expected, "Free and snapped angle " + expected);
    rotations.Undo(); Pump();
}
window.MouseDown(gripPoint, MouseButton.Left, RawInputModifiers.None);
window.MouseMove(new(258, 192), RawInputModifiers.LeftMouseButton); Frame();
window.MouseUp(new(258, 192), MouseButton.Left, RawInputModifiers.None); Pump();
Check(designer.Selection?.Rotation == 90 && Math.Abs(designer.SelectedBounds.Width - 60) < .01, "Rotate by dragging handle");
var rotatedXml = XElement.Parse(rotations.Svg());
Check(rotatedXml.Descendants().Any(el => el.Attribute("transform") != null) &&
    rotatedXml.Descendants().First(el => el.Name.LocalName == "polyline").Attribute("points")!.Value.StartsWith("200,290"), "Rotated export and connector port");
designer.Mirror(true);
Check(designer.Selection?.FlipX == true && designer.Selection.Rotation == 270, "Mirror in canvas coordinates");
Check(Board.Parse(rotations.Serialize()).Svg() == rotations.Svg(), "Transformed SVG round trip");
var flippedDoc = XElement.Parse(rotations.Svg());
var flippedText = flippedDoc.Descendants().First(el => el.Name.LocalName == "text" && el.Value == "Main");
Check(flippedText.Attribute("transform")?.Value != flippedDoc.Descendants().First(el => el.Name.LocalName == "polygon").Attribute("transform")?.Value, "Shape text stays readable on flip");
rotations.Undo(); rotations.Undo();
Check(rotations.Serialize() == originalTransform, "Undo rotation and mirror");
designer.Rotate(90);
designer.SelectRows([]);
Drag(new(200, 111), new(200, 111));
Check(designer.Selection?.Id == wide.Id, "Hit transformed shape outside old box");
designer.SetStyle("align", "right");
designer.SetStyle("verticalAlign", "bottom");
var textElement = XElement.Parse(rotations.Svg()).Descendants().First(el => el.Name.LocalName == "text" && el.Value == "Main");
Check((string?)textElement.Attribute("text-anchor") == "end" && (double)textElement.Attribute("y")! > 196, "Bottom right text position");
designer.SelectRows([rotations.Cards[0], other]);
designer.Group(true);
Check(designer.CanUngroup && !designer.CanGroup, "Grouped selection");
designer.Rotate(90);
var relative = rotations.Cards[1].Box.Center - rotations.Cards[0].Box.Center;
Check(relative == new Point(0, 350), "Group rotates around shared pivot");
designer.SelectRows(rotations.Cards);
designer.AlignObjects("bottom");
Check(rotations.Cards[1].Box.Center - rotations.Cards[0].Box.Center == relative, "Align group as one object");
designer.Group(false);
designer.AlignObjects("top");
Check(rotations.Cards.All(c => Math.Abs(c.VisualBox.Top - rotations.Cards[0].VisualBox.Top) < 1), "Align transformed top bounds");
designer.AlignObjects("spaceX");
var sorted = rotations.Cards.Select(c => c.VisualBox).OrderBy(r => r.X).ToArray();
Check(Math.Abs((sorted[1].Left - sorted[0].Right) - (sorted[2].Left - sorted[1].Right)) < 1.01, "Even gaps");
designer.SetPaper("#171717");
var darkCard = rotations.Cards[0];
Check(designer.DisplayFill(darkCard) == "#303033" && designer.DisplayText(darkCard) == "#FAFAFA", "Dark automatic shape palette");
designer.SetStyle("fill", "#FCFCFC");
Check(designer.DisplayText(rotations.Cards[0]) == "#20232B", "Custom pale fill uses dark text");
designer.SetPaper("#FFFFFF");
Check(designer.DisplayFill(rotations.Cards[0]) == "#FCFCFC" && designer.DisplayFill(wide) == "#F1F2F5", "Theme switch respects custom fill");
var layered = new Board();
var layerView = new BoardView(layered);
window.Content = layerView; Pump();
var stack = Enumerable.Range(1, 4).Select(n => Card.Create(new(0, 0, 100, 100), "Node" + n)).ToArray();
layered.AddDiagram(stack, (0, 1, null), (2, 3, null));
layerView.SelectRows([stack[0], stack[1]]);
layerView.ShiftSelection(true);
Check(layered.Cards.SequenceEqual(new[] { stack[2], stack[0], stack[1], stack[3] }), "Move selection one step");
layerView.SelectRows([stack[1]], true);
Check(layerView.Selection == stack[0], "Toggle row");
layerView.SelectRows([stack[1]], true);
layered.AddLayer("Details");
layerView.AssignLayer("Details");
Check(layered.Cards.TakeLast(2).All(c => c.Layer == "Details"), "Move to front layer");
layered.ShiftLayer("Details", false);
Check(layered.Cards.Take(2).All(c => c.Layer == "Details") && Board.Parse(layered.Serialize()).Layers.SequenceEqual(new[] { "Details", "" }), "Layer order persists");
layerView.Layer(true);
Check(layered.Cards[0].Layer == "Details", "Bring to front respects layer");
layered.DeleteLayer("Details", true);
Check(layered.Cards.Count == 2 && !layered.Serialize().Contains(stack[0].Id) && layered.Serialize().Contains(stack[2].Id), "Delete layer and incident wires");
layered.Undo();
Check(layered.Cards.Count == 4 && layered.Layers.First() == "Details", "Undo whole layer deletion");
layered.DeleteLayer("");
Check(Board.Parse(layered.Serialize()).Layers.SequenceEqual(["Details"]) && layered.Cards.All(c => c.Layer == "Details"), "Delete Main and preserve objects");
layered.Undo();
Check(layered.Layers.Contains(""), "Undo Main deletion");
var logoDoc = new Board();
var logos = new BoardView(logoDoc);
window.Content = logos; Pump();
logos.Tool = Tool.Rectangle;
var empty = Pixels();
window.MouseDown(new(350, 300), MouseButton.Left, RawInputModifiers.None);
Check(Changes(empty, Pixels(), new Rect(220, 210, 270, 175)) == 0, "No default-size flash on press");
window.MouseMove(new(402, 334), RawInputModifiers.LeftMouseButton);
Frame();
window.MouseUp(new(402, 334), MouseButton.Left, RawInputModifiers.None); Pump();
Check(logoDoc.Cards.Single().Box.Size == new Size(52, 34), "Actual dragged size");
logos.SetBounds(new(300, 200, 210, 160));
logos.SetContent("1. Record\n2. Save");
logos.SetStyle("textColor", "#AA0077");
logos.PlaceSymbol("brand-postgresql", "PostgreSQL", new(345, 250), true, true);
logos.SetStyle("placement", "left"); logos.SetStyle("symbolSize", "40"); logos.SetStyle("symbolColor", "#1166AA");
Check(logoDoc.Cards.Count == 1 && logos.Selection?.Symbol == "brand-postgresql" && logos.Selection.TextColor == "#AA0077", "Drop attaches to existing shape");
logos.PlaceSymbol("brand-amazonaws", "AWS", new(640, 240), true, false);
Check(logos.Selection?.Shape == "symbol" && logos.Selection.Text == "AWS", "Standalone AWS logo");
logos.SetStyle("symbolColor", "#112233");
logos.Tool = Tool.Rectangle;
Drag(new(510, 360), new(720, 460));
Drag(new(640, 240), new(590, 400));
Check(logoDoc.Cards.Count == 2 && logos.Selection?.SymbolColor == "#112233" && logos.Selection.Shape != "symbol", "Drag standalone onto shape");
logoDoc.Undo();
Check(logoDoc.Cards.Count == 3, "Undo attachment restores logo");
logoDoc.Undo();
logos.Tool = Tool.Text;
Drag(new(160, 450), new(160, 450));
logos.Finish(); logos.SetContent("Plain"); logos.SetStyle("textColor", "#00AC99");
Frame();
var logoSvg = Board.Parse(logoDoc.Serialize()).Svg();
Check(logoSvg.Contains("#00AC99") && logoSvg.Contains("#AA0077") && logoSvg.Contains("#1166AA") && logoSvg.Contains("2. Save") && logoSvg.Contains(SymbolCatalog.Path("brand-amazonaws")!), "Brand and text style publishing");
logoDoc.AddLayer("Details"); logos.AssignLayer("Details"); logoDoc.DeleteLayer("Details");
Check(logoDoc.Cards.Count == 3 && !logoDoc.Layers.Contains("Details") && logos.Selection?.Layer == "", "Remove layer keeps objects");
logoDoc.Undo();
Check(logos.Selection?.Layer == "Details", "Restore layer and membership");
var baseline = GC.GetTotalMemory(true);
var big = new Board();
watch.Restart();
big.Add(Enumerable.Range(0, 10000).Select(i => Card.Create(new(i % 100 * 240, i / 100 * 140, 190, 90), "Item " + i)).ToArray());
var load = watch.ElapsedMilliseconds;
var large = new BoardView(big);
window.Content = large;
Pump();
Frame();
var bytes = GC.GetTotalMemory(true) - baseline;
watch.Restart();
for (int i = 0; i < 60; i++)
{
    large.Pan(new Vector(-20, -10));
    large.ScaleAt(anchor, i % 2 == 0 ? 1.1 : 1 / 1.1);
    Frame();
}
Console.WriteLine($"10k cards created in {load} ms, managed delta {bytes / 1048576d:F1} MiB, 60 pan/zoom frame captures {watch.ElapsedMilliseconds} ms, visible {large.VisibleCards}");
Check(large.VisibleCards is > 0 and < 100, "culling");
large.Locate(big.Cards[200]);
var mouse = large.Screen(big.Cards[200].Box.Center);
window.MouseDown(mouse, MouseButton.Left, RawInputModifiers.None);
Frame();
var passes = large.ScenePasses;
var motion = large.MotionPasses;
watch.Restart();
for (int n = 1; n <= 60; n++)
{
    window.MouseMove(mouse + new Point(n * 2, n), RawInputModifiers.LeftMouseButton);
    Frame();
}
Console.WriteLine($"10k cards, 60 pointer drag captures {watch.ElapsedMilliseconds} ms");
Console.WriteLine($"Static redraws {large.ScenePasses - passes}, moving redraws {large.MotionPasses - motion}");
Check(large.ScenePasses == passes && large.MotionPasses > motion, "Only active layer redraws");
window.MouseUp(mouse + new Point(120, 60), MouseButton.Left, RawInputModifiers.None);
Pump();
Check(big.Cards[200].Box.X > 0, "Large board drag");
void CheckGesture(Point from, Point to, string gesture)
{
    window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
    Frame();
    int stationary = large.ScenePasses, active = large.MotionPasses;
    watch.Restart();
    for (int i = 1; i <= 30; i++)
    {
        window.MouseMove(from + (to - from) * (i / 30d), RawInputModifiers.LeftMouseButton);
        Frame();
    }
    Console.WriteLine($"{gesture} 30 captures {watch.ElapsedMilliseconds} ms");
    Check(large.ScenePasses == stationary && large.MotionPasses > active, gesture + " static layer reused");
    window.MouseUp(to, MouseButton.Left, RawInputModifiers.None); Pump();
}
var corner = large.Screen(big.Cards[200].Box.BottomRight);
CheckGesture(corner, corner + new Point(64, 40), "Resize");
Check(big.Cards[200].Box.Width > 190, "Large resize");
large.Tool = Tool.Hexagon;
CheckGesture(new(70, 80), new(245, 165), "Create");
Check(big.Cards[^1].Shape == "hexagon", "Large create");
// Include horizontal and vertical connections to exercise the edge index and overview batches.
var denseJson = System.Text.Json.Nodes.JsonNode.Parse(big.Serialize())!.AsObject();
var links = denseJson["edges"]!.AsArray();
for (int i = 0; i < 15000; i++)
{
    int sourceIndex = i % 10000;
    int offset = i < 10000 ? (sourceIndex % 100 == 99 ? -1 : 1) : 100;
    links.Add(new System.Text.Json.Nodes.JsonObject
    {
        ["id"] = $"wire{i}",
        ["fromNode"] = big.Cards[sourceIndex].Id,
        ["toNode"] = big.Cards[sourceIndex + offset].Id
    });
}
var graph = Board.Parse(denseJson.ToJsonString());
var dense = new BoardView(graph);
window.Content = dense;
Pump(); Frame();
void SampleFrames(string gesture, Action<int> action)
{
    double[] ms = new double[30];
    for (int i = 0; i < ms.Length; i++)
    {
        watch.Restart();
        action(i);
        Frame();
        ms[i] = watch.Elapsed.TotalMilliseconds;
    }
    Array.Sort(ms);
    Console.WriteLine($"10k cards + 15k edges {gesture}, mean {ms.Average():F2} ms, p95 {ms[28]:F2} ms, visible {dense.VisibleCards}");
}
SampleFrames("pan/zoom", i =>
{
    dense.Pan(new Vector(-12, -6));
    dense.ScaleAt(anchor, i % 2 == 0 ? 1.05 : 1 / 1.05);
});
dense.Fit(); Frame();
SampleFrames("overview", i => dense.Pan(new Vector(i % 2 == 0 ? -1 : 1, 0)));
Check(dense.VisibleCards >= 9900, "Connected overview");
dense.ScaleAt(anchor, 1 / dense.Zoom);
dense.Locate(graph.Cards[5050]);
var centerPoint = dense.Screen(graph.Cards[5050].Box.Center);
var oldBox = graph.Cards[5050].Box;
window.MouseDown(centerPoint, MouseButton.Left, RawInputModifiers.None); Frame();
int stable = dense.ScenePasses;
SampleFrames("move", i => window.MouseMove(centerPoint + new Point(i * 3, i), RawInputModifiers.LeftMouseButton));
Check(stable == dense.ScenePasses, "Connected drag reuses static scene");
window.MouseUp(centerPoint + new Point(87, 29), MouseButton.Left, RawInputModifiers.None); Frame();
Check(graph.Cards[5050].Box != oldBox, "Connected move commits");
graph.Undo(); Frame();
Check(graph.Cards[5050].Box == oldBox, "Connected move undo");

// Regression: duplicate JSON properties still rejected by Utf8JsonReader fast-path parser (cards and edges).
foreach (var badJson in new[]
{
    """{"nodes":[],"nodes":[]}""",
    """{"nodes":[{"id":"1","id":"2","type":"text","x":0,"y":0,"width":50,"height":50,"text":"a","tessera":{"version":1,"shape":"text"}}],"edges":[]}""",
    """{"nodes":[{"id":"1","type":"text","x":0,"y":0,"width":50,"height":50,"text":"a","tessera":{"version":1,"version":1,"shape":"text"}}],"edges":[]}""",
    """{"nodes":[{"id":"a","type":"text","x":0,"y":0,"width":50,"height":50,"text":"a","tessera":{"version":1,"shape":"text"}}],"edges":[{"id":"e","id":"e2","fromNode":"a","toNode":"a"}]}""",
    """{"nodes":[{"id":"a","type":"text","x":0,"y":0,"width":50,"height":50,"text":"a","tessera":{"version":1,"shape":"text"}}],"edges":[{"id":"e","fromNode":"a","toNode":"a","tessera.stroke.v1":{"weight":2,"weight":3}}]}"""
})
{
    bool rejected = false;
    try { Board.Parse(badJson); } catch (System.Text.Json.JsonException) { rejected = true; }
    Check(rejected, "Reject duplicate JSON property: " + badJson);
}

// Regression: compact + opaque edge round-trip, explicit null preservation, edit, paste, and undo.
var edgeDoc = Board.Parse("""
{"nodes":[
  {"id":"n1","type":"text","x":40,"y":40,"width":120,"height":60,"text":"N1","tessera":{"version":1,"shape":"rectangle"}},
  {"id":"n2","type":"text","x":300,"y":40,"width":120,"height":60,"text":"N2","tessera":{"version":1,"shape":"rectangle"}},
  {"id":"n3","type":"text","x":40,"y":200,"width":120,"height":60,"text":"N3","tessera":{"version":1,"shape":"rectangle"}}
],"edges":[
  {"id":"e1","fromNode":"n1","toNode":"n2","toEnd":"arrow","fromSide":"right","toSide":"left"},
  {"id":"e2","fromNode":"n2","toNode":"n3","label":"keep","opaque":{"k":1},"fromSide":null},
  {"id":"e3","fromNode":"n1","toNode":"n3","tessera.route.v1":{"mode":"straight","points":[[100,150]]}}
]}
""");
var edgeOrig = edgeDoc.Serialize();
Check(Board.Parse(edgeOrig).Serialize() == edgeOrig, "Compact and opaque edges serialize deterministically");
Check(edgeOrig.Contains("\"opaque\": {") && edgeOrig.Contains("\"fromSide\": null"), "Opaque edge fields and explicit nulls preserved");
var edgeView = new BoardView(edgeDoc);
window.Content = edgeView; Pump();
edgeView.SelectRows(edgeDoc.Cards);
var edgeSub = edgeView.SelectionBoard();
edgeView.Paste(edgeSub);
var afterEdgePaste = edgeDoc.Serialize();
Check(afterEdgePaste.Split("\"opaque\"").Length == 3 && afterEdgePaste.Split("\"fromSide\": null").Length == 3, "Paste preserves opaque edge fields and nulls");
edgeDoc.Undo();
Check(edgeDoc.Serialize() == edgeOrig, "Undo edge paste restores exact original");

// Regression: changing a card's layer on a >=256-card board refreshes incident edges so layer hiding hides the edge.
var layerEdgeBoard = new Board();
var leCards = new Card[260];
for (int i = 0; i < 260; i++)
    leCards[i] = Card.Create(new(i % 20 * 140, i / 20 * 90, 90, 50), "L" + i);
layerEdgeBoard.AddLayer("HiddenLayer");
layerEdgeBoard.AddDiagram(leCards, (0, 1, null));
var leView = new BoardView(layerEdgeBoard);
window.Content = leView; Pump(); Frame();
leView.SelectRows([layerEdgeBoard.Cards[0]]);
leView.AssignLayer("HiddenLayer");
leView.SelectRows([]);
leView.ToggleLayer("HiddenLayer", true);
Frame();
var lePixelsHidden = Pixels();
leView.ToggleLayer("HiddenLayer", true);
Frame();
var lePixelsShown = Pixels();
Check(Changes(lePixelsHidden, lePixelsShown, new Rect(90, 10, 50, 40)) > 0, "AssignLayer on large board updates incident edge layer visibility");

// Regression: repeated bulk styles, SetOutline, and PasteStyle preserve opaque fields, ink pressure, and exact undo.
var styleDoc = Board.Parse("""
{"nodes":[
  {"id":"opaque","type":"text","x":10,"y":10,"width":120,"height":60,"text":"Keep","extra":99,"tessera":{"version":1,"shape":"rectangle","custom":"keep"}},
  {"id":"ink0","type":"text","x":10,"y":100,"width":120,"height":60,"text":"","color":"#112233","tessera":{"version":1,"shape":"ink","weight":4,"points":[[0,0.5],[0.5,0.2],[1,0.8]]}}
],"edges":[]}
""");
var extraCards = new Card[599];
for (int i = 0; i < 599; i++)
    extraCards[i] = Card.Create(new(150 + i % 30 * 140, i / 30 * 80, 120, 60), "C" + i, i % 3 == 0 ? "ellipse" : "rectangle");
styleDoc.Add(extraCards);
var styleOriginal = styleDoc.Serialize();
var styleView = new BoardView(styleDoc);
window.Content = styleView; Pump();
styleView.SelectRows(styleDoc.Cards);
styleView.SetStyle("weight", "5");
styleView.SetStyle("fill", "#D9F5E9");
styleView.SetStyle("dash", "draw");
styleView.SetOutline("#2066AF");
var afterBulkStyle = styleDoc.Serialize();
Check(afterBulkStyle.Contains("\"extra\": 99") && afterBulkStyle.Contains("\"custom\": \"keep\""), "Repeated bulk style keeps opaque fields");
Check(styleDoc.Cards[1].StrokeStyle == "draw" && styleDoc.Svg().Contains(" Z"), "Ink dash=draw keeps simulated pressure outline");
Check(Board.Parse(afterBulkStyle).Serialize() == afterBulkStyle, "Repeated bulk style round-trips");
styleView.SelectRows([styleDoc.Cards[2]]);
styleView.CopyStyle();
styleView.SelectRows(styleDoc.Cards);
styleView.PasteStyle();
var afterPasteStyle = styleDoc.Serialize();
Check(afterPasteStyle.Contains("\"extra\": 99") && Board.Parse(afterPasteStyle).Serialize() == afterPasteStyle, "Bulk PasteStyle keeps opaque fields and round-trips");
for (int u = 0; u < 5; u++) styleDoc.Undo();
Check(styleDoc.Serialize() == styleOriginal, "Undo all repeated bulk styles restores exact original");

// Regression: line jump cache invalidates when a crossing layer is hidden/shown.
var jumpReg = new Board();
var jA = Card.Create(new(50, 200, 80, 50), "A");
var jB = Card.Create(new(450, 200, 80, 50), "B");
var jC = Card.Create(new(250, 50, 80, 50), "C");
var jD = Card.Create(new(250, 350, 80, 50), "D");
jumpReg.AddLayer("Cross");
jumpReg.AddDiagram([jA, jB, jC, jD], (0, 1, null), (2, 3, null));
var jumpViewReg = new BoardView(jumpReg);
window.Content = jumpViewReg; Pump();
jumpViewReg.SelectRows([jC, jD]);
jumpViewReg.AssignLayer("Cross");
jumpViewReg.SelectRows([]);
Drag(new(200, 225), new(200, 225));
Check(jumpViewReg.HasWire, "Select horizontal wire");
jumpViewReg.SetStyle("jump", "1");
jumpViewReg.SelectRows([]);
Frame();
var withJumpPixels = Pixels();
jumpViewReg.ToggleLayer("Cross", true);
Frame();
var hiddenCrossPixels = Pixels();
Check(Changes(withJumpPixels, hiddenCrossPixels, new Rect(260, 200, 60, 50)) > 0, "Hiding crossing layer updates jumped wire");
jumpViewReg.ToggleLayer("Cross", true);
Frame();
Check(Changes(withJumpPixels, Pixels(), new Rect(260, 200, 60, 50)) == 0, "Showing crossing layer restores jump");

// Regression: mixed-content overview (1000 cards + frame + plain text + ink + symbol) renders cleanly.
var mixedBoard = new Board();
var mixedCards = new List<Card>(1003);
mixedCards.Add(Card.Create(new(0, 0, 1200, 800), "Zone", "frame"));
for (int i = 0; i < 1000; i++)
    mixedCards.Add(Card.Create(new(i % 40 * 240, i / 40 * 140, 180, 80), "M" + i));
mixedCards.Add(Card.Create(new(100, 100, 200, 40), "Title", "plain"));
mixedCards.Add(Card.Create(new(350, 100, 76, 76), "Cloud", "cloud"));
mixedBoard.Add(mixedCards.ToArray());
var mixedView = new BoardView(mixedBoard);
window.Content = mixedView; Pump();
mixedView.Fit(); Frame();
mixedView.Pan(new Vector(12, 6)); Frame();
Check(mixedView.Zoom < 0.09 && mixedView.VisibleCards >= 1000, "Mixed-content overview batch and cache");

// Regression: TextLayout cache eviction (>1200 distinct labels) + RefreshFonts disposes cleanly without crash.
var labelChurn = new Board();
labelChurn.Add(Enumerable.Range(0, 1250).Select(i => Card.Create(new(i % 50 * 40, i / 50 * 25, 36, 20), "L" + i)).ToArray());
var labelView = new BoardView(labelChurn);
window.Content = labelView; Pump();
labelView.ScaleAt(new Point(450, 300), 0.35);
Frame();
labelView.RefreshFonts();
Frame();

// Regression: fast eraser sweep erases multiple crossing connectors in one undoable batch.
var sweepBoard = new Board();
var sCards = new Card[20];
var sLinks = new (int, int, string?)[10];
for (int i = 0; i < 10; i++)
{
    sCards[i] = Card.Create(new(40, 40 + i * 45, 60, 30), "L" + i);
    sCards[10 + i] = Card.Create(new(340, 40 + i * 45, 60, 30), "R" + i);
    sLinks[i] = (i, 10 + i, null);
}
sweepBoard.AddDiagram(sCards, sLinks);
var sweepView = new BoardView(sweepBoard) { Tool = Tool.Eraser };
window.Content = sweepView; Pump();
Drag(new(220, 20), new(220, 520));
Check(System.Text.Json.Nodes.JsonNode.Parse(sweepBoard.Serialize())!["edges"]!.AsArray().Count == 0 && sweepBoard.Cards.Count == 20, "Fast eraser sweep cuts all 10 wires");
sweepBoard.Undo();
Check(System.Text.Json.Nodes.JsonNode.Parse(sweepBoard.Serialize())!["edges"]!.AsArray().Count == 10, "Undo restores all 10 swept wires");

window.Close();
Console.WriteLine("Tessera checks passed");
