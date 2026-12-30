<p align="center">
  <img src="docs/images/tessera.png" width="100%" alt="Tessera">
</p>

<p align="center"><strong>A native JSON Canvas editor for Windows, macOS, and Linux.</strong><br>
Built with Avalonia. Draw and edit diagrams, then share them with Excalidraw and tldraw.</p>

<p align="center">
  <a href="https://dotnet.microsoft.com/download/dotnet/10.0"><img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white"></a>
  <a href="https://avaloniaui.net/"><img alt="Avalonia 12" src="https://img.shields.io/badge/Avalonia-12-6754C4"></a>
  <a href="https://jsoncanvas.org/"><img alt="JSON Canvas 1.0" src="https://img.shields.io/badge/JSON_Canvas-1.0-176B76"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-29835C"></a>
</p>

<p align="center">
  <a href="#quick-start">Quick start</a> ·
  <a href="#use-tessera-in-your-app">Libraries</a> ·
  <a href="docs/architecture.md">Architecture</a> ·
  <a href="CONTRIBUTING.md">Contributing</a>
</p>

![Tessera in light mode showing a Kubernetes service routing traffic to two pods backed by PostgreSQL](docs/images/services.png)

Draw a system, sketch a workflow, or map a database. Tessera saves an editable **JSON Canvas** file and an **SVG preview** beside it, so you can keep a diagram with your code and embed the preview in your documentation.

## Quick start

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then run the desktop app from source.

```sh
git clone https://github.com/nicocossiom/tessera.git
cd tessera
dotnet run --project src/Tessera.App -c Release
```

Choose **New diagram**, pick a filename, and press **L** to open the library. Try **Kubernetes services** to recreate the diagram above. To open an existing file from the command line, append `-- path/to/example.canvas` to the run command.

## Working on a diagram

- **Start from a template.** Choose a flowchart, network layout, UML model, or entity relationship diagram. Edit the nodes and connections before inserting it.
- **Draw and arrange.** Add shapes, freehand strokes, images, and symbols. Group objects, align them, and organize them into layers. Press **J** for a line or **C** for an arrow.
- **Work with other tools.** Import or export Excalidraw and tldraw files, or turn a supported SQL `CREATE TABLE` script into a diagram. Fonts, routes, and custom shapes can change during conversion.
- **Share a detail or the whole board.** Copy or export a selection as PNG or SVG. When moving a board, keep linked images at the same relative paths.

![Tessera in dark mode showing the foreign key between Reading and Device in the telemetry template](docs/images/telemetry.png)

## Use Tessera in your app

Choose the smallest library that covers your use case. Each one builds as a separate NuGet package.

| Library | Use it to |
| --- | --- |
| [Tessera.Editor](src/Tessera.Editor) | Open a complete editor window with tools, templates, autosave, and export. |
| [Tessera.Canvas](src/Tessera.Canvas) | Embed an interactive `BoardView` and supply your own controls. |
| [Tessera.Core](src/Tessera.Core) | Edit documents, manage undo, parse JSON Canvas, or write SVG. |
| [Tessera.Exchange](src/Tessera.Exchange) | Convert Excalidraw and tldraw documents. |
| [Tessera.Symbols](src/Tessera.Symbols) | Look up vector paths, brands, and search tags. |

For example, reference `Tessera.Core` to generate an SVG without opening a window.

```csharp
using Avalonia;
using Tessera.Core;

var board = new Board();
board.Add(Card.Create(new Rect(0, 0, 220, 100), "Review design", "sticky"));
File.WriteAllText("review.svg", board.Svg());
```

The [embedding guide](docs/embedding.md) covers local packages, styling, and host callbacks. The [architecture guide](docs/architecture.md) follows an edit from pointer input to disk and shows where each package fits.

## Contributing

Bug reports, small reproducible diagrams, and pull requests are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md) for setup, checks, and screenshot instructions.

## License

Tessera is available under the [MIT license](LICENSE). The bundled symbol catalogs have separate notices for [Lucide](src/Tessera.Symbols/Lucide-LICENSE.txt), [Tabler](src/Tessera.Symbols/Tabler-LICENSE.txt), and [Simple Icons](src/Tessera.Symbols/SimpleIcons-LICENSE.txt).
