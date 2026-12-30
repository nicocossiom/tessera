using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Tessera.Canvas;

namespace Tessera.Editor;

/// <summary>Optional host-provided title bar with slots for the editor commands.</summary>
public sealed record BoardHeader(Control Content, double Height, Panel Document, Panel Actions, TextBlock Title)
{
    public double RowHeight { get; private set; } = Height;
    public double CornerHeight { get; private set; } = Height;
    internal event Action? LayoutChanged;
    public void Resize(double row, double corner)
    {
        RowHeight = row;
        CornerHeight = corner;
        LayoutChanged?.Invoke();
    }
}

public partial class BoardWindow : Window
{
    static string T(string en, string es) => EditorDefaults.Language == "es" ? es : en;

    public static void InsertImages(BoardView view, BoardFiles.ImageAsset[] assets, Point center)
    {
        if (assets.Length == 0) return;
        var columns = (int)Math.Ceiling(Math.Sqrt(assets.Length));
        var rows = (assets.Length + columns - 1) / columns;
        var cell = Math.Min(400, Math.Min(view.Bounds.Width * .75 / columns, view.Bounds.Height * .65 / rows) / view.Zoom);
        var cards = assets.Select((asset, i) =>
        {
            var scale = Math.Min(1, cell * .94 / Math.Max(asset.Width, asset.Height));
            var position = center + new Point(i % columns - (columns - 1) / 2d, i / columns - (rows - 1) / 2d) * cell;
            var size = new Size(Math.Max(1, asset.Width * scale), Math.Max(1, asset.Height * scale));
            return Card.Create(new Rect(position - new Point(size.Width, size.Height) / 2, size), asset.Path, "file");
        }).ToArray();
        view.Tool = Tool.Select;
        view.InsertDiagram(cards);
        view.SelectRows(cards);
    }

    readonly BoardView documentView;
    public Func<Task<string?>>? ChooseDestination { get; set; }
    public event Action<string>? FirstSaved;
    readonly Func<Task> saveDocument;
    public Task SaveDocumentAsync() => saveDocument();
    readonly Func<Task<bool>> canClose;
    bool approved;

    // A canceled quit must leave even previously discarded drafts available.
    public static async Task<bool> CloseAllAsync(IEnumerable<BoardWindow> documents)
    {
        var windows = documents.ToArray();
        try
        {
            foreach (var window in windows)
            {
                if (!window.IsVisible) continue;
                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                window.Activate();
                if (!await window.canClose()) return false;
                window.approved = true;
            }
            // Earlier windows could have been edited while another dialog was open.
            foreach (var window in windows.Where(w => w.IsVisible))
            {
                window.documentView.Finish();
                if (!window.approved) return false;
            }
            foreach (var window in windows.Where(w => w.IsVisible)) window.Close();
            return windows.All(w => !w.IsVisible);
        }
        finally
        {
            foreach (var window in windows) window.approved = false;
        }
    }

    public BoardWindow(BoardFiles document, IBoardPreferences? preferences = null, BoardHeader? header = null)
        : this(document, null, preferences, null, null, [], header) { }

    public BoardWindow(string directory, string file, Action<string>? saved = null,
        IBoardPreferences? preferences = null, Func<bool>? isActive = null,
        Func<string, Task>? open = null, params DataFormat<string>[] linkFormats)
        : this(new BoardFiles(directory, file), saved, preferences, isActive, open, linkFormats) { }

