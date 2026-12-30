# Contributing to Tessera

For a bug, open an issue with the operating system, .NET SDK version, steps to reproduce, and what you expected to see. A small diagram helps, especially for routing and file conversion problems. Remove private text, links, images, and metadata before sharing it.

For a new feature, describe the workflow it would support. If it changes the document format or a public API, explain how existing diagrams and hosts would keep working.

## Build and run

Install the .NET 10 SDK and clone the repository. Work on a branch based on `main`. From the repository root, run

```sh
dotnet build Tessera.slnx -c Release
dotnet run --project src/Tessera.App -c Release
```

Read the [architecture guide](docs/architecture.md) to choose a project. Keep desktop-specific behavior in the app so embedded editors can make their own choices.

## Check the change

The checks are console programs. A failure exits with a nonzero status.

```sh
dotnet run --project tests/Tessera.Checks -c Release
dotnet run --project tests/Tessera.Checks -c Release -- --desktop
```

The first command exercises documents, format conversion, gestures, and rendering. The second opens the desktop app headlessly and checks file creation, duplicate opens, close-time saving, and reopening without a preview.

- For a bug fix, add a focused regression check. For a file-format change, check round trips and preservation of unknown fields.
- For rendering changes, inspect both themes. Run `dotnet run --project tests/Tessera.Checks -c Release -- --perf` on an idle machine when comparing performance.
- For package changes, run `dotnet pack Tessera.slnx -c Release -o bin/packages` and try referencing the packages in a separate project.

## Refresh the screenshots

Run this from the repository root when the editor or example templates change.

```sh
dotnet run --project tests/Tessera.Checks -c Release -- --screenshots docs/images
```

The capture opens built-in templates in temporary files and renders the app with Avalonia Headless and Skia. Inspect both PNGs before committing. Font rendering can vary by platform.

## Submit a pull request

Describe the user-visible change, link a related issue if there is one, and list the checks you ran. Include before and after screenshots for visible changes. Keep generated build outputs out of the commit and update the documentation when behavior changes.
