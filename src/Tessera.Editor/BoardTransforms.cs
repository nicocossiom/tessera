using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Tessera.Canvas;

namespace Tessera.Editor;

public partial class BoardWindow
{
    void TransformTools(Panel parent, BoardView view)
    {
        var row = Row(); parent.Children.Add(row);
        var target = view.StyleTarget!;
        var angle = Number("RotationAngle", target.Rotation, -360, 360, 82, n =>
        {
            if (view.StyleTarget is { } current && current.Id == target.Id && n != current.Rotation)
                Live(() => view.Rotate(n - current.Rotation));
        }, "∠");
        ToolTip.SetTip(angle, T("Angle in degrees", "Ángulo en grados"));
        row.Children.Add(angle);
        void Tool(string icon, string title, Action action)
        {
            var button = ActionItem(row, Glyph(icon), title, () => { action(); }, icon);
            button.Width = button.MinWidth = 32; button.Padding = new(4);
        }
        Tool("rotateLeft", T("Rotate left 90°", "Girar 90° a la izquierda"), () => view.Rotate(-90));
        Tool("rotateRight", T("Rotate right 90°", "Girar 90° a la derecha"), () => view.Rotate(90));
        Tool("mirrorX", T("Flip horizontally", "Voltear horizontalmente"), () => view.Mirror(true));
        Tool("mirrorY", T("Flip vertically", "Voltear verticalmente"), () => view.Mirror(false));
    }

    void AlignTools(Panel parent, BoardView view)
    {
        var row = Row(); parent.Children.Add(row);
        void Add(string axis, string title)
        {
            var button = ActionItem(row, Glyph("object" + axis), title, () => view.AlignObjects(axis), "ObjectAlign" + axis);
            button.Width = button.MinWidth = 52;
            if (axis.StartsWith("space")) button.IsEnabled = view.SelectionCount >= 3;
        }
        Add("left", T("Align left", "Alinear a la izquierda"));
        Add("center", T("Center horizontally", "Centrar horizontalmente"));
        Add("right", T("Align right", "Alinear a la derecha"));
        Add("spaceX", T("Distribute horizontally", "Distribuir horizontalmente"));
        row = Row(); parent.Children.Add(row);
        Add("top", T("Align top", "Alinear arriba"));
        Add("middle", T("Center vertically", "Centrar verticalmente"));
        Add("bottom", T("Align bottom", "Alinear abajo"));
        Add("spaceY", T("Distribute vertically", "Distribuir verticalmente"));
    }
}
