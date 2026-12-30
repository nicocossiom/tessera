using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Tessera.Canvas;

namespace Tessera.Editor;

public partial class BoardWindow
{
    public Action<Window, Control>? StyleLibrary { get; set; }

    async Task LibraryDialog(Board board, BoardView view, Action pickImage)
    {
        var title = T("Library", "Biblioteca");
        var page = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        var dialog = Dialogs.Window(title, page, Math.Clamp(Bounds.Width - 48, 760, 1040), Math.Clamp(Bounds.Height - 48, 520, 720));
        dialog.MinWidth = 740;
        dialog.MinHeight = 480;
        var browser = new Grid { ColumnDefinitions = new("310,*"), ColumnSpacing = 22, Margin = new(20, 10, 20, 20) };
        var browse = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, Content = browser };
        var tabs = Row();
        var selector = new Border
        {
            Name = "LibrarySelector", Child = tabs, Padding = new(2), BorderThickness = new(1), CornerRadius = new(8),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        selector.Bind(Border.BackgroundProperty, selector.GetResourceObservable("Panel"));
        selector.Bind(Border.BorderBrushProperty, selector.GetResourceObservable("Line"));
        page.Content = browse;
        if (StyleLibrary != null) StyleLibrary(dialog, selector);
        else
        {
            dialog.Content = null;
            DockPanel.SetDock(selector, Dock.Top);
            dialog.Content = new DockPanel { Children = { selector, page } };
            Dialogs.Style(this, dialog);
        }
        var list = new DockPanel();
        browser.Children.Add(list);
        var top = new StackPanel { Spacing = 8, Margin = new(0, 0, 0, 8) };
        DockPanel.SetDock(top, Dock.Top);
        list.Children.Add(top);
        var search = new TextBox { Name = "BoardSearch", PlaceholderText = T("Search diagrams…", "Buscar diagramas…") };
        top.Children.Add(search);
        var items = new WrapPanel();
        var scroll = new ScrollViewer { Content = items };
        list.Children.Add(scroll);
        var detail = new DockPanel();
        Grid.SetColumn(detail, 1);
        browser.Children.Add(detail);
        var heading = Dialogs.Text("");
        heading.FontSize = 21;
        heading.FontWeight = FontWeight.SemiBold;
        var hint = Dialogs.Text("");
        hint.Opacity = .75;
        var info = new StackPanel { Spacing = 6, Margin = new(0, 4, 0, 16), Children = { heading, hint } };
        DockPanel.SetDock(info, Dock.Top);
        detail.Children.Add(info);
        var previewBoard = new Board();
        var preview = new BoardView(previewBoard)
        {
            Name = "LibraryPreview", ShowGrid = view.ShowGrid, TileGrid = view.TileGrid, IsHitTestVisible = false, Focusable = false
        };
        preview.SetPaper(view.Paper);
        preview.SizeChanged += (_, _) => preview.Fit();
        var sample = new Border { CornerRadius = new(12), ClipToBounds = true, Child = preview };
        sample.Bind(Border.BackgroundProperty, sample.GetResourceObservable("Panel"));
        var catalog = LibraryItems(board, view, pickImage, includePicker: false);
        var symbolSection = T("Symbols", "Símbolos");
        LibraryItem? selected = null;
        Action? pending = null;
        Func<bool>? dirty = null;
        bool asking = false;
        void Commit(Action insert)
        {
            dirty = null;
            pending = insert;
            dialog.Close();
        }
        async Task<bool> Leave()
        {
            if (asking) return false;
            if (dirty?.Invoke() != true) return true;
            asking = true;
            try
            {
                return await Dialogs.Confirm(dialog, title, T("Discard your changes to this diagram?", "¿Descartar los cambios en este diagrama?"),
                    T("Discard", "Descartar"), T("Keep editing", "Seguir editando"));
            }
            finally { asking = false; }
        }
        dialog.Closing += async (_, e) =>
        {
            if (dirty?.Invoke() != true) return;
            e.Cancel = true;
            if (await Leave()) { dirty = null; dialog.Close(); }
        };
        async void Back()
        {
            if (!await Leave()) return;
            dirty = null;
            selector.IsVisible = true;
            page.Content = browse;
            dialog.Title = title;
        }
        void Customize()
        {
            if (selected?.Template is not { } template) return;
            selector.IsVisible = false;
            dialog.Title = T("Customize", "Personalizar") + " · " + template.Title;
            page.Content = TemplateEditor(board, view, [template], template, null, Commit, Back, check => dirty = check);
        }
        var customize = Dialogs.Button(T("Customize", "Personalizar"), Customize);
        customize.Name = "LibraryCustomize";
        var insert = Dialogs.Button(T("Insert", "Insertar"), () => { if (selected != null) Commit(selected.Insert); }, true);
        insert.Name = "LibraryInsert";
        var footer = Dialogs.Footer(customize, insert);
        footer.Margin = new(0, 16, 0, 0);
        DockPanel.SetDock(footer, Dock.Bottom);
        detail.Children.Add(footer);
        detail.Children.Add(sample);
        Button? active = null;
        void Select(LibraryItem entry, Button button)
        {
            active?.Classes.Remove("format-active");
            active = button;
            button.Classes.Add("format-active");
            selected = entry;
            heading.Text = entry.Title;
            hint.Text = entry.Description;
            customize.IsVisible = entry.Template != null;
            insert.Content = entry.Icon switch
            {
                "import" or "export" or "image" => entry.Title,
                "marker" or "highlight" or "link" => T("Use tool", "Usar herramienta"),
                _ => T("Insert", "Insertar")
            };
            if (entry.Template is { } template)
            {
                sample.Child = preview;
                previewBoard.ReplaceFrom(new DiagramDraft(template).Preview());
                preview.Fit();
            }
            else
            {
                var icon = Glyph(entry.Icon);
                icon.Width = icon.Height = 88;
                sample.Child = icon;
            }
        }
        var picker = new Grid { Margin = new(20, 12, 20, 18), ColumnDefinitions = new("205,*"), ColumnSpacing = 18 };
        var categories = new StackPanel { Spacing = 2 };
        picker.Children.Add(new ScrollViewer { Content = categories });
        var results = new DockPanel();
        Grid.SetColumn(results, 1);
        picker.Children.Add(results);
        var symbolSearch = new TextBox { Name = "SymbolSearch", PlaceholderText = T("Search symbols…", "Buscar símbolos…"), Margin = new(0, 0, 0, 10) };
        DockPanel.SetDock(symbolSearch, Dock.Top);
        results.Children.Add(symbolSearch);
        // Virtualize whole rows so the scrollbar spans the catalog without creating every glyph.
        var tiles = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<(string Id, string Title)[]>((entries, _) =>
            {
                if (entries == null) return null;
                var row = Row();
                row.Spacing = 0;
                foreach (var entry in entries)
                {
                    var icon = Glyph(entry.Id);
                    icon.Width = icon.Height = 25;
                    var tile = ActionItem(row, icon, entry.Title, () => Commit(() => InsertSymbol(view, board, entry.Id, entry.Title)), "Symbol_" + entry.Id);
                    tile.Width = tile.Height = 48;
                    tile.Margin = new(1);
                }
                return row;
            })
        };
        var tileScroll = new ScrollViewer { Name = "SymbolScroll", Content = tiles };
        var empty = Dialogs.Text(T("No matches", "Sin resultados"));
        results.Children.Add(new Panel { Children = { tileScroll, empty } });
        (string Id, string Title)[] matches = [];
        int columns = 0;
        void LayoutSymbols(bool refresh)
        {
            if (tileScroll.Bounds.Width <= 0) return;
            int count = Math.Max(1, (int)((tileScroll.Bounds.Width - 12) / 50));
            if (!refresh && count == columns) return;
            columns = count;
            tiles.ItemsSource = matches.Chunk(columns).ToArray();
        }
        tileScroll.SizeChanged += (_, _) => LayoutSymbols(false);
        int group = 0;
        var categoryIcons = new[] { "lucide-grid-2x2", "lucide-blocks", "cloud", "screen", "shield", "database", "mail",
            "lucide-truck", "globe", "lucide-arrow-right-left", "lucide-book", "lucide-shapes", "lucide-sun", "lucide-ellipsis" };
        for (int i = 0; i < SymbolGroups.Length; i++)
        {
            int index = i;
            var label = T(SymbolGroups[i].En, SymbolGroups[i].Es);
            var category = ActionItem(categories, GlyphWith(categoryIcons[i], label), label, () =>
            {
                group = index;
                FilterSymbols();
            }, "SymbolGroup" + i);
            category.HorizontalAlignment = HorizontalAlignment.Stretch;
            category.HorizontalContentAlignment = HorizontalAlignment.Left;
        }
        void FilterSymbols()
        {
            for (int i = 0; i < categories.Children.Count; i++)
                categories.Children[i].Classes.Set("format-active", group == i);
            tileScroll.Offset = default;
            var query = (symbolSearch.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool Match(string text) => query.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
            var basics = catalog.Where(x => x.Section == symbolSection && x.Icon != "link")
                .Select(x => (Id: x.Icon, x.Title, Search: x.Title + " " + x.Icon, Group: SymbolGroup(x.Icon)));
            matches = basics.Concat(SymbolIndex.Value).Where(x => (group == 0 || group == x.Group) && Match(x.Search))
                .DistinctBy(x => x.Id).Select(x => (x.Id, x.Title)).ToArray();
            empty.IsVisible = matches.Length == 0;
            LayoutSymbols(true);
        }
        symbolSearch.TextChanged += (_, _) => FilterSymbols();
        Button diagrams = null!, glyphs = null!;
        Button Segment(string icon, string label, string name, bool symbols)
        {
            var content = (StackPanel)GlyphWith(icon, label);
            content.Spacing = 5;
            content.Children[0].Width = content.Children[0].Height = 16;
            var button = ActionItem(tabs, content, label, () => Switch(symbols), name);
            button.Height = 25;
            button.MinHeight = 0;
            button.Padding = new(10, 0);
            button.VerticalContentAlignment = VerticalAlignment.Center;
            button.CornerRadius = new(5);
            button.FontSize = 12;
            return button;
        }
        diagrams = Segment("diagramTree", T("Diagrams", "Diagramas"), "BoardDiagrams", false);
        glyphs = Segment("lucide-shapes", symbolSection, "BoardSymbols", true);
        void Switch(bool symbols)
        {
            diagrams.Classes.Set("format-active", !symbols);
            glyphs.Classes.Set("format-active", symbols);
            browse.Content = symbols ? picker : browser;
            if (symbols) { FilterSymbols(); symbolSearch.Focus(); }
            else search.Focus();
        }
        void Filter()
        {
            items.Children.Clear();
            selected = null;
            active = null;
            scroll.Offset = default;
            var query = (search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool Match(string text) => query.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
            var matches = catalog.Where(x => x.Section != symbolSection &&
                Match($"{x.Title} {x.Section} {x.Description} {x.Icon}")).ToList();
            detail.IsVisible = matches.Count != 0;
            if (!detail.IsVisible) items.Children.Add(Dialogs.Text(T("No matches", "Sin resultados")));
            string? section = null;
            foreach (var entry in matches)
            {
                if (entry.Section != section)
                {
                    section = entry.Section;
                    items.Children.Add(new TextBlock { Text = section, FontWeight = FontWeight.SemiBold, Opacity = .75, Width = 280, Margin = new(6, 12, 0, 6) });
                }
                Button button = null!;
                button = ActionItem(items, GlyphWith(entry.Icon, entry.Title), entry.Title,
                    () => Select(entry, button), entry.Icon == "flow" ? "BoardFlow" : null);
                button.Width = 286;
                button.Height = 40;
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                button.DoubleTapped += (_, _) => Commit(entry.Insert);
                if (selected == null) Select(entry, button);
            }
        }
        search.TextChanged += (_, _) => Filter();
        diagrams.Classes.Add("format-active");
        Filter();
        dialog.Opened += (_, _) => search.Focus();
        await dialog.ShowDialog(this);
        view.Focus();
        pending?.Invoke();
    }
}
