# Using the Tessera libraries

An Avalonia diagram editor and five reusable .NET 10 libraries. Open a JSON Canvas file or create one in the desktop app. Edits autosave to the source file and its adjacent `.canvas.svg` preview. Linked images resolve relative to the asset directory. The desktop app uses the diagram’s directory and stores imported images under `images/`.

## Run locally

```sh
dotnet build Tessera.slnx -c Release
dotnet run --project src/Tessera.App -c Release
dotnet run --project tests/Tessera.Checks -c Release
dotnet run --project tests/Tessera.Checks -c Release -- --desktop
dotnet pack Tessera.slnx -c Release -o bin/packages
```

Pass `-- path/to/example.canvas` to the app to open a file at startup. Use the document menu to import Excalidraw or tldraw into a new diagram. Import is a conversion and may change typography or routing.

## Choose a library

| Package | Provides | Tessera dependencies |
| --- | --- | --- |
| Tessera.Symbols | SymbolCatalog and bundled vector paths, tags and license notices | None |
| Tessera.Core | Board, Card, geometry, undo, JSON Canvas, SVG and SQL schema conversion | Symbols |
| Tessera.Canvas | BoardView, selection, gestures, drawing and rendering | Core |
| Tessera.Exchange | DrawingExchange for Excalidraw and tldraw | Core |
| Tessera.Editor | BoardWindow, toolbar, templates, file and image handling, autosave and export | Canvas, Exchange |

Core uses Avalonia geometry and color types. Document parsing and serialization work without a running application. Rendering bitmaps requires an initialized Avalonia platform. Legacy JSON extension keys and clipboard formats are retained for existing diagrams.

## Reference a released package

Download the five library packages from the same [Tessera release](https://github.com/nicocossiom/tessera/releases) into a local NuGet source. Exclude the Velopack full update packages. Alternatively use the GitHub Packages feed at `https://nuget.pkg.github.com/nicocossiom/index.json` with a credential authorized to read packages. Reference only `Tessera.Editor` to pull the matching dependencies. The consuming app owns its lifetime and updates. See [release builds](https://github.com/nicocossiom/tessera/blob/develop/docs/releases.md).

## Reference a local package

After packing, add the output directory as a local NuGet source from your consuming project. Replace the example path with the absolute path on your machine.

```sh
dotnet nuget add source "/path/to/tessera/bin/packages" --name TesseraLocal
dotnet add package Tessera.Editor --version 1.0.0
```

Keep nuget.org enabled for external dependencies. Use the version printed by the pack command if it differs from the example. For development across two checkouts, a project reference to `src/Tessera.Editor/Tessera.Editor.csproj` also works.

## Embed the editor

Reference Tessera.Editor from an Avalonia 12.1.6 app. Add the following after FluentTheme in Application.Styles for the default toolbar and color picker styles.

```xml
<StyleInclude Source="avares://Tessera.Editor/EditorStyles.axaml" />
```

On the UI thread, open an existing diagram with its asset root and preview path. A missing preview is created on the next edit.

```csharp
using Tessera.Editor;

var source = Path.GetFullPath("example.canvas");
var root = Path.GetDirectoryName(source)!;
var editor = new BoardWindow(root, source + ".svg", saved: path => Console.WriteLine(path));
editor.Show();
```

To create a new pair first, call `new BoardFiles(root, source + ".svg", create: true).Save()`. This refuses to overwrite an existing file. Implement IBoardPreferences for persistent editor settings. Use the optional open callback for host navigation and validate destinations in the host. For a custom UI, use BoardView directly as shown in the Tessera.Canvas project README.
