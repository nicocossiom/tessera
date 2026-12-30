using Avalonia;
using System.Text.Json.Nodes;

namespace Tessera.Core;

public sealed partial class Card
{
    public int Rotation { get; }
    public bool FlipX { get; }
    public bool FlipY { get; }
    public Rect VisualBox { get; private set; }
    internal bool Transformed => Rotation != 0 || FlipX || FlipY;
    internal Matrix MatrixFor(Rect box, int extra = 0)
    {
        if (!Transformed && extra == 0) return Matrix.Identity;
        var center = box.Center;
        return Matrix.CreateTranslation(-center.X, -center.Y) *
            Matrix.CreateScale(FlipX ? -1 : 1, FlipY ? -1 : 1) *
            Matrix.CreateRotation((Rotation + extra) * Math.PI / 180) * Matrix.CreateTranslation(center.X, center.Y);
    }
    internal bool KeepLabelReadable => Shape != "plain" && (FlipX || FlipY);
    internal Matrix Unflip(Rect b) => Matrix.CreateTranslation(-b.Center.X, -b.Center.Y) *
        Matrix.CreateScale(FlipX ? -1 : 1, FlipY ? -1 : 1) * Matrix.CreateTranslation(b.Center.X, b.Center.Y);
    internal Point Local(Point p) => Transformed ? MatrixFor(Box).Invert().Transform(p) : p;
    internal Point Global(Point p) => Transformed ? MatrixFor(Box).Transform(p) : p;
    internal Point Port(string side) => Global(Scene.Anchor(Box, side));
    internal string SideAt(Point point) => Scene.Side(Box, Local(point));
    internal Point Grip => Global(Box.BottomRight);
}
