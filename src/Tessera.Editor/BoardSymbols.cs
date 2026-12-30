using Tessera.Symbols;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia;
using Tessera.Canvas;

namespace Tessera.Editor;

public partial class BoardWindow
{
    // Match canonical names first so e.g. cloud-upload stays with the other cloud operations.
    static readonly (string En, string Es, string Keys)[] SymbolGroups = [
        ("All symbols","Todos los símbolos",""),
        ("Technology logos","Logos tecnológicos","brand-"),
        ("Cloud & deployment","Nube y despliegue","cloud server container boxes box package workflow network webhook git- bot layers blocks component rocket"),
        ("Devices & networking","Dispositivos y redes","wifi ethernet router smartphone phone laptop tablet monitor pc computer cable bluetooth satellite radio antenna usb cpu memory-stick hard-drive printer battery nfc signal plug power circuit-board keyboard mouse"),
        ("Security & identity","Seguridad e identidad","lock unlock shield key fingerprint scan eye vault user contact badge id-card signature"),
        ("Data & development","Datos y desarrollo","database code file folder terminal binary binary-square bug table sheet chart graph variable function regex braces brackets columns rows square-code app-window"),
        ("Communication","Comunicación","mail message send inbox at-sign bell megaphone speech video mic audio volume headset rss cast podcast"),
        ("Industry & transport","Industria y transporte","factory car bus truck ship plane train construction crane warehouse drill wrench hammer cog settings tool gauge fuel tractor forklift traffic motor bolt fan turbine wind"),
        ("Places & navigation","Lugares y navegación","map earth globe compass navigation building house home landmark route locate pin mountain hospital hotel school store church signpost flag"),
        ("Flow & arrows","Flujos y flechas","arrow chevron move corner route split merge repeat refresh rotate undo redo step forward rewind play pause fast-forward shuffle repeat waypoints"),
        ("Documents & tools","Documentos y herramientas","book clipboard notebook pen pencil text type letter ruler paint palette brush eraser scissors highlighter list copy check stamp calendar clock timer alarm"),
        ("Shapes & layout","Formas y diseño","circle square triangle hexagon pentagon octagon diamond rectangle layout panel align grid frame crop star shapes ellipse separator"),
        ("Weather & nature","Tiempo y naturaleza","sun moon leaf flower tree snow wind rainbow umbrella tornado waves droplet mountain bird fish dog cat turtle rabbit butterfly"),
        ("Other","Otros","")
    ];
    static int SymbolGroup(string name)
    {
        if (name.StartsWith("cloud-", StringComparison.Ordinal) && name is not ("cloud-upload" or "cloud-download" or "cloud-cog" or "cloud-alert" or "cloud-off")) return SymbolGroups.Length - 2;
        for (int i = 1; i < SymbolGroups.Length - 1; i++)
            foreach (var key in GroupKeys[i])
                if (name.StartsWith(key, StringComparison.Ordinal)) return i;
        return SymbolGroups.Length - 1;
    }
    static readonly string[][] GroupKeys = SymbolGroups.Select(g => g.Keys.Split(' ')).ToArray();
    static readonly Lazy<(string Id, string Title, string Search, int Group)[]> SymbolIndex = new(() =>
        SymbolCatalog.Brands.Select(x => (x.Id, x.Title, x.Title + " " + x.Id + " technology logo tecnología " + (x.Id.StartsWith("brand-amazon") ? "AWS cloud nube " : "") + (x.Id is "brand-postgresql" or "brand-mysql" or "brand-redis" or "brand-mongodb" ? "database base datos " : ""), 1)).Concat(SymbolCatalog.Catalog.Select(symbol =>
        {
            var name = symbol.Id[7..];
            bool logo = name.StartsWith("brand-", StringComparison.Ordinal);
            if (logo) name = name[6..];
            var title = char.ToUpperInvariant(name[0]) + name[1..].Replace('-', ' ');
            int group = logo ? 1 : SymbolGroup(name);
            var category = SymbolGroups[group];
            return (symbol.Id, title, $"{name} {title} {symbol.Tags} {category.En} {category.Es}", group);
        }).OrderBy(entry => entry.group)).ToArray());

