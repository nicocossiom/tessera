using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Tessera.Canvas;

// Render one seamless field of hand-cut stones per brightness. Both surfaces
// reuse the same texture, with a much lighter touch behind a drawing.
public static class MosaicPattern
{
    const int Size = 480;
    static readonly Lazy<Bitmap> Light = new(() => Create(false)), Dark = new(() => Create(true));

    public static ImageBrush Brush(bool dark, double scale, double opacity) =>
        new((dark ? Dark : Light).Value)
        {
            TileMode = TileMode.Tile, Stretch = Stretch.Fill, Opacity = opacity,
            DestinationRect = new RelativeRect(0, 0, Size * scale, Size * scale, RelativeUnit.Absolute)
        };

    static Bitmap Create(bool dark)
    {
        const int count = 24, pitch = Size / count;
        var bitmap = new RenderTargetBitmap(new PixelSize(Size * 2, Size * 2));
        using var canvas = bitmap.CreateDrawingContext();
        using var scale = canvas.PushTransform(Matrix.CreateScale(2, 2));
        canvas.FillRectangle(dark ? Brushes.Black : Brushes.White, new Rect(0, 0, Size, Size));
        var random = new Random(531);
        // A shared, slightly uneven mesh keeps adjacent edges aligned. Wrap the
        // corner offsets so the texture repeats without a visible joint.
        var offsets = new Vector[count, count];
        double Jitter() => (random.NextDouble() - .5) * 5;
        for (int i = 0; i < count; i++)
            for (int j = 0; j < count; j++)
                offsets[i, j] = new Vector(Jitter(), Jitter());

        Point Corner(int i, int j) => new Point(i * pitch, j * pitch) + offsets[i % count, j % count];
        for (int row = 0; row < count; row++)
        {
            for (int i = 0; i < count; i++)
            {
                Point[] corners = [Corner(i, row), Corner(i + 1, row), Corner(i + 1, row + 1), Corner(i, row + 1)];
                var center = (corners[0] + corners[2]) / 2;
                var paint = new SolidColorBrush(dark ? Colors.White : Colors.Black, random.Next(26, 82) / 255d);
                var path = new StreamGeometry();
                using (var shape = path.Open())
                {
                    for (int k = 0; k < corners.Length; k++)
                    {
                        var stone = center + (corners[k] - center) * .94;
                        double chip = .015 + .09 * random.NextDouble();
                        var start = stone + (corners[(k + 3) % 4] - stone) * chip;
                        if (k == 0) shape.BeginFigure(start, true);
                        else shape.LineTo(start);
                        shape.LineTo(stone + (corners[(k + 1) % 4] - stone) * chip);
                    }
                    shape.EndFigure(true);
                }
                for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                {
                    if (!path.Bounds.Intersects(new Rect(-x * Size, -y * Size, Size, Size))) continue;
                    using var translate = canvas.PushTransform(Matrix.CreateTranslation(x * Size, y * Size));
                    canvas.DrawGeometry(paint, null, path);
                }
            }
        }
        return bitmap;
    }
}
