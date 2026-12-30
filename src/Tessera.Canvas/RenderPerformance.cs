using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;


namespace Tessera.Canvas;

public sealed partial class BoardView
{
    readonly Dictionary<(string Color, double Weight, bool Dashed), Pen> lodPens = [];
    Pen LodPen(string color, double weight, bool dashed)
    {
        var key = (color, weight, dashed);
        if (lodPens.TryGetValue(key, out var pen)) return pen;
        if (lodPens.Count >= 256) lodPens.Clear();
        return lodPens[key] = new Pen(Brush(color), weight, dashed ? DashStyle.Dash : null);
    }

    IBrush LodFill(Card c)
    {
        var key = c.FillOpacity == 100 ? DisplayFill(c) : $"#{(c.FillOpacity * 255 + 50) / 100:X2}{DisplayFill(c)[1..]}";
        return Brush(key);
    }

    // Zoom-dependent low-detail card rendering for dense overviews (zoom < 0.16).
    // Avoids thrashing the 1024-entry Appearance cache, StreamGeometry allocations, and sub-pixel details.
    bool DrawCardLod(DrawingContext dc, Card c, double zoom, bool isOverview = false)
    {
        if (c.Transformed || zoom >= 0.16 || (!isOverview && c.Id == editingId) || c.Type == "file") return false;
        if (!isOverview && selected.Count > 0 && selected.Contains(c.Id)) return false;

        var b = c.Box;
        if (board.Cards.Count < 512 || c.Shape is "plain" or "symbol" or "ink") return false;

        if (c.Type == "group" || c.Shape == "highlight")
        {
            if (b.Width * zoom < 2 && b.Height * zoom < 2) return true;
            dc.DrawRectangle(null, LodPen(DisplayOutline(c), c.Weight, c.Dashed), b);
            return true;
        }

        var fill = LodFill(c);
        if (zoom < 0.09)
        {
            dc.FillRectangle(fill, b);
        }
        else
        {
            dc.DrawRectangle(fill, LodPen(DisplayOutline(c), c.Weight, c.Dashed), b);
        }
        return true;
    }

    // Cached overview card runs (batched same-color rectangles interleaved with non-batchable cards) for Fit/extreme zoom-out (zoom < 0.09).
    int overviewCardVersion = -1;
    readonly List<(IBrush? Fill, StreamGeometry? Geometry, int CardIndex)> overviewCardBatches = [];
    bool canBatchOverview;

    // Exact-zoom raster cache for static dense overviews so panning blits instead of re-rasterizing 25k primitives.
    RenderTargetBitmap? overviewBitmap;
    int overviewBitmapSpatialVersion = -1;
    int overviewBitmapEdgeVersion = -1;
    bool overviewBitmapDark;
    double overviewBitmapZoom;
    Rect overviewBitmapBounds;

    void DisposeOverviewCache()
    {
        overviewBitmap?.Dispose();
        overviewBitmap = null;
        overviewBitmapSpatialVersion = -1;
        overviewBitmapEdgeVersion = -1;
    }

    bool EnsureOverviewCardBatches()
    {
        var cards = board.Cards;
        if (overviewCardVersion != spatialVersion)
        {
            overviewCardVersion = spatialVersion;
            overviewCardBatches.Clear();
            canBatchOverview = true;
            // Keep paint order. Merge consecutive opaque batchable cards of the same color,
            // and interleave non-batchable cards (frames, ink, symbols, plain text) so mixed boards still batch.
            for (int i = 0; i < cards.Count;)
            {
                if (overviewCardBatches.Count >= 512)
                {
                    overviewCardBatches.Clear();
                    canBatchOverview = false;
                    break;
                }
                var first = cards[i];
                if (!Batchable(first))
                {
                    overviewCardBatches.Add((null, null, i++));
                    continue;
                }
                var color = DisplayFill(first);
                var geom = new StreamGeometry();
                using (var ctx = geom.Open())
                {
                    ctx.SetFillRule(FillRule.NonZero);
                    do
                    {
                        var r = cards[i++].Box;
                        ctx.BeginFigure(r.TopLeft, true);
                        ctx.LineTo(r.TopRight);
                        ctx.LineTo(r.BottomRight);
                        ctx.LineTo(r.BottomLeft);
                        ctx.EndFigure(true);
                    } while (i < cards.Count && Batchable(cards[i]) && DisplayFill(cards[i]) == color);
                }
                overviewCardBatches.Add((Brush(color), geom, -1));
            }
        }
        return canBatchOverview;

        static bool Batchable(Card c) => !c.Transformed && c.Type == "text" && c.Shape is not ("plain" or "highlight" or "ink" or "symbol") && c.FillOpacity == 100;
    }