    static readonly DataFormat<string> SymbolData = DataFormat.CreateStringApplicationFormat("studio-board-symbol");
    void Draggable(Button tile, string id, string title)
    {
        PointerPressedEventArgs? press = null;
        Point start = default;
        tile.AddHandler(PointerPressedEvent, (_, e) => { if (e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed) { press = e; start = e.GetPosition(tile); } }, RoutingStrategies.Tunnel);
        tile.AddHandler(PointerReleasedEvent, (_, _) => press = null, RoutingStrategies.Tunnel);
        tile.AddHandler(PointerMovedEvent, async (_, e) =>
        {
            if (press is not { } p || !e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed || ((Vector)(e.GetPosition(tile) - start)).Length < 7) return;
            press = null;
            tile.IsEnabled = false;
            try
            {
                var data = new DataTransfer();
                data.Add(DataTransferItem.Create(SymbolData, id + "\n" + title));
                await DragDrop.DoDragDropAsync(p, data, DragDropEffects.Copy);
            }
            finally { tile.IsEnabled = true; }
        }, RoutingStrategies.Tunnel);
    }
    void InsertSymbol(BoardView view, Board board, string id, string title)
    {
        var at = view.World(view.ViewCenter);
        if (board.Cards.Any(c => c.Box.Intersects(new Rect(at - new Point(95, 60), new Size(190, 120)))))
            at = new Point(at.X, board.Cards.Max(c => c.Box.Bottom) + 110);
        view.PlaceSymbol(id, title, at, true, false);
        if (view.Selection is { } card) view.Locate(card);
    }
    void SymbolSettings(StackPanel panel, BoardView view, Card card)
    {
        AppearanceButton(panel, view, false, false, channel: "symbolColor");
        void Choice(string label, string[] options, int current, Action<int> change)
        {
            var row = Row(); panel.Children.Add(row);
            row.Children.Add(new TextBlock { Text = label, Width = 92, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            var field = new ComboBox { ItemsSource = options, SelectedIndex = current, Width = 122 };
            field.SelectionChanged += (_, _) => { if (field.SelectedIndex >= 0) Live(() => change(field.SelectedIndex)); };
            row.Children.Add(field);
        }
        bool solid = SymbolCatalog.Logo(card.Symbol!) != null;
        void Measure(string label, NumericUpDown field)
        {
            var row = Row(); panel.Children.Add(row);
            row.Children.Add(new TextBlock { Text = label, Width = 92, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            row.Children.Add(field);
        }
        Measure(T("Weight", "Grosor"), Spinner("SymbolWeight", (decimal)card.SymbolWeight, solid ? 0 : .1m, 5, 122, .1m,
            weight => Live(() => view.SetStyle("symbolWeight", ((int)(weight * 10)).ToString()))));
        if (card.Shape == "symbol") return;
        var placements = new[] { "top", "left", "right", "bottom", "center" };
        Choice(T("Position", "Posición"), [T("Top", "Arriba"), T("Left", "Izquierda"), T("Right", "Derecha"), T("Bottom", "Abajo"), T("Center", "Centro")], Array.IndexOf(placements, card.Placement), i => view.SetStyle("placement", placements[i]));
        Measure(T("Size", "Tamaño"), Number("SymbolSize", card.SymbolSize, 12, 200, 122,
            size => Live(() => view.SetStyle("symbolSize", size.ToString()))));
        ActionItem(panel, GlyphWith("close", T("Remove symbol", "Quitar símbolo")), T("Remove symbol", "Quitar símbolo"), () => view.SetStyle("symbol", ""));
    }
}
