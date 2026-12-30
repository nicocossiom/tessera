# Tessera.Canvas

The .NET 10 control uses Tessera.Core and Avalonia. Use Tessera.Editor for a ready-made window.

## Embedding

Create the control on the UI thread after Avalonia starts. Give it a stretching parent, such as a Grid, and call Fit after layout.

```csharp
using Avalonia;
using Tessera.Core;
using Tessera.Canvas;

var board = new Board();
board.Add(Card.Create(new Rect(0, 0, 200, 100), "# Ready", "sticky"));
var view = new BoardView(board);
window.Content = view;
window.Opened += (_, _) => { view.Fit(); view.Focus(); };
```

- Load with `Board.Parse(json)`. Use `ReplaceFrom` to replace the document as one undoable operation. Observe `Changed` and `Modified`. Run mutations on the UI thread when attached.
- Set `view.Tool`, call `SetColor`, or invoke `Group`, `ArrangeCards`, `Layer` and `ToggleArrow` from host controls. `ViewChanged` signals selection, tool and viewport updates. Use `World` to convert a drop point from view coordinates, then `Insert` a card.
- Supply `ResolvePng` to map a file card's string to a small PNG or null. The callback runs synchronously. Restrict paths in the host, bound decoded dimensions and handle errors there. Double-clicking a file raises `Activated`. No URL or file opens automatically.
- Before saving, call `view.Finish()`. Write `board.Serialize()` and `board.Svg(resolvePng)` through the host. Call `MarkSaved()` only after successful storage. The host owns close prompts and conflict resolution.

## Format and cost

[JSON Canvas 1.0](https://jsoncanvas.org/spec/1.0/) node order controls stacking. Stable IDs, unknown properties and property order survive edits. Serialization uses LF and two spaces. Missing arrays become empty. Extra data on text nodes lives in `tessera` with integer `version: 1`, a `shape` name, optional `layer` name, optional `group` ID and optional freehand `points` as normalized x/y pairs. Standard colors and edge properties carry stroke colors, attachment sides and arrows. Unrecognized extension versions are preserved.

`Schema.Import` and `Schema.Export` handle a restricted CREATE TABLE dialect without any database connection. `Board.Svg(includeViewerData: true)` includes geometry and layer metadata for HTML publication. A host may consume it or continue using the static image.

Large boards use spatial indexes for cards and connectors. For large selections, translation previews query the source viewport before drawing. Moving an object shares its immutable payload with the undo snapshot. The editor keeps up to 64 prior states sharing unchanged objects, 512 formatted labels, 128 brushes and 16 decoded images. Additional visible file cards may show their paths. A single native TextBox is created during editing. Benchmark with `dotnet run -c Release --project tests/Tessera.Checks`. The results include headless rendering and framebuffer readback. Managed heap delta excludes native allocations.

For a focused workload run `dotnet run -c Release --project tests/Tessera.Checks -- --perf`. Run serially on an idle machine with the same power settings. The 900 × 600 headless window contains 10,000 simple labeled cards. Each operation warms up once. The report gives median and p95 elapsed times and mean managed allocation on the calling thread, excluding reset. Short runs of three or seven samples report the slowest sample as p95. Copy measures creating a selection board and encoding JSON separately. Paste measures inserting a predecoded board. OS clipboard delivery and foreign format conversion are outside those timings. The default checks exercise drag, resize, creation, and a denser scene with 15,000 connectors. Frame capture includes Skia rendering and readback. Compare several runs before attributing timing changes to code.

## Templates and symbols

Use Board.AddDiagram to add cards and indexed connections as one undoable change. The host supplies localized titles and coordinates. SymbolCatalog supplies the vector paths used by both the Avalonia renderer and the SVG writer. Call BoardView.SetInsets when overlay panels change size. Insets affect explicit Fit and insertion without moving the viewport.

The catalog contains 24-unit outline paths and search tags converted from lucide-static 0.468.0. See [the bundled ISC and MIT notices](../Tessera.Symbols/Lucide-LICENSE.txt). Lucide identifiers start with lucide-. The additional outline paths and tags come from @tabler/icons 3.31.0 with tabler- identifiers and a [bundled MIT notice](../Tessera.Symbols/Tabler-LICENSE.txt). The brand- paths come from Simple Icons 11.15.0 and 14.15.0 with a [bundled CC0 notice](../Tessera.Symbols/SimpleIcons-LICENSE.txt). Loading a board that uses only built-in shapes does not load the catalog.

The interaction layer draws previews, edited labels and moving cards with their attached connectors. ScenePasses and MotionPasses count Avalonia render calls for regression tests. Snapshot captures the immutable board state for a background write. Pass the written snapshot to MarkSaved on the UI thread so subsequent edits stay dirty.
