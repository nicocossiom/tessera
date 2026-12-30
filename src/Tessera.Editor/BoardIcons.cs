using Tessera.Symbols;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Automation;

namespace Tessera.Editor;

public partial class BoardWindow
{
    // All toolbar glyphs share a 24 unit grid and the same stroke weight.
    public static Control CommandIcon(string name) => Glyph(name);
    static Control Glyph(string name, string? color = null)
    {
        var path = name switch
        {
            "delete" => "M3 6H21M9 6V3H15V6M5 6L6 21H18L19 6M10 10V17M14 10V17",
            "eye" => "M2 12Q12 -3 22 12Q12 27 2 12ZM15 12A3 3 0 1 1 9 12A3 3 0 1 1 15 12",
            "lock" => "M5 10H19V21H5ZM8 10V7A4 4 0 0 1 16 7V10",
            "table" => "M3 3H21V21H3ZM3 9H21M3 15H21M10 9V21",
            "image" => "M3 4H21V20H3ZM3 17L8 12L12 16L16 10L21 16M10 8A1.5 1.5 0 1 1 7 8A1.5 1.5 0 1 1 10 8",
            "marker" => "M21 12A9 9 0 1 1 3 12A9 9 0 1 1 21 12ZM9 10L12 7V17M9 17H15",
            "highlight" => "M3 8V4H7M17 4H21V8M21 16V20H17M7 20H3V16M7 8H17V16H7Z",
            "diagramTree" => "M8 2H16V8H8Z M12 8V12 M5 16V12H19V16 M2 16H8V22H2Z M16 16H22V22H16Z",
            "flow" => "M2 3H10V9H2ZM14 15H22V21H14ZM6 9V18H11M8 15L11 18L8 21",
            "state" => "M10 7A4 4 0 1 1 2 7A4 4 0 1 1 10 7M22 17A4 4 0 1 1 14 17A4 4 0 1 1 22 17M10 7H18V12M15 9L18 12L21 9",
            "data" => "M3 4H21L14 12V18L10 21V12Z",
            "uml" => "M3 3H21V21H3ZM3 9H21M3 15H21M7 12H12M7 18H15",
            "import" => "M12 2V15M7 10L12 15L17 10M3 15V21H21V15",
            "export" => "M12 15V2M7 7L12 2L17 7M3 15V21H21V15",
            "link" => "M9 15L15 9M10 7L13 4A5 5 0 0 1 20 11L17 14M14 17L11 20A5 5 0 0 1 4 13L7 10",
            "duplicate" => "M9 9H21V21H9ZM5 15H3V3H15V5",
            "sequence" => "M3 3H9V7H3ZM15 3H21V7H15ZM6 7V22M18 7V22M6 12H18L15 9M18 17H6L9 20",
            "file" => "M5 2H14L20 8V22H5ZM14 2V8H20M8 13H17M8 17H14",
            "menu" => "M4 6H20 M4 12H20 M4 18H20",
            "Select" => "M4 3L20 13L13 14L10 21Z",
            "Pan" => "M7 14V6a1.6 1.6 0 0 1 3.2 0v5V4a1.6 1.6 0 0 1 3.2 0v7V5a1.6 1.6 0 0 1 3.2 0v7V8a1.6 1.6 0 0 1 3.2 0v7q0 7-7 7q-4 0-6-3l-5-7q1-3 5 2Z",
            "Rectangle" => "M3 4H21V20H3Z",
            "Rounded" => "M8 4H16Q21 4 21 9V15Q21 20 16 20H8Q3 20 3 15V9Q3 4 8 4Z",
            "Ellipse" => "M21 12A9 9 0 1 1 3 12A9 9 0 1 1 21 12Z",
            "Pill" => "M9 6H15A6 6 0 0 1 15 18H9A6 6 0 0 1 9 6Z",
            "Triangle" => "M12 3L22 21H2Z",
            "Parallelogram" => "M7 4H22L17 20H2Z",
            "Hexagon" => "M7 4H17L22 12L17 20H7L2 12Z",
            "Diamond" => "M12 2L22 12L12 22L2 12Z",
            "Connect" => "M3 18H9Q12 18 12 15V9Q12 6 15 6H21M17 2L21 6L17 10",
            "end0" => "M2 12H22",
            "end1" => "M2 12H22M16 6L22 12L16 18",
            "end2" => "M2 12H22M8 6L2 12L8 18",
            "end3" => "M2 12H22M16 6L22 12L16 18M8 6L2 12L8 18",
            "lineArrow" => "M3 21L21 3M8 3H21V16",
            "Line" => "M5 19L19 5M3 19A2 2 0 1 0 7 19A2 2 0 1 0 3 19M17 5A2 2 0 1 0 21 5A2 2 0 1 0 17 5",
            "Frame" => "M6 2V22M18 2V22M2 6H22M2 18H22",
            "Highlighter" => "M6 14L16 3L22 9L11 19ZM7 15L4 18L7 21L10 18M2 22H16",
            "stroke-draw" => "M2 15C6 15 7 5 10 8C12 10 9 18 14 15S18 8 22 9",
            "stroke-solid" => "M2 12H22",
            "stroke-dotted" => "M2 12H2.1M7 12H7.1M12 12H12.1M17 12H17.1M22 12H22.1",
            "stroke-dashed" => "M2 12H6M10 12H14M18 12H22",
            "Lasso" => "M5 17C-1 14 2 4 12 4S26 14 17 17C14 18 11 18 9 17M9 17A2 2 0 1 1 5 17A2 2 0 1 1 9 17M7 19Q8 23 14 21",
            "Bucket" => "M4 3L12 11M2 13L11 4L20 13L11 22ZM3 13H19M20 16Q16 22 20 22Q24 22 20 16",
            "Laser" => "M2 19L12 9L15 12L5 22ZM17 7L21 3M13 5V2M19 11H22",
            "Recognize" => "M3 19L14 8L17 11L6 22H3ZM11 11L14 14M5 2V8M2 5H8M20 1V7M17 4H23M19 15V21M16 18H22",
            "Eraser" => "M4 16Q2 14 4 12L13 3Q14 2 16 4L21 9Q22 10 21 11L11 21H9ZM8 8L16 16M11 21H22",
            "stabilize" => "M2 16C6 16 6 6 12 6S18 16 22 16M3 9L6 6M18 6L21 9",
            "pressure" => "M3 19Q8 18 12 12T21 4Q20 11 15 16T3 19ZM6 4V12M3 9L6 12L9 9",
            "Ink" => "M3 21L5 15L17 3Q19 1 21 3Q23 5 21 7L9 19ZM15 5L19 9",
            "Text" => "M4 7V4H20V7M12 4V20M8 20H16",
            "Sticky" => "M4 3H20V15L14 21H4ZM14 21V15H20",
            "library" => "M3 4V20M7 4V20M11 4V20M15 4L21 20",
            "layers" => "M2 8L12 3L22 8L12 13ZM2 12L12 17L22 12M2 16L12 21L22 16",
            "inspect" => "M3 3H21V21H3ZM3 9H21M3 15H21M10 9V21",
            "map" => "M2 5L9 2L15 5L22 2V19L15 22L9 19L2 22ZM9 2V19M15 5V22",
            "moreShapes" => "M2 2H10V10H2ZM22 6A4 4 0 1 1 14 6A4 4 0 1 1 22 6M6 13L11 22H1ZM18 14V22M14 18H22",
            "Pentagon" => "M12 2L22 10L18 21H6L2 10Z",
            "Star" => "M12 2L15 9H22L17 14L19 22L12 17L5 22L7 14L2 9H9Z",
            "Chevron" => "M2 4H15L22 12L15 20H2L9 12Z",
            "Arrow" => "M2 8H12V3L22 12L12 21V16H2Z",
            "Cross" => "M8 2H16V8H22V16H16V22H8V16H2V8H8Z",
            "Callout" => "M2 3H22V17H11L5 22V17H2Z",
            "Octagon" => "M8 2H16L22 8V16L16 22H8L2 16V8Z",
            "Trapezoid" => "M7 4H17L22 20H2Z",
            "exitFocus" => "M9 3V9H3M15 3V9H21M15 21V15H21M9 21V15H3",
            "focus" => "M3 9V3H9M15 3H21V9M21 15V21H15M9 21H3V15",
            "fit" => "M3 5V19M21 5V19M6 12H18M9 9L6 12L9 15M15 9L18 12L15 15",
            "undo" => "M4 4V11H11M4 11A8.5 8.5 0 1 1 6 18",
            "redo" => "M20 4V11H13M20 11A8.5 8.5 0 1 0 18 18",
            "minus" => "M5 12H19",
            "plus" => "M5 12H19M12 5V19",
            "close" => "M5 5L19 19M19 5L5 19",
            "previous" => "M15 5L8 12L15 19",
            "next" => "M9 5L16 12L9 19",
            "rotateLeft" => "M3 4V10H9M3 10A9 9 0 1 1 5 18",
            "rotateRight" => "M21 4V10H15M21 10A9 9 0 1 0 19 18",
            "mirrorX" => "M12 2V6M12 10V14M12 18V22M8 5L2 19H8ZM16 5L22 19H16Z",
            "mirrorY" => "M2 12H6M10 12H14M18 12H22M5 8L19 2V8ZM5 16L19 22V16Z",
            "groupCards" => "M3 8V3H8M16 3H21V8M21 16V21H16M8 21H3V16M7 7H13V13H7ZM13 11H17V17H11V13",
            "ungroupCards" => "M3 3H10V10H3ZM14 14H21V21H14ZM15 9L21 3M16 3H21V8M9 15L3 21M3 16V21H8",
            "objectleft" => "M3 3V21M7 5H20V10H7ZM7 14H15V19H7Z",
            "objectcenter" => "M12 2V5M12 10V14M12 19V22M3 5H21V10H3ZM7 14H17V19H7Z",
            "objectright" => "M21 3V21M4 5H17V10H4ZM9 14H17V19H9Z",
            "objecttop" => "M3 3H21M5 7H10V20H5ZM14 7H19V15H14Z",
            "objectmiddle" => "M2 12H5M10 12H14M19 12H22M5 3H10V21H5ZM14 7H19V17H14Z",
            "objectbottom" => "M3 21H21M5 4H10V17H5ZM14 9H19V17H14Z",
            "objectspaceX" => "M3 3V21M21 3V21M9 6H15V18H9Z",
            "objectspaceY" => "M3 3H21M3 21H21M6 9H18V15H6Z",
            "texttop" => "M3 4H21M5 9H19M8 13H16",
            "textmiddle" => "M4 10H20M7 14H17M12 3V6M12 18V21",
            "textbottom" => "M3 20H21M5 15H19M8 11H16",
            "raise" => "M12 20V4M5 11L12 4L19 11",
            "lower" => "M12 4V20M5 13L12 20L19 13",
            "selectGroup" => "M5 3H19Q21 3 21 5V19Q21 21 19 21H5Q3 21 3 19V5Q3 3 5 3ZM7 12L11 16L17 9",
            "down" => "M6 9L12 15L18 9",
            _ => SymbolCatalog.Path(name) ?? throw new ArgumentException(name)
        };
        var icon = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(path), StrokeThickness = 1.8, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, Width = 24, Height = 24 };
        if (SymbolCatalog.Logo(name) is { } brand) { icon.Fill = Brush.Parse(color ?? brand.Color); icon.StrokeThickness = 0; }
        else if (color != null) icon.Stroke = Brush.Parse(color); else icon.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, icon.GetResourceObservable("Ink"));
        return new Viewbox { Width = 21, Height = 21, Child = icon };
    }
}
