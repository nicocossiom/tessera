# Tessera architecture

The desktop app and an embedded editor share the same window and document model. The desktop app owns startup and file selection. A host that needs its own user interface can skip the window and mount a canvas control, or work directly with documents.

## Dependency map

Each arrow points from a project to a direct project reference. The five library projects also produce NuGet packages with the same names.

```mermaid
flowchart TD
    App[Tessera.App] --> Editor[Tessera.Editor]
    Editor --> Canvas[Tessera.Canvas]
    Editor --> Exchange[Tessera.Exchange]
    Canvas --> Core[Tessera.Core]
    Exchange --> Core
    Core --> Symbols[Tessera.Symbols]
```

All projects target .NET 10. Core uses Avalonia geometry and color types. Parsing, serialization, and SVG generation can run without opening a window. Bitmap rendering and interactive controls need an initialized Avalonia platform. Core grants Canvas and Exchange access to internal types, so rebuild these packages together when changing their shared implementation.

## Where the code lives

| Project | Entry points and responsibilities |
| --- | --- |
| [Tessera.App](../src/Tessera.App) | [Program](../src/Tessera.App/Program.cs) starts Avalonia. [HomeWindow](../src/Tessera.App/HomeWindow.cs) handles the file picker, command-line paths, and an open-window registry. [Preferences](../src/Tessera.App/Preferences.cs) stores local settings. |
| [Tessera.Editor](../src/Tessera.Editor) | [BoardWindow](../src/Tessera.Editor/BoardWindow.cs) connects a document to a view, storage, and host callbacks. Its partial class spans [workspace controls](../src/Tessera.Editor/BoardWorkspace.cs), [templates](../src/Tessera.Editor/BoardTemplates.cs), [clipboard exchange](../src/Tessera.Editor/BoardExchange.cs), and [export](../src/Tessera.Editor/BoardExport.cs). |
| [Tessera.Canvas](../src/Tessera.Canvas) | [BoardView](../src/Tessera.Canvas/BoardView.cs) is an Avalonia control. It owns viewport transforms, selection, and drawing. [Spatial](../src/Tessera.Canvas/Spatial.cs) and [EdgeIndex](../src/Tessera.Canvas/EdgeIndex.cs) index cards and connectors for large boards. |
| [Tessera.Exchange](../src/Tessera.Exchange) | [DrawingExchange](../src/Tessera.Exchange/DrawingExchange.cs) shares conversion logic between the [Excalidraw](../src/Tessera.Exchange/ExcalidrawExchange.cs) and [tldraw](../src/Tessera.Exchange/TldrawExchange.cs) adapters. The tldraw schema is embedded in the assembly. |
| [Tessera.Core](../src/Tessera.Core) | [Board and Card](../src/Tessera.Core/Board.cs) model a document, its history, and JSON representation. [Edge](../src/Tessera.Core/Edge.cs) models connections. [Scene](../src/Tessera.Core/Scene.cs) generates SVG. [Schema](../src/Tessera.Core/Schema.cs) converts a subset of SQL DDL without connecting to a database. |
| [Tessera.Symbols](../src/Tessera.Symbols) | [SymbolCatalog](../src/Tessera.Symbols/Symbols.cs) resolves stable identifiers to vector paths. Catalog data is loaded lazily from embedded resources. |

## From a gesture to a saved file

1. **Open.** The app resolves the source path and activates the existing window if that file is already open. It passes the asset directory and preview path to `BoardWindow`. For `map.canvas`, the preview is `map.canvas.svg`.
2. **Read.** [BoardFiles](../src/Tessera.Editor/BoardFiles.cs) derives the source path, checks the paths against the asset root, reads the source, and records file digests. The JSON source is authoritative. A missing preview does not prevent opening.
3. **Edit.** [Gesture handlers](../src/Tessera.Canvas/BoardGestures.cs) and [commands](../src/Tessera.Canvas/BoardView.Commands.cs) translate input into document mutations. View state such as the active tool and selection stays in the control. Undo and redo belong to `Board`.
4. **Schedule.** `Board.Changed` restarts a 750 ms timer when the document is dirty. Autosave waits for interaction to finish. The editor takes a snapshot on the UI thread and writes it in the background.
5. **Write.** The writer prepares temporary JSON and SVG files and checks whether either destination changed on disk. A mismatch stops the save. It replaces the source first and restores the previous source if the preview move fails. This rollback handles write errors, but the pair is not a single filesystem transaction.
6. **Acknowledge.** On the UI thread, `MarkSaved(snapshot)` records the version that actually reached disk. Edits made during the write remain dirty. Explicit save and close finish pending edits and drain outstanding writes.

## Compatibility and host boundaries

JSON Canvas node order controls stacking. Preserve stable IDs and unknown fields when changing serialization. Tessera writes shape metadata under `tessera` and migrates older extension keys when reading a document. The [canvas notes](../src/Tessera.Canvas/README.md) describe the format and performance checks.

A host chooses the asset root, preferences, save callback, and navigation policy. Validate links before navigating and keep image loading bounded. The desktop app uses the source directory as its root. A documentation host can use a larger project directory so diagrams share images.

For a new toolbar action, start in Editor. For a reusable interaction, start in Canvas. Put persistent state and undo semantics in Core. Keep foreign-format mappings in Exchange and desktop-only workflows in App.

## Further reading

- [Embedding and local packaging](embedding.md)
- [Checks and screenshot generation](../CONTRIBUTING.md)
