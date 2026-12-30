using Avalonia;
using Avalonia.Media;

namespace Tessera.Canvas;

public sealed partial class BoardView
{
    // Round caps on short dashes form a row of dots. A shared pen draws only
    // the dots, avoiding a translucent texture pass across every screen pixel.
    static readonly DashStyle GridPattern = new([0.01, 20 / 1.8 - 0.01], 0);
    static readonly Pen DarkDots = new(GridBrush("#33FFFFFF"), 1.8, GridPattern, PenLineCap.Round);
    static readonly Pen LightDots = new(GridBrush("#30000000"), 1.8, GridPattern, PenLineCap.Round);
    static IBrush GridBrush(string value) => new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Color.Parse(value));

    bool tileGrid;
    public bool TileGrid
    {
        get => tileGrid;
        set
        {
            if (value == tileGrid) return;
            tileGrid = value;
            if (value)
            {
                // Prepare the two cached textures outside a render pass.
                _ = LightStones.Value;
                _ = DarkStones.Value;
            }
            InvalidateVisual();
        }
    }
    static readonly Lazy<ImageBrush> LightStones = new(() => MosaicPattern.Brush(false, 1, .048));
    static readonly Lazy<ImageBrush> DarkStones = new(() => MosaicPattern.Brush(true, 1, .055));

    void DrawGrid(DrawingContext dc, bool dark)
    {
        double step = 20 * Zoom;
        while (step < 15) step *= 2;
        while (step > 30) step /= 2;
        double scale = step / 20;
        if (TileGrid)
        {
            double period = 480 * scale;
            using var transform = dc.PushTransform(Matrix.CreateScale(scale, scale) *
                Matrix.CreateTranslation(origin.X % period, origin.Y % period));
            dc.FillRectangle((dark ? DarkStones : LightStones).Value,
                new Rect(-480, -480, Bounds.Width / scale + 960, Bounds.Height / scale + 960));
            return;
        }
        var pen = dark ? DarkDots : LightDots;
        using var tile = dc.PushTransform(Matrix.CreateScale(scale, scale) *
            Matrix.CreateTranslation(origin.X % step - step, origin.Y % step - step));
        double end = Bounds.Width / scale + 60;
        for (double y = 0; y < Bounds.Height / scale + 60; y += 20)
            dc.DrawLine(pen, new Point(0, y), new Point(end, y));
    }
}
