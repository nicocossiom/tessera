using Avalonia;
using Avalonia.Media;
using System.Text.Json.Nodes;
using System.Runtime.CompilerServices;

namespace Tessera.Canvas;

public sealed partial class BoardView
{
    void DrawHead(DrawingContext dc, IBrush brush, Card style, Point prev, Point tip)
    {
        var closed = Scene.ClosedHead(style.HeadType);
        var path = Scene.Head(prev, tip, style.HeadType, style.HeadSize);
        dc.DrawGeometry(closed ? brush : null, EdgeStyledPen(brush, style.Weight, "solid"), Scene.Polyline(path, closed));
    }
}
