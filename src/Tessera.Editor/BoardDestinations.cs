using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tessera.Canvas;

namespace Tessera.Editor;

public partial class BoardWindow
{
    void ShowDestinations(Panel root, BoardView view, Point position, (Tool Mode, string Label)[] shapes, Action<string, string?> create)
    {
        var content = new StackPanel { Width = 288, Spacing = 8 };
        var popup = new Flyout
        {
            Content = content,
            Placement = PlacementMode.Bottom
        };
        var header = new DockPanel();
        var close = ActionItem(header, Glyph("close"), T("Cancel", "Cancelar"), popup.Hide);
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(new TextBlock { Text = T("Connect to…", "Conectar a…"), FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, FontSize = 16 });
        content.Children.Add(header);
        var search = new TextBox { Name = "DestinationSearch", PlaceholderText = T("Find a shape or icon", "Buscar forma o icono") };
        content.Children.Add(search);
        var grid = new WrapPanel { Width = 288 };
        content.Children.Add(grid);
        var pages = Row();
        content.Children.Add(pages);
        int page = 0;
        var back = ActionItem(pages, Glyph("lucide-chevron-left"), T("Previous", "Anterior"), () => page--);
        var count = new TextBlock { Width = 212, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        pages.Children.Add(count);
        var forward = ActionItem(pages, Glyph("lucide-chevron-right"), T("Next", "Siguiente"), () => page++);
        Action? first = null;
        void Populate()
        {
            grid.Children.Clear();
            first = null;
            var query = (search.Text ?? "").Trim();
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool Match(string s) => words.All(w => s.Contains(w, StringComparison.OrdinalIgnoreCase));
            (string Id, string Title, bool Icon)[] common = [
                ("server", T("Server", "Servidor"), true), ("database", T("Database", "Base de datos"), true),
                ("cloud", T("Cloud", "Nube"), true), ("user", T("User", "Usuario"), true),
                ("router", T("Router", "Enrutador"), true), ("storage", T("Storage", "Almacenamiento"), true),
                ("gateway", T("Gateway", "Puerta de enlace"), true), ("shield", T("Security", "Seguridad"), true)];
            var matches = shapes.Where(s => Match(s.Label + " " + s.Mode)).Select(s => (Id: s.Mode.ToString(), Title: s.Label, Icon: false))
                .Concat(common.Where(x => Match(x.Id + " " + x.Title)))
                .Concat(SymbolIndex.Value.Where(x => Match(x.Search))
                    .OrderBy(x => x.Title.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .Select(x => (Id: x.Id, Title: x.Title, Icon: true))).ToArray();
            const int size = 24;
            foreach (var item in matches.Skip(page * size).Take(size))
            {
                void Pick()
                {
                    popup.Hide();
                    view.Focus();
                    create(item.Icon ? item.Id : item.Id.ToLowerInvariant(), item.Icon ? item.Title : null);
                }
                first ??= Pick;
                var tile = ActionItem(grid, Glyph(item.Id), item.Title, Pick);
                tile.Width = 48; tile.Height = 44;
            }
            count.Text = matches.Length == 0 ? T("No matches", "Sin resultados") :
                $"{page * size + 1}–{Math.Min(matches.Length, (page + 1) * size)} / {matches.Length}";
            back.IsEnabled = page > 0;
            forward.IsEnabled = (page + 1) * size < matches.Length;
        }
        back.Click += (_, _) => Populate();
        forward.Click += (_, _) => Populate();
        search.TextChanged += (_, _) => { page = 0; Populate(); };
        search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; first?.Invoke(); }
            if (e.Key == Key.Escape) { e.Handled = true; popup.Hide(); view.Focus(); }
        };
        Populate();
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsVisible) return;
            var anchor = new Button
            {
                Name = "DestinationAnchor", Flyout = popup, Opacity = 0, Focusable = false,
                Width = 1, Height = 1, MinHeight = 0, MinWidth = 0, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(Math.Clamp(position.X, 0, view.Bounds.Width), Math.Clamp(position.Y, 0, view.Bounds.Height), 0, 0)
            };
            root.Children.Add(anchor);
            root.UpdateLayout();
            popup.Closed += (_, _) => root.Children.Remove(anchor);
            popup.ShowAt(anchor);
            search.Focus();
        });
    }
}