    BoardWindow(BoardFiles files, Action<string>? saved, IBoardPreferences? preferences,
        Func<bool>? isActive, Func<string, Task>? open, DataFormat<string>[] linkFormats, BoardHeader? header = null)
    {
        string file = (files.SourcePath ?? "Untitled.canvas") + ".svg";
        saved ??= _ => { };
        isActive ??= () => true;
        boardPreferences = preferences;
        exchangeFiles = files;
        var board = files.Board;
        var view = documentView = new BoardView(board) { ResolvePng = files.Image, ResolveFont = name => FontLibrary.Value.Resolve(name), Name = "BoardView" };
        appearanceMode = preferences?.BoardAppearance is "light" or "dark" ? preferences.BoardAppearance : "auto";
        lightPaper = preferences?.BoardLightBackground;
        darkPaper = preferences?.BoardDarkBackground;
        ApplyAppearance(view);
        ActualThemeVariantChanged += (_, _) =>
        {
            if (localTheme != null) Themes.Populate(localTheme, ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark);
            ApplyPaper(view);
        };
        view.ShowGrid = preferences?.BoardGrid ?? true;
        var title = T("Whiteboard", "Pizarra") + " · " + Path.GetFileNameWithoutExtension(file);
        Title = title; Width = 1250; Height = 800;
        MinWidth = 720;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        async Task SaveCopy(bool selection = false)
        {
            if (!view.Editing) view.Focus();
            view.Finish();
            try
            {
                var target = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = T("Save a new copy", "Guardar una copia nueva"),
                    SuggestedFileName = Path.GetFileNameWithoutExtension(file[..^4]) + (selection ? "-selection.canvas" : "-copy.canvas"),
                    DefaultExtension = "canvas",
                    FileTypeChoices = [new FilePickerFileType("JSON Canvas") { Patterns = ["*.canvas"] }]
                });
                if (target?.TryGetLocalPath() is not string path) return;
                var snapshot = selection ? view.SelectionBoard() : board;
                if (files.SourcePath == null)
                {
                    files.WriteDraft(path, snapshot, false);
                    return;
                }
                await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(snapshot.Serialize()));
            }
            catch (Exception ex) { await Dialogs.Warn(this, title, ex.Message); }
        }
        var autosave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
        bool reporting = false;
        Task<Board>? pending = null;
        void Complete(Task<Board> write)
        {
            if (pending != write) return;
            pending = null;
            var written = write.GetAwaiter().GetResult();
            board.MarkSaved(written);
            saved(file);
        }
        void Persist()
        {
            autosave.Stop();
            if (pending != null) Complete(pending);
            if (!board.Modified) return;
            files.Save();
            saved(file);
        }
        bool choosing = false;
        async Task<bool> FirstSave()
        {
            if (choosing) return false;
            choosing = true;
            try
            {
                string? path;
                if (ChooseDestination != null) path = await ChooseDestination();
                else
                {
                    var target = await StorageProvider.SaveFilePickerAsync(new()
                    {
                        Title = T("Save diagram", "Guardar diagrama"), SuggestedFileName = "Untitled.canvas",
                        DefaultExtension = "canvas", ShowOverwritePrompt = false,
                        FileTypeChoices = [new FilePickerFileType("JSON Canvas") { Patterns = ["*.canvas"] }]
                    });
                    if (target == null) return false;
                    path = target.TryGetLocalPath() ?? throw new IOException(T("Choose a local folder.", "Elige una carpeta local."));
                }
                if (path == null) return false;
                files.SaveFirst(path);
                file = files.SourcePath + ".svg";
                FirstSaved?.Invoke(files.SourcePath!);
                return true;
            }
            catch (Exception ex)
            {
                await Dialogs.Warn(this, T("Could not save diagram", "No se pudo guardar"), ex.Message);
                return false;
            }
            finally { choosing = false; }
        }
        async Task Save(bool automatic = false)
        {
            if (reporting) return;
            try
            {
                if (!automatic)
                {
                    if (!view.Editing) view.Focus();
                    view.Finish();
                    if (files.SourcePath == null) await FirstSave(); else Persist();
                    return;
                }
                if (pending != null || !board.Modified) return;
                autosave.Stop();
                var snapshot = board.Snapshot();
                var write = pending = Task.Run(() => { files.Write(snapshot); return snapshot; });
                // Observe completion on the UI thread, unless close or Ctrl+S already drained the write.
                await Task.WhenAny(write);
                Complete(write);
            }
            catch (Exception ex)
            {
                reporting = true;
                try
                {
                    if (await Dialogs.Confirm(this, title, ex.Message, T("Save a new copy", "Guardar una copia nueva")))
                        await SaveCopy();
                }
                finally { reporting = false; }
            }
        }
        board.Changed += () =>
        {
            approved = false;
            autosave.Stop();
            if (files.SourcePath != null && board.Modified) autosave.Start();
        };
        autosave.Tick += async (_, _) =>
        {
            if (!view.IsInteracting) await Save(true);
        };
        Closed += (_, _) => autosave.Stop();
        async Task AddImages(string[] paths, Point center)
        {
            try
            {
                var assets = await Task.Run(() => paths.Select(files.ImportImage).OfType<BoardFiles.ImageAsset>().ToArray());
                if (!isActive() || !IsVisible) return;
                if (assets.Length > 0)
                {
                    InsertImages(view, assets, center);
                    view.Focus();
                }
                if (paths.Length > assets.Length)
                    await Dialogs.Warn(this, title, T($"Skipped {paths.Length - assets.Length} files. Choose readable PNG, JPEG, WebP, BMP or GIF images up to 12 MB and 16 megapixels.",
                        $"Se omitieron {paths.Length - assets.Length} archivos. Elige imágenes PNG, JPEG, WebP, BMP o GIF válidas de hasta 12 MB y 16 megapíxeles."));
            }
            catch (Exception e) { if (IsVisible) await Dialogs.Warn(this, title, e.Message); }
        }
        async Task PickImage()
        {
            try
            {
                var picked = await StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = T("Insert images", "Insertar imágenes"),
                    AllowMultiple = true,
                    FileTypeFilter = [new FilePickerFileType("PNG, JPEG, WebP, BMP, GIF") { Patterns = BoardFiles.ImagePatterns }]
                });
                if (picked.Count > 0) await AddImages(picked.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray(), view.World(view.ViewCenter));
            }
            catch (Exception e) { await Dialogs.Warn(this, title, e.Message); }
        }
        saveDocument = () => Save();
        var layout = Workspace(view, board, files, selection => _ = SaveCopy(selection), () => _ = PickImage(), title, header);
        DragDrop.SetAllowDrop(view, true);
        view.AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = isActive() &&
            (e.DataTransfer.Contains(SymbolData) || linkFormats.Any(format => e.DataTransfer.Contains(format)) ||
             e.DataTransfer.Contains(DataFormat.File) || e.DataTransfer.Contains(DataFormat.Text))
            ? DragDropEffects.Copy : DragDropEffects.None);
        view.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (!isActive()) return;
            if (e.DataTransfer.TryGetValue(SymbolData) is { } payload)
            {
                var parts = payload.Split('\n', 2);
                if (parts.Length == 2) view.PlaceSymbol(parts[0], parts[1], view.World(e.GetPosition(view)), true, true);
                e.Handled = true; return;
            }
            var path = linkFormats.Select(format => e.DataTransfer.TryGetValue(format)).FirstOrDefault(value => value != null);
            var at = view.World(e.GetPosition(view));
            if (path != null) view.Insert(Card.Create(new Rect(at, new Size(240, 150)), path, "file", "5"));
            else if (e.DataTransfer.TryGetFiles() is { } dropped)
                _ = AddImages(dropped.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray(), at);
            else if (e.DataTransfer.TryGetText() is { Length: > 0 } text)
                view.Insert(Card.Create(new Rect(at, new Size(280, 100)), text, "plain"));
            else return;
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        });
        view.Activated += async c =>
        {
            if (isActive() && open != null)
                await open(c.Text);
        };
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.S && e.KeyModifiers == (command | KeyModifiers.Shift))
            {
                e.Handled = true;
                _ = SaveCopy();
            }
            else if (e.Key == Key.S && e.KeyModifiers == command) { e.Handled = true; _ = Save(); }
        }, RoutingStrategies.Tunnel);
        Content = layout;
        Opened += (_, _) => { view.Fit(); view.Focus(); };
        bool asking = false;
        async Task<bool> CanClose()
        {
            if (asking || reporting || choosing) return false;
            if (!view.Editing) view.Focus();
            view.Finish();
            if (!board.Modified && pending == null) return true;
            asking = true;
            try
            {
                if (files.SourcePath == null)
                {
                    var choice = await Dialogs.Unsaved(this);
                    return choice == Dialogs.Decision.Discard ||
                        (choice == Dialogs.Decision.Save && await FirstSave());
                }
                try { Persist(); return true; }
                catch (Exception ex)
                {
                    return await Dialogs.Confirm(this, title, ex.Message + "\n\n" + T("Discard unsaved changes?", "¿Descartar cambios sin guardar?"),
                        T("Discard", "Descartar"), T("Keep editing", "Seguir editando"));
                }
            }
            finally { asking = false; }
        }
        canClose = CanClose;
        Closing += async (_, e) =>
        {
            if (approved || e.Cancel) return;
            var result = CanClose();
            if (result.IsCompletedSuccessfully) { e.Cancel = !result.Result; return; }
            e.Cancel = true;
            if (await result)
            {
                approved = true;
                try { Close(); }
                finally { approved = false; }
            }
        };
    }
}
