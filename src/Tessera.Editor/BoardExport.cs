using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Tessera.Canvas;
namespace Tessera.Editor;

public partial class BoardWindow
{
    static readonly DataFormat<byte[]> SvgFormat = DataFormat.CreateBytesPlatformFormat(OperatingSystem.IsMacOS() ? "public.svg-image" : "image/svg+xml");
    static readonly DataFormat<byte[]> PngFormat = DataFormat.CreateBytesPlatformFormat(
        OperatingSystem.IsWindows() ? "PNG" : OperatingSystem.IsMacOS() ? "public.png" : "image/png");

    static async Task PublishClipboard(IClipboard clipboard, DataTransferItem item)
    {
        var transfer = new DataTransfer();
        transfer.Add(item);
        await clipboard.SetDataAsync(transfer);
        if (OperatingSystem.IsWindows()) await clipboard.FlushAsync();
    }

    static void AddRaster(DataTransferItem item, string svg)
    {
        // Readers can request the bitmap after the source window has closed.
        using var image = VectorImages.RasterizeToBitmap(svg, 2, true, 4000, 4000).Bitmap;
        using var encoded = new MemoryStream();
        image.Save(encoded, PngBitmapEncoderOptions.Default);
        var png = encoded.ToArray();
        item.Set(PngFormat, png);
        item.Set(DataFormat.Bitmap, () => new Bitmap(new MemoryStream(png, false)));
    }

    async Task Output(BoardView view, bool selection, bool copy, bool vector = false)
    {
        try
        {
            view.Finish();
            var svg = view.ExportSvg(selection);
            if (copy)
            {
                if (Clipboard == null) throw new InvalidOperationException(T("Clipboard unavailable", "Portapapeles no disponible"));
                var item = new DataTransferItem();
                if (vector)
                {
                    item.Set(SvgFormat, System.Text.Encoding.UTF8.GetBytes(svg));
                    item.SetText(svg);
                }
                try { AddRaster(item, svg); }
                catch (Exception ex) when (vector && ex is InvalidDataException or System.Xml.XmlException)
                {
                    // Large SVGs can exceed the optional bitmap preview's rendering limits.
                }
                await PublishClipboard(Clipboard, item);
                return;
            }
            string extension = vector ? "svg" : "png";
            var target = await StorageProvider.SaveFilePickerAsync(new()
            {
                SuggestedFileName = (selection ? "selection" : "diagram") + "." + extension,
                DefaultExtension = extension,
                FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = ["*." + extension] }]
            });
            if (target?.TryGetLocalPath() is not string path) return;
            using var raster = vector ? null : VectorImages.RasterizeToBitmap(svg, 2, true, 4096, 4096).Bitmap;
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            if (raster != null) raster.Save(file, PngBitmapEncoderOptions.Default); else await file.WriteAsync(System.Text.Encoding.UTF8.GetBytes(svg));
        }
        catch (Exception e) { await Dialogs.Warn(this, T("Export", "Exportar"), e.Message); }
    }
    void ContextActions(BoardView view, Action reopen, Action inspect, Action<bool> export)
    {
        var menu = new ContextMenu();
        view.ContextMenu = menu;
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            void Item(string icon, string title, Action run, string? shortcut = null, bool enabled = true)
            {
                var item = new MenuItem { Header = title, Icon = Glyph(icon), IsEnabled = enabled,
                    InputGesture = shortcut == null ? null : KeyGesture.Parse(shortcut) };
                item.Click += (_, _) => run();
                menu.Items.Add(item);
            }
            bool selection = view.SelectionCount > 0;
            if (selection) Item("duplicate", T("Copy", "Copiar"), () => _ = ExchangeClipboard(view, false), "Ctrl+C");
            Item("file", T("Paste", "Pegar"), () => _ = ExchangeClipboard(view, true), "Ctrl+V");
            if (selection)
            {
                Item("lucide-pipette", T("Copy style", "Copiar estilo"), view.CopyStyle, "Alt+C", view.CanCopyStyle);
                Item("lucide-paintbrush", T("Paste style", "Pegar estilo"), view.PasteStyle, "Alt+V", view.CanPasteStyle);
                var urls = view.SelectedLinks.ToArray();
                foreach (var uri in urls)
                    Item("link", T("Open link", "Abrir enlace") + (urls.Length > 1 ? " · " + uri.Host : ""), async () => await Launcher.LaunchUriAsync(uri));
                if (view.CanEditDiagram) Item("lucide-layout-template", T("Edit diagram","Editar diagrama"), reopen);

                if (view.Selection != null || view.SelectionCount > 1) Item("duplicate", T("Duplicate", "Duplicar"), view.Duplicate, "Ctrl+D");
                if (view.StyleTarget?.IsLine == true) Item("plus", T("Add point", "Añadir punto"), view.AddPoint, "Insert");
                if (view.SelectedPoint >= 0) Item("minus", T("Remove selected point", "Eliminar vértice seleccionado"), view.RemovePoint, "Delete");
                if (view.CanGroup) Item("groupCards", T("Group", "Agrupar"), () => view.Group(true), "Ctrl+G");
                if (view.CanUngroup) Item("ungroupCards", T("Ungroup", "Desagrupar"), () => view.Group(false), "Ctrl+Shift+G");
                if (view.SelectedPoint < 0) Item("close", T("Delete", "Eliminar"), view.Delete, "Delete");
                menu.Items.Add(new Separator());

            }
            Item("inspect", T("Properties", "Propiedades"), inspect, "I");
            Item("image", T("Copy as PNG", "Copiar como PNG"), () => _ = Output(view, selection, true), "Ctrl+Shift+C");
            Item("lucide-pen-tool", T("Copy as SVG", "Copiar como SVG"), () => _ = Output(view, selection, true, true), "Ctrl+Alt+C");
            if (selection)
            {
                Item("duplicate", T("Copy for Excalidraw", "Copiar para Excalidraw"), () => _ = CopyExternal(view, false));
                Item("duplicate", T("Copy for tldraw", "Copiar para tldraw"), () => _ = CopyExternal(view, true));
            }
            Item("export", T("Export…", "Exportar…"), () => export(selection));
        };
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.C or Key.V && e.KeyModifiers == command && !view.IsInteracting && e.Source is not TextBox && view.IsKeyboardFocusWithin)
            {
                e.Handled = true;
                _ = ExchangeClipboard(view, e.Key == Key.V);
            }
            else if (e.Key == Key.C && !view.Editing && e.Source is not TextBox &&
                (e.KeyModifiers == (command | KeyModifiers.Shift) || e.KeyModifiers == (command | KeyModifiers.Alt)))
            {
                e.Handled = true; _ = Output(view, view.SelectionCount > 0, true, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }
}