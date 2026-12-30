using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tessera.Canvas;

namespace Tessera.Editor;

public partial class BoardWindow
{
    void LineField(StackPanel panel, string title, Control field)
    {
        var row = Row();
        row.Children.Add(new TextBlock { Text = title, Width = 106, VerticalAlignment = VerticalAlignment.Center });
        field.Width = 108;
        row.Children.Add(field);
        panel.Children.Add(row);
    }

    void HeadSettings(StackPanel panel, BoardView view, Card card)
    {
        panel.Children.Add(new TextBlock { Text = T("Arrowheads", "Puntas de flecha"), FontWeight = FontWeight.SemiBold });
        panel.Children.Add(Endings(view, false));
        string[] types = ["open", "triangle", "diamond", "circle", "bar"];
        var type = new ComboBox
        {
            Name = "HeadType", ItemsSource = new[] { T("Open", "Abierta"), T("Triangle", "Triángulo"), T("Diamond", "Rombo"), T("Circle", "Círculo"), T("Bar", "Barra") },
            SelectedIndex = Array.IndexOf(types, card.HeadType)
        };
        type.SelectionChanged += (_, _) =>
        {
            if (type.SelectedIndex >= 0) Live(() => view.SetStyle("head", types[type.SelectedIndex]));
        };
        LineField(panel, T("Type", "Tipo"), type);
        LineField(panel, T("Size", "Tamaño"), Number("HeadSize", card.HeadSize, 4, 48, 108,
            n => Live(() => view.SetStyle("headSize", n.ToString()))));
    }

    void LineProperties(StackPanel panel, BoardView view, Card card)
    {
        AppearanceButton(panel, view, true, false);
        LineField(panel, T("Line width", "Grosor"), Number("WireWeight", (int)card.Weight, 1, 12, 108,
            n => Live(() => view.SetStyle("weight", n.ToString()))));
        panel.Children.Add(StrokeOptions(card.StrokeStyle, style => Live(() => view.SetStyle("dash", style))));
        HeadSettings(panel, view, card);
        var routes = new[] { "straight", "elbow", "curve" };
        var route = new ComboBox { ItemsSource = new[] { T("Straight", "Recta"), T("Elbow", "En ángulo"), T("Curve", "Curva") },
            SelectedIndex = Array.IndexOf(routes, view.WireMode == "spline" ? "curve" : view.WireMode) };
        LineField(panel, T("Route", "Trazado"), route);
        route.SelectionChanged += (_, _) => { if (route.SelectedIndex >= 0) Live(() => view.SetRoute(routes[route.SelectedIndex])); };
        var jump = new CheckBox { Content = T("Jump over crossings", "Saltar cruces"), IsChecked = card.Jumps, Name = "WireJump" };
        jump.IsCheckedChanged += (_, _) => Live(() => view.SetStyle("jump", jump.IsChecked == true ? "1" : "0"));
        panel.Children.Add(jump);
        ActionItem(panel, GlyphWith("Connect", T("Avoid obstacles", "Evitar obstáculos")), T("Route around cards", "Rodear tarjetas"), () =>
        {
            if (!view.AvoidObstacles()) _ = Dialogs.Warn(this, Title ?? "", T("No clear path found.", "No hay una ruta libre."));
        });
        var points = Row(); panel.Children.Add(points);
        points.Children.Add(new TextBlock { Text = view.SelectedPoint < 0 ? T("Waypoints", "Vértices") : T("Point ", "Punto ") + (view.SelectedPoint + 1) + "/" + view.PointCount, Width = 106, VerticalAlignment = VerticalAlignment.Center });
        ActionItem(points, Glyph("minus"), view.SelectedPoint < 0 ? T("Remove last point", "Quitar último punto") : T("Remove selected point", "Eliminar vértice seleccionado"), view.RemovePoint).IsEnabled = view.PointCount > 0;
        ActionItem(points, Glyph("plus"), T("Add point", "Añadir punto"), view.AddPoint);
    }
}
