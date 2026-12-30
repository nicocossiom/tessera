using Avalonia;
using Avalonia.Platform.Storage;
using Tessera.Canvas;

namespace Tessera.Editor;

public partial class BoardWindow
{
    sealed record LibraryItem(string Section, string Icon, string Title, string Description, Action Insert, Action? Customize = null, DiagramTemplate? Template = null);
    List<LibraryItem> LibraryItems(Board board, BoardView view, Action pickImage, bool includePicker = true)
    {
        var items = new List<LibraryItem>();
        string diagrams = T("Diagrams", "Diagramas"),
            data = T("Data models", "Modelos de datos"), symbols = T("Symbols", "Símbolos");
        void Add(string group, string icon, string text, string info, Action action) => items.Add(new(group, icon, text, info, action));
        Point Position(double width, double height)
        {
            var center = view.World(view.ViewCenter);
            var area = new Rect(center.X - width / 2, center.Y - height / 2, width, height);
            return board.Cards.Any(c => c.Box.Intersects(area.Inflate(32)))
                ? new Point(area.X, board.Cards.Max(c => c.Box.Bottom) + 100) : area.TopLeft;
        }
        void Item(string group, string icon, string title, string hint, string text, string shape, string color)
        {
            Add(group, icon, title, hint, () =>
            {
                var size = group == symbols ? new Size(172, 100) : new Size(320, 154);
                var card = Card.Create(new Rect(Position(size.Width, size.Height), size), text, shape, color);
                view.Tool = Tool.Select;
                view.Insert(card);
                view.Locate(card);
                view.EditSelection();
            });
        }
        var presets = Templates();
        if (includePicker) Add(diagrams, "lucide-layout-template", T("Customize a template…","Personalizar plantilla…"),
            T("Preview, edit and insert", "Vista previa, edición e inserción"), () => _ = TemplatePicker(board, view, presets));
        foreach (var preset in presets)
            items.Add(new(preset.Group, preset.Icon, preset.Title, preset.Hint,
                () => new DiagramDraft(preset).Insert(board, view), () => _ = TemplatePicker(board, view, presets, preset), preset));
        Item(diagrams, "uml", T("UML class", "Clase UML"), T("Attributes and operations", "Atributos y operaciones"),
            "Gateway\n− id: UUID\n− status: State\n+ connect()\n+ publish(data)", "class", "6");
        Item(data, "table", T("ER table", "Tabla ER"), T("SQL columns and constraints", "Columnas y restricciones SQL"),
            "Sensor\nid INTEGER PRIMARY KEY\nname VARCHAR(80) NOT NULL", "entity", "5");
        Add(data, "import", T("Import SQL…", "Importar SQL…"), T("Create a diagram from DDL", "Crea un diagrama desde DDL"), () => _ = Sql(true, board, view));
        Add(data, "export", T("Export SQL…", "Exportar SQL…"), T("Save table definitions", "Guarda definiciones de tablas"), () => _ = Sql(false, board, view));
        var documentation = T("Documentation", "Documentación");
        Add(documentation, "image", T("Insert images…", "Insertar imágenes…"), T("Insert a screenshot or logo", "Inserta una captura o un logo"), pickImage);
        Add(documentation, "marker", T("Numbered markers", "Marcadores numerados"), T("Click to number steps · M", "Numera pasos con clics · M"), () => view.Tool = Tool.Marker);
        Add(documentation, "highlight", T("Highlight region", "Resaltar zona"), T("Outline an area · B", "Dibuja un contorno · B"), () => view.Tool = Tool.Highlight);
        foreach (var (key, name) in new[]{("server",T("Server","Servidor")),("database",T("Database","Base de datos")),
            ("cloud",T("Cloud","Nube")),("router","Router"),("network","Switch"),("cpu","CPU"),("radio",T("Antenna","Antena")),
            ("sensor","Sensor"),("shield",T("Security","Seguridad")),("screen",T("Monitor","Monitor")),("user",T("Person","Persona")),
            ("gateway",T("Gateway","Pasarela")),
("balancer",T("Load balancer","Balanceador")),
("queue",T("Queue","Cola")),
("function",T("Function","Función")),
("bucket",T("Object storage","Objetos")),
("container",T("Container","Contenedor")),
("key",T("Credentials","Credenciales")),
("globe",T("Internet","Internet")),
("firewall",T("Firewall","Cortafuegos")),
("terminal",T("Terminal","Terminal")),
("cache",T("Cache","Caché")),
("logs",T("Logs","Registros")),
("mail",T("Mail","Correo")),("storage",T("Storage","Almacenamiento")),("box",T("Package","Paquete"))})
            Add(symbols, key, name, "", () => InsertSymbol(view, board, key, name));
        Add(symbols, "link", "URL", T("Link card", "Tarjeta de enlace"), () => view.Tool = Tool.Link);
        return items.GroupBy(item => item.Section).SelectMany(section => section).ToList();
    }
    async Task Sql(bool import, Board board, BoardView view)
    {
        try
        {
            if (import)
            {
                var picked = await StorageProvider.OpenFilePickerAsync(new() { FileTypeFilter = [new FilePickerFileType("SQL") { Patterns = ["*.sql"] }] });
                if (picked.FirstOrDefault()?.TryGetLocalPath() is not string path) return;
                var schema = Schema.Import(await File.ReadAllTextAsync(path));
                if (board.Cards.Count > 0 && !await Dialogs.Confirm(this, "SQL", T("Replace this board with the imported schema?", "¿Sustituir la pizarra por el esquema importado?"), T("Import", "Importar"))) return;
                board.ReplaceFrom(schema);
                view.Fit();
            }
            else
            {
                var text = Schema.Export(board);
                var picked = await StorageProvider.SaveFilePickerAsync(new() { SuggestedFileName = "schema.sql" });
                if (picked?.TryGetLocalPath() is not string path) return;
                await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(text));
            }
        }
        catch (Exception e) { await Dialogs.Warn(this, "SQL", e.Message); }
    }
}
