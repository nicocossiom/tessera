using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Media.Imaging;
namespace Tessera.Canvas;

public sealed partial class BoardView
{
    public Control CreateMap() => new MiniMap(this);
    sealed class MiniMap : Control
    {
        readonly BoardView owner;
        Point center;
        static readonly Pen LightFrame = new(new SolidColorBrush(Colors.Black, .28), 1);
        static readonly Pen DarkFrame = new(new SolidColorBrush(Colors.White, .32), 1);
        double scale;
        public MiniMap(BoardView view)
        {
            owner = view; Name = "MiniMap"; Width = 164; Height = 105;
            AttachedToVisualTree += (_, _) => owner.ViewChanged += InvalidateVisual;
            DetachedFromVisualTree += (_, _) => { owner.ViewChanged -= InvalidateVisual; scene?.Dispose(); scene = null; };
        }
        RenderTargetBitmap? scene;
        object? cards, edges;
        string? paper;
        HashSet<string> hidden = [];
        Rect content;
        bool dragging;
        Vector offset;
        public override void Render(DrawingContext dc)
        {
            var viewport = new Rect(owner.World(default), owner.Bounds.Size / owner.Zoom);
            if (scene == null || cards != owner.board.Cards || edges != owner.board.Edges || paper != owner.Paper ||
                (hidden.Count != owner.hidden.Count || (hidden.Count > 0 && !hidden.SetEquals(owner.hidden))))
            {
                cards = owner.board.Cards; edges = owner.board.Edges; paper = owner.Paper;
                hidden = owner.hidden.Count == 0 ? [] : [.. owner.hidden];
                bool hasContent = false;
                Rect cBounds = default;
                var boardCards = owner.board.Cards;
                for (int i = 0; i < boardCards.Count; i++)
                {
                    var card = boardCards[i];
                    if (hidden.Count > 0 && hidden.Contains(card.Layer)) continue;
                    cBounds = hasContent ? cBounds.Union(card.VisualBox) : card.VisualBox;
                    hasContent = true;
                }
                content = (hasContent ? cBounds : viewport.CenterRect(new Rect(owner.Bounds.Size))).Inflate(24);
                var edgeRecords = owner.edgeRecords;
                for (int i = 0; i < edgeRecords.Length; i++)
                {
                    var edge = edgeRecords[i];
                    if (edge.FromCard != null && edge.ToCard != null &&
                        (hidden.Count == 0 || (!hidden.Contains(edge.FromCard.Layer) && !hidden.Contains(edge.ToCard.Layer))))
                        content = content.Union(edge.Bounds);
                }
                var factor = Math.Min(512 / content.Width, 384 / content.Height);
                var pixels = new PixelSize(Math.Max(1, (int)Math.Ceiling(content.Width * factor)), Math.Max(1, (int)Math.Ceiling(content.Height * factor)));
                scene?.Dispose();
                scene = new RenderTargetBitmap(pixels);
                using var buffer = scene.CreateDrawingContext();
                double sx = pixels.Width / content.Width;
                double sy = pixels.Height / content.Height;
                using var transform = buffer.PushTransform(Matrix.CreateTranslation(-content.Left, -content.Top) *
                    Matrix.CreateScale(sx, sy));
                owner.DrawScene(buffer, false, content, Math.Min(sx, sy));
            }
            if (!dragging)
            {
                // Pan the map when the viewport reaches its edge. Distance from the
                // diagram must never affect the scale of the viewport indicator.
                var width = Math.Max(content.Width, Math.Max(owner.Bounds.Width, viewport.Width) * 1.35);
                var height = Math.Max(content.Height, Math.Max(owner.Bounds.Height, viewport.Height) * 1.35);
                scale = Math.Min((Width - 12) / width, (Height - 12) / height);
                var dx = Math.Max(0, ((Width - 12) / scale - viewport.Width) / 2);
                var dy = Math.Max(0, ((Height - 12) / scale - viewport.Height) / 2);
                center = new Point(Math.Clamp(content.Center.X, viewport.Center.X - dx, viewport.Center.X + dx),
                    Math.Clamp(content.Center.Y, viewport.Center.Y - dy, viewport.Center.Y + dy));
            }
            if (scale <= 0) return;
            var frame = new Rect(Bounds.Size).Deflate(.5);
            dc.DrawRectangle(owner.Brush(owner.Paper), owner.IsDarkPaper ? DarkFrame : LightFrame, frame, 6, 6);
            using var clip = dc.PushClip(new RoundedRect(frame.Deflate(.5), 5));
            var delta = new Point(Width / 2, Height / 2) - center * scale;
            using (dc.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(delta.X, delta.Y)))
                dc.DrawImage(scene, content);
            dc.DrawRectangle(owner.selectionFill, owner.viewportPen,
                new Rect(viewport.Position * scale + delta, viewport.Size * scale), 2, 2);
        }
        Point Target(PointerEventArgs e) => center + (e.GetPosition(this) - new Point(Width / 2, Height / 2)) / scale;
        void Navigate(PointerEventArgs e)
        {
            owner.Pan((Vector)(new Rect(owner.Bounds.Size).Center - owner.Screen(Target(e) + offset)));
            e.Handled = true;
        }
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (scale <= 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            var target = Target(e);
            var viewport = new Rect(owner.World(default), owner.Bounds.Size / owner.Zoom);
            offset = viewport.Contains(target) && !viewport.Contains(content) ? (Vector)(viewport.Center - target) : default;
            dragging = true;
            e.Pointer.Capture(this);
            Navigate(e);
            owner.Focus();
        }
        protected override void OnPointerMoved(PointerEventArgs e) { if (dragging) Navigate(e); }
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { if (dragging) e.Pointer.Capture(null); }
        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { dragging = false; InvalidateVisual(); }
    }
}