    void DrawOverviewCardRuns(DrawingContext dc, double zoom, bool isOverview, Action<DrawingContext, Card>? drawFallback)
    {
        var cards = board.Cards;
        for (int i = 0; i < overviewCardBatches.Count; i++)
        {
            var (fill, geom, cardIndex) = overviewCardBatches[i];
            if (fill != null && geom != null)
            {
                using var opts = dc.PushRenderOptions(new RenderOptions { EdgeMode = EdgeMode.Aliased });
                dc.DrawGeometry(fill, null, geom);
            }
            else if (cardIndex >= 0 && cardIndex < cards.Count)
            {
                var card = cards[cardIndex];
                if (!DrawCardLod(dc, card, zoom, isOverview))
                    drawFallback?.Invoke(dc, card);
            }
        }
    }

    bool TryDrawOverviewSceneCached(DrawingContext dc, Rect view, bool dark, Action<DrawingContext, Card> drawFallback)
    {
        if (Zoom >= 0.09)
        {
            if (Zoom >= 0.16 && overviewBitmap != null) DisposeOverviewCache();
            return false;
        }
        if (hidden.Count > 0 || selected.Count > 0 || editingId != null || erased.Count > 0 ||
            board.Cards.Count < 512 || Moving || drag == "point")
            return false;

        if (!EnsureOverviewCardBatches()) return false;

        var content = ContentBounds;
        int pxW = (int)Math.Ceiling(content.Width * Zoom);
        int pxH = (int)Math.Ceiling(content.Height * Zoom);
        if (pxW is < 1 or > 2048 || pxH is < 1 or > 2048) return false;

        if (overviewBitmap == null || overviewBitmapSpatialVersion != spatialVersion ||
            overviewBitmapEdgeVersion != edgeVersion || overviewBitmapDark != dark ||
            overviewBitmapZoom != Zoom || overviewBitmapBounds != content)
        {
            overviewBitmap?.Dispose();
            overviewBitmap = new RenderTargetBitmap(new PixelSize(pxW, pxH));
            overviewBitmapSpatialVersion = spatialVersion;
            overviewBitmapEdgeVersion = edgeVersion;
            overviewBitmapDark = dark;
            overviewBitmapZoom = Zoom;
            overviewBitmapBounds = content;

            using var buffer = overviewBitmap.CreateDrawingContext();
            using var transform = buffer.PushTransform(
                Matrix.CreateTranslation(-content.Left, -content.Top) *
                Matrix.CreateScale(pxW / content.Width, pxH / content.Height));
            DrawEdgesFast(buffer, content, dark, false, Zoom, isOverview: true);
            DrawOverviewCardRuns(buffer, Zoom, isOverview: true, drawFallback);
        }

        dc.DrawImage(overviewBitmap, content);
        var cards = board.Cards;
        if (view.Contains(content))
        {
            VisibleCards = cards.Count;
        }
        else
        {
            int count = 0;
            for (int i = 0; i < cards.Count; i++) if (view.Intersects(cards[i].VisualBox)) count++;
            VisibleCards = count;
        }
        return true;
    }

    bool TryDrawOverviewCardsBatched(DrawingContext dc, Rect view, double zoom, bool isOverview = false, Action<DrawingContext, Card>? drawFallback = null)
    {
        if (zoom >= 0.09 || hidden.Count > 0 || (!isOverview && (selected.Count > 0 || editingId != null)) || board.Cards.Count < 512)
            return false;

        if (!EnsureOverviewCardBatches()) return false;
        DrawOverviewCardRuns(dc, zoom, isOverview, drawFallback);
        if (!isOverview)
        {
            var cards = board.Cards;
            if (view.Contains(ContentBounds))
            {
                VisibleCards = cards.Count;
            }
            else
            {
                int count = 0;
                for (int i = 0; i < cards.Count; i++) if (view.Intersects(cards[i].VisualBox)) count++;
                VisibleCards = count;
            }
        }
        return true;
    }
}
