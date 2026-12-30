# Building and releasing Tessera

Create topic branches from `develop` and open pull requests back to it. Both `develop` and `main` require an up-to-date branch and the aggregate `Tessera checks` job. The checks cover the .NET solution, desktop scenarios, a package-only consumer, six native desktop builds and a Chromium startup test for the WebAssembly preview.

## Release process

Merge a release PR from `develop` into `main`. Only a push to the upstream `main` whose commit matches a merged PR can publish. The workflow uses `1.0.<workflow run number>` so all artifacts from a run share one version. A rerun retains the version. Keep the workflow identity stable to avoid resetting the counter.

GitHub Releases contains the installers, Windows portable archives, the web ZIP and the five .NET libraries. The workflow also publishes the libraries to GitHub Packages with its temporary GitHub token. The packages are not uploaded to nuget.org. No release credentials are embedded in the app.

Installed desktop builds check the stable releases at https://github.com/nicocossiom/tessera on startup. Velopack uses the installed runtime channel, downloads the full update and applies it after normal exit. Cancelling a document close keeps the app running. Keep the matching `releases.<rid>.json` and full update package together on every release. Portable development builds do not require an update service.

The builds are unsigned. Windows and macOS may warn or block installation. macOS notarization and Windows signing require publisher credentials. Linux users should make the AppImage executable before launching it.

## Local builds

Use .NET 10 and PowerShell 7.4 or newer. From a native host run, for example,

```powershell
./tools/package.ps1 -Version 0.1.0 -Rid win-x64
```

Choose `win-x64`, `win-arm64`, `osx-x64`, `osx-arm64`, `linux-x64` or `linux-arm64` to match the machine. Output is under `bin/release/<rid>/<version>`. Use a fresh version directory for each build.

## Web preview

```sh
dotnet workload install wasm-tools
dotnet publish src/Tessera.Web -c Release -o bin/web
```

Serve the contents of `bin/web/wwwroot` over HTTP with the WebAssembly MIME type. The app uses BoardView directly. Diagrams stay in the browser. Download the JSON Canvas document to keep edits. The preview includes drawing, opening, undo, redo, fit and SVG download. Desktop autosave, external image resolution, the template library and Velopack are desktop-only.
