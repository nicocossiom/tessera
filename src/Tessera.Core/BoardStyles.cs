using Avalonia;
using System.Text.Json.Nodes;

namespace Tessera.Core;

public sealed partial class Card
{
    public bool SupportsRadius => Shape is "rectangle" or "rounded" or "pill" or "sticky" or "text" or "frame";
    public int MaxRadius => (int)(Math.Min(Box.Width, Box.Height) / 2);
    public int CornerRadius => Math.Min(MaxRadius, (int)Scene.Radius(this, Box));
}
