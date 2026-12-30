using Tessera.Symbols;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using System.Text.Json.Nodes;

namespace Tessera.Canvas;

public enum Tool { Select, Pan, Connect, Ink, Eraser, Text, Sticky, Rectangle, Ellipse, Diamond, Link, Triangle, Hexagon, Parallelogram, Pill, Rounded, Marker, Highlight, Line, Highlighter, Frame, Star, Pentagon, Octagon, Trapezoid, Chevron, Arrow, Cross, Callout, Lasso, Bucket, Laser, Recognize }

public sealed partial class BoardView : Control
{
    readonly Board board;
    readonly HashSet<string> selected = [];
    readonly Dictionary<string, Card> index = [];
    readonly Dictionary<(string, bool, string, int, string), TextLayout> labels = [];
    readonly Dictionary<string, IBrush> colors = [];
    readonly Dictionary<string, Bitmap?> pictures = [];
    readonly Pen accent = new(Brushes.DodgerBlue, 2);
    readonly Pen viewportPen = new(Brushes.DodgerBlue, 1.4);
    IBrush selectionFill = new SolidColorBrush(Colors.DodgerBlue, .14);
    public void SetAccent(Color color)
    {
        accent.Brush = viewportPen.Brush = new SolidColorBrush(color);
        selectionFill = new SolidColorBrush(color, .14);
        uiPenZoom = -1;
        InvalidateVisual();
        ViewChanged?.Invoke();
    }
    readonly HashSet<string> visibleImages = [];
    readonly List<Point> stroke = [];
    Point origin, start, last;
    string? drag, source;
    bool space;
    TextBox? editor;
    Action<string>? apply;
    Tool tool;
    public Tool Tool { get => tool; set { Finish(); ChoosePoint(-1); Cancel(); number = null; tool = value; Updated(); } }
    public double Zoom { get; private set; } = 1;
    public Func<string, FontFamily> ResolveFont { get; set; } = name => new FontFamily(name);
    public void RefreshFonts() { ClearCrossingImage(); ClearLabels(); InvalidateVisual(); }
    void ClearLabels()
    {
        foreach (var layout in labels.Values) layout.Dispose();
        labels.Clear();
        labelOrder.Clear();
    }
    public bool ShowGrid { get; set; } = true;
    public const string DarkPaper = "#171717", LightPaper = "#FAFAFA";
    string? paper;
    bool darkPaper;
    public string Paper => paper ?? (ActualThemeVariant == ThemeVariant.Dark ? DarkPaper : LightPaper);
    public bool IsDarkPaper => paper == null ? ActualThemeVariant == ThemeVariant.Dark : darkPaper;
    public void SetPaper(string? hex)
    {
        if (hex != null) darkPaper = DarkColor(hex);
        paper = hex;
        SyncPaper();
        ViewChanged?.Invoke();
        InvalidateVisual();
        motion.InvalidateVisual();
    }
    public Point Screen(Point world) => world * Zoom + origin;
    public Card? Selection => selected.Count == 1 ? index.GetValueOrDefault(selected.First()) : null;
    readonly HashSet<string> hidden = [];
    readonly HashSet<string> locked = [];
    public bool IsVisibleLayer(string layer) => !hidden.Contains(layer);
    public bool IsLocked(string layer) => locked.Contains(layer);
    bool Available(Card c) => !hidden.Contains(c.Layer) && !locked.Contains(c.Layer);
    public void ToggleLayer(string layer, bool visibility)
    {
        Finish();
        var set = visibility ? hidden : locked;
        if (!set.Add(layer)) set.Remove(layer);
        if (visibility) hiddenVersion++;
        selected.Clear();
        Updated();
    }
    public void SelectRows(IEnumerable<Card> cards, bool toggle = false, bool locate = false)
    {
        Finish();
        SelectionChanged();
        if (!toggle) selected.Clear();
        if (!toggle && ReferenceEquals(cards, board.Cards) && !locate)
        {
            selected.EnsureCapacity(board.Cards.Count);
            foreach (var card in cards)
                if (Available(card)) selected.Add(card.Id);
            Updated();
            return;
        }
        var rows = cards.Where(c => Available(c) && index.ContainsKey(c.Id)).ToArray();
        var groups = rows.Where(c => c.Group != null).Select(c => c.Group).ToHashSet();
        var members = groups.Count == 0 ? rows : rows.Where(c => c.Group == null).Concat(board.Cards.Where(c => Available(c) && groups.Contains(c.Group))).ToArray();
        foreach (var c in members)
            if (!selected.Add(c.Id) && toggle) selected.Remove(c.Id);
        if (locate && rows.Length > 0) origin = ViewCenter - SelectedBounds.Center * Zoom;
        Updated();
    }

    public void ShiftSelection(bool forward)
    {
        var cards = board.Cards.ToArray();
        var adjacent = new Dictionary<string, int>();
        bool changed = false;
        for (int n = 0; n < cards.Length; n++)
        {
            int i = forward ? cards.Length - n - 1 : n;
            var c = cards[i];
            if (selected.Contains(c.Id) && adjacent.TryGetValue(c.Layer, out int j) && !selected.Contains(cards[j].Id))
            {
                (cards[i], cards[j]) = (cards[j], cards[i]);
                changed = true;
            }
            adjacent[c.Layer] = i;
        }
        if (changed) board.Commit(cards, board.Edges);
    }

    public void AssignLayer(string name)
    {
        if (!selected.Any(index.ContainsKey)) return;
        if (selected.Any(id => index.TryGetValue(id, out var c) && c.UnsupportedStyle)) return;
        if (!IsVisibleLayer(name) || IsLocked(name)) return;
        board.Update(selected, c => c.Change(style: ext => { if (name == "") ext.Remove("layer"); else ext["layer"] = name; }));
    }
    public bool IsInteracting => Editing || drag != null;
    public bool Editing => editor != null;
    public void Locate(Card c)
    {
        Finish();
        if (!Available(c)) return;
        Select(c, false);

        origin = ViewCenter - c.Box.Center * Zoom;
        Updated();
    }
    public void SetBounds(Rect box) { if (Selection != null) board.Update(selected, c => c.Change(box)); }
    public void EditSelection()
    {
        if (Selection is { } c) EditCard(c);
        else if (HasWire) Edit(WireLabel, LineBounds, LabelWire);
    }
    public bool Snap { get; set; }
    public string? Color { get; private set; }
    public int SelectionCount => selected.Count;
    public int VisibleCards { get; private set; }
    public Func<string, byte[]?>? ResolvePng { get; init; }
    public event Action? ViewChanged;
    public event Action<Card>? Activated;
    public Point World(Point p) => (p - origin) / Zoom;

    public BoardView(Board document)
    {
        board = document;
        ActiveLayer = board.Layers.Contains("") ? "" : board.Layers.First();
        motion = new MotionLayer(this) { IsHitTestVisible = false };
        VisualChildren.Add(motion);
        ClipToBounds = Focusable = true;
        RegisterGestures();

        Reindex();
        AttachedToVisualTree += (_, _) => { board.Changed += Reindex; Reindex(); };
        DetachedFromVisualTree += (_, _) =>
        {
            board.Changed -= Reindex;
            foreach (var b in pictures.Values) b?.Dispose();
            pictures.Clear();
            ClearLabels();
            appearances.Clear();
            appearanceOrder.Clear();
            ClearCrossingImage();
            DisposeOverviewCache();
        };
    }

    IReadOnlyList<Card>? indexedCards;
    Edge[]? indexedEdges;
    void Reindex()
    {
        if (ReferenceEquals(indexedCards, board.Cards) && ReferenceEquals(indexedEdges, board.Edges)) { ViewChanged?.Invoke(); return; }
        if (ActiveLayer != "" && !board.Layers.Contains(ActiveLayer) || ActiveLayer == "" && board.MainRemoved)
            ActiveLayer = board.Layers.First();
        SelectionChanged();
        var previous = indexedCards;
        var previousEdges = indexedEdges;
        indexedCards = board.Cards; indexedEdges = board.Edges;
        bool edgesChanged = !ReferenceEquals(previousEdges, indexedEdges);
        var outcome = SyncOutcome.NoRemovals;
        if (!ReferenceEquals(previous, indexedCards)) outcome = SyncIndex(previous, indexedCards);
        if (outcome != SyncOutcome.StyleOnly || edgesChanged) zoomBounds = null;
        if (edgesChanged || outcome == SyncOutcome.FullRebuild)
        {
            if (edgesChanged || edgeRecords.Length > 0) RebuildEdgeIndex(indexedEdges);
        }
        else if (outcome == SyncOutcome.GeometryRebuilt)
        {
            if (edgeRecords.Length > 0) RefreshEdgeGeometryOnly();
        }
        else if (!ReferenceEquals(previous, indexedCards) && outcome != SyncOutcome.StyleOnly)
        {
            UpdateEdgesForChangedCards(indexedCards, changedIndices);
        }
        if (selected.Count > 0 && (edgesChanged || outcome == SyncOutcome.FullRebuild)) PruneSelection();
        ChoosePoint(-1);
        Updated();
    }
    void Updated() { SelectionChanged(); if (SelectedPoint < 0) ChoosePoint(-1); InvalidateVisual(); motion.InvalidateVisual(); ViewChanged?.Invoke(); }
    // ViewChanged also drives the minimap. Hosts can skip rebuilding selection
    // controls when the only change is the camera.
    public bool IsViewportUpdate { get; private set; }
    void UpdateViewport()
    {
        if (SelectedPoint < 0) ChoosePoint(-1);
        InvalidateVisual();
        if (drag is not (null or "pan") || editingId != null) motion.InvalidateVisual();
        IsViewportUpdate = true;
        try { ViewChanged?.Invoke(); }
        finally { IsViewportUpdate = false; }
    }
    readonly MotionLayer motion;
    public bool Dragging => drag != null;
    bool Moving => drag is "move" or "size" or "rotate" or "radius";
    sealed class MotionLayer(BoardView owner) : Control
    {
        public override void Render(DrawingContext dc)
        {
            if (owner.drag is not (null or "pan") || owner.editingId != null || owner.laser.Count > 0) owner.DrawScene(dc, true);
        }
    }
    void BeginMotion() => BeginMotionIndexed();
    public int ScenePasses { get; private set; }
    public int MotionPasses { get; private set; }

    double leftInset, rightInset;
    public Point ViewCenter => new((Bounds.Width + leftInset - rightInset) / 2, Bounds.Height / 2);
    public void SetInsets(double left, double right)
    {
        if (leftInset == left && rightInset == right) return;
        leftInset = left; rightInset = right;
    }
    Rect? zoomBounds;
    Rect ContentBounds => zoomBounds ??= ComputeContentBounds();
    Rect ComputeContentBounds()
    {
        var cards = board.Cards;
        if (cards.Count == 0) return new(0, 0, 320, 120);
        if (edgeRecords.Length != board.Edges.Length) return Scene.Bounds(board);
        var box = cards[0].VisualBox;
        double minTop = cards[0].Box.Top;
        var padding = 32d;
        for (int i = 0; i < cards.Count; i++)
        {
            var c = cards[i];
            if (i > 0) box = box.Union(c.VisualBox);
            if (c.Box.Top < minTop) minTop = c.Box.Top;
            if (c.IsLine)
            {
                padding = Math.Max(padding, c.HeadSize * 1.3);
                foreach (var point in Scene.FreeRoute(c, c.Box)) box = box.Union(new Rect(c.Global(point), new Size(1, 1)));
            }
        }
        for (int i = 0; i < edgeRecords.Length; i++)
        {
            var edge = edgeRecords[i].Edge;
            if (edge.HasRouteKey)
            {
                var controls = edge.Controls;
                for (int j = 0; j < controls.Length; j++)
                    box = box.Union(new Rect(controls[j], new Size(1, 1)));
                if (edge.Mode == "curve")
                    box = box.Union(new Rect(box.X, minTop - 55, 1, 1));
            }
            if (edge.HasHeadSize) padding = Math.Max(64, padding);
        }
        return box.Inflate(padding);
    }
    double FitScale(Rect box) => Math.Clamp(Math.Min((Bounds.Width - leftInset - rightInset - 64) / box.Width,
        (Bounds.Height - 160) / box.Height), .02, 1);
    public double MinimumZoom => board.Cards.Count == 0 ? .05 : Math.Clamp(FitScale(ContentBounds) * .8, .02, .05);
    void ZoomAround(Point anchor, Point at, double factor)
    {
        double floor = factor >= 1 ? Zoom : Math.Min(Zoom, MinimumZoom);
        Zoom = Math.Clamp(Zoom * factor, floor, 6);
        origin = at - anchor * Zoom;
        if (factor < 1 && Zoom == floor && board.Cards.Count > 0)
        {
            var viewport = new Rect(World(default), World(new(Bounds.Width, Bounds.Height)));
            if (!viewport.Intersects(ContentBounds)) origin = ViewCenter - ContentBounds.Center * Zoom;
        }
    }
    public void CenterContent()
    {
        Finish();
        origin = ViewCenter - (board.Cards.Count == 0 ? default : ContentBounds.Center) * Zoom;
        UpdateViewport();
    }
    public void Fit()
    {
        Finish();

        Fit(ContentBounds);
    }
    public void Fit(Rect box)
    {
        Zoom = FitScale(box);
        origin = ViewCenter - box.Center * Zoom;
        UpdateViewport();
    }
    public void ScaleAt(Point at, double factor)
    {
        Finish();

        ZoomAround(World(at), at, factor);
        UpdateViewport();
    }
    public void Pan(Vector delta) { Finish(); origin += delta; UpdateViewport(); }
    IBrush Brush(string color)
    {
        if (colors.TryGetValue(color, out var brush)) return brush;
        if (colors.Count >= 128) colors.Clear();
        return colors[color] = new SolidColorBrush(Avalonia.Media.Color.Parse(color));
    }
    readonly Queue<(string, bool, string, int, string)> labelOrder = new();
    readonly Queue<Card> appearanceOrder = new();
    TextLayout Layout(string text, bool bold, Card? card)
    {
        var font = card?.Font ?? "Segoe UI";
        var size = card?.FontSize ?? 15;
        var color = card == null ? IsDarkPaper ? "#FFFFFF" : "#111111" : DisplayText(card);
        var key = (text, bold, font, size, color);
        if (labels.TryGetValue(key, out var cached)) return cached;
        if (labels.Count >= 1024 && labels.Remove(labelOrder.Dequeue(), out var evicted)) evicted.Dispose();
        labelOrder.Enqueue(key);
        var ink = Brush(color);
        var family = ResolveFont(font);
        var weight = bold ? FontWeight.Bold : FontWeight.Normal;
        List<ValueSpan<TextRunProperties>>? spans = null;
        int skip = 0;
        if (card != null && text.AsSpan().IndexOfAny('*', '_', '~') >= 0)
        foreach (System.Text.RegularExpressions.Match m in Scene.Inline.Matches(text))
        {
            var mark = m.Groups[1].Value;
            var type = new Typeface(family, mark == "~" ? FontStyle.Italic : FontStyle.Normal, mark == "**" ? FontWeight.Bold : weight);
            (spans ??= []).Add(new(m.Index - skip, m.Groups[2].Length, new GenericTextRunProperties(type, size, mark == "__" ? TextDecorations.Underline : null, ink)));
            skip += m.Length - m.Groups[2].Length;
        }
        var shown = skip == 0 ? text : Scene.Inline.Replace(text, "$2");
        return labels[key] = new TextLayout(shown, new Typeface(family, FontStyle.Normal, weight), size, ink, textStyleOverrides: spans);
    }
    void Label(DrawingContext dc, string text, Point at, bool bold = false, Card? card = null)
    {
        var layout = Layout(text, bold, card);
        layout.Draw(dc, at - new Point(layout.WidthIncludingTrailingWhitespace * (card?.AnchorFraction ?? .5), layout.Height / 2));
    }

    static void Line(DrawingContext dc, Pen pen, IReadOnlyList<Point> p)
    {
        for (int i = 1; i < p.Count; i++) dc.DrawLine(pen, p[i - 1], p[i]);
    }
    Rect Preview(Card c)
    {
        if (!selected.Contains(c.Id)) return c.Box;
        var d = Delta();
        if (drag == "size" && c.Transformed)
        {
            var delta = c.Local(c.Grip + (Point)d) - c.Box.BottomRight;
            var size = new Size(Math.Max(40, c.Box.Width + delta.X), Math.Max(32, c.Box.Height + delta.Y));
            var resized = new Rect(c.Box.Position, size);
            return resized.Translate((Vector)(c.Global(c.Box.TopLeft) - c.MatrixFor(resized).Transform(resized.TopLeft)));
        }
        return drag switch
        {
            "rotate" => c.Box.Translate((Vector)(turnMatrix.Transform(c.Box.Center) - c.Box.Center)),
            "move" => c.Box.Translate(d),
            "size" => new(c.Box.X, c.Box.Y, Math.Max(40, c.Box.Width + d.X), Math.Max(32, c.Box.Height + d.Y)),
            _ => c.Box
        };
    }
    Vector Delta()
    {
        if (!Snap) return last - start;
        var step = 20;
        return new(Math.Round((last.X - start.X) / step) * step, Math.Round((last.Y - start.Y) / step) * step);
    }


    // Cache immutable card layout in local coordinates so moving a card does not reflow it.
    sealed record Appearance(Pen Pen, IBrush Fill, (string Text, Point At, bool Bold)[] Lines, StreamGeometry? Ink, StreamGeometry? ShapeGeometry);
    readonly Dictionary<Card, Appearance> appearances = [];
    readonly Dictionary<(IBrush Brush, double Weight), Pen> symbolPens = [];
    Pen SymbolPen(IBrush brush, double weight)
    {
        var key = (brush, weight);
        if (symbolPens.TryGetValue(key, out var pen)) return pen;
        if (symbolPens.Count >= 128) symbolPens.Clear();
        return symbolPens[key] = new Pen(brush, weight, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    }
    static StreamGeometry BuildPolygonGeometry(Point[] points)
    {
        var path = new StreamGeometry();
        using (var ctx = path.Open())
        {
            ctx.BeginFigure(points[0], true);
            for (int i = 1; i < points.Length; i++) ctx.LineTo(points[i]);
            ctx.EndFigure(true);
        }
        return path;
    }
    static bool IsPolygonOrSketch(Card c) => StrokeStyles.Sketch(c) || c.Shape is "star" or "pentagon" or "octagon" or "trapezoid" or "chevron" or "arrow" or "cross" or "callout" or "triangle" or "hexagon" or "parallelogram" or "diamond";
    Appearance AppearanceOf(Card c)
    {
        if (appearances.TryGetValue(c, out var cached)) return cached;
        if (appearances.Count >= 1024) appearances.Remove(appearanceOrder.Dequeue());
        appearanceOrder.Enqueue(c);
        var localRect = new Rect(c.Box.Size);
        StreamGeometry? shapeGeom = null;
        if (IsPolygonOrSketch(c))
        {
            var pts = StrokeStyles.Sketch(c) ? StrokeStyles.Outline(c, localRect, Scene.Radius(c, localRect)) : Scene.Outline(c, localRect);
            if (pts.Length > 0) shapeGeom = BuildPolygonGeometry(pts);
        }
        return appearances[c] = new(StrokeStyles.Pen(Brush(DisplayOutline(c)), c.Weight, c.StrokeStyle, c.Shape == "ink"), Brush(c.FillOpacity == 100 ? DisplayFill(c) : $"#{(c.FillOpacity * 255 + 50) / 100:X2}{DisplayFill(c)[1..]}"),
            c.Text.Length == 0 ? [] : Scene.Lines(c, localRect).ToArray(),
            c.Shape == "ink" ? InkPath.Build(Scene.Outline(c, localRect), c.InkSpacing, c.Pressure, c.Weight) : null,
            shapeGeom);
    }
    StreamGeometry? liveStrokeGeom;
    int liveStrokeCount;
    Point liveStrokeLast;
    string? liveStrokeStyle;
    int liveStrokeWidth;
    bool liveStrokePressure;
    double liveStrokeSpacing;
    StreamGeometry GetLiveStrokeGeometry(IReadOnlyList<double>? levels)
    {
        var tail = stroke[^1];
        bool hasPressure = levels != null;
        if (liveStrokeGeom != null && liveStrokeCount == stroke.Count && liveStrokeLast == tail &&
            liveStrokeStyle == DrawingStyle && liveStrokeWidth == DrawingWidth &&
            liveStrokePressure == hasPressure && liveStrokeSpacing == inkSpacing)
            return liveStrokeGeom;
        liveStrokeCount = stroke.Count;
        liveStrokeLast = tail;
        liveStrokeStyle = DrawingStyle;
        liveStrokeWidth = DrawingWidth;
        liveStrokePressure = hasPressure;
        liveStrokeSpacing = inkSpacing;
        return liveStrokeGeom = InkPath.Build(stroke, inkSpacing, levels, DrawingWidth);
    }
    double uiPenZoom = -1;
    Pen? selectionBoxPen, selectionFramePen, portBorderPen;
    void EnsureUiPens()
    {
        if (uiPenZoom == Zoom) return;
        uiPenZoom = Zoom;
        accent.Thickness = 2 / Zoom;
        selectionBoxPen = new Pen(accent.Brush, 1.5 / Zoom);
        selectionFramePen = new Pen(accent.Brush, 1.5 / Zoom, DashStyle.Dash);
        portBorderPen = new Pen(Brushes.White, 1 / Zoom);
    }

    readonly Dictionary<string, Geometry> symbols = new();
    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        ScenePasses++;
        DrawScene(dc, false);
    }
    void DrawScene(DrawingContext dc, bool transient, Rect? overview = null, double overviewZoom = 1)
    {
        SyncPaper();
        EnsureUiPens();
        bool dark = IsDarkPaper;
        double effectiveZoom = overview != null ? overviewZoom : Zoom;
        if (transient) MotionPasses++;
        else if (overview == null)
        {
            dc.FillRectangle(Brush(Paper), new Rect(Bounds.Size));
            if (ShowGrid) DrawGrid(dc, dark);
        }
        using var transform = overview != null ? default : dc.PushTransform(Matrix.CreateScale(Zoom, Zoom) * Matrix.CreateTranslation(origin.X, origin.Y));
        var view = overview ?? new Rect(World(default), World(new(Bounds.Width, Bounds.Height))).Inflate(16 / Zoom);
        if (!transient && overview == null && TryDrawOverviewSceneCached(dc, view, dark, (ctx, card) => DrawCardOn(ctx, card, card.Box, true))) return;
        if (transient)
        {
            DrawLaser(dc);
            if (drag == "laser" || drag == null && editingId == null) return;
            if (drag == "lasso")
            {
                if (stroke.Count > 1)
                    dc.DrawGeometry(selectionFill, new Pen(accent.Brush, 1.5 / Zoom, DashStyle.Dash),
                        BuildPolygonGeometry(stroke.ToArray()));
                return;
            }
        }
        DrawSceneEdges(dc, view, dark, transient, effectiveZoom, overview != null);
        if (!transient)
        {
            if (overview != null)
            {
                if (TryDrawOverviewCardsBatched(dc, view, effectiveZoom, isOverview: true, drawFallback: (ctx, card) => DrawCardOn(ctx, card, card.Box, true))) return;
                var allCards = board.Cards;
                for (int i = 0; i < allCards.Count; i++)
                {
                    var card = allCards[i];
                    if (hidden.Count > 0 && hidden.Contains(card.Layer)) continue;
                    if (!DrawCardLod(dc, card, effectiveZoom, isOverview: true)) DrawCard(card, card.Box);
                }
                return;
            }
            VisibleCards = 0;
            visibleImages.Clear();
            if (erased.Count == 0 && TryDrawOverviewCardsBatched(dc, view, Zoom, drawFallback: (ctx, card) => DrawCardOn(ctx, card, card.Box, false))) return;
            var candidatesList = Visible(view);
            bool hideMoving = Moving || drag == "linePoint";
            bool hasHidden = hidden.Count > 0;
            bool hasErased = erased.Count > 0;
            for (int i = 0; i < candidatesList.Count; i++)
            {
                var c = candidatesList[i];
                if (!view.Intersects(c.VisualBox) || (hasHidden && hidden.Contains(c.Layer))) continue;
                VisibleCards++;
                if (c.Id != editingId && (!hideMoving || !selected.Contains(c.Id)))
                {
                    using var fade = hasErased && erased.Contains(c.Id) ? dc.PushOpacity(.24) : default;
                    if (!DrawCardLod(dc, c, Zoom)) DrawCard(c, c.Box);
                }
            }
            if (!Moving && tool == Tool.Select && selected.Count > 1 && CanStyle)
                DrawSelectionFrame();
            return;
        }
        if (editingId is { } idBeingEdited && index.TryGetValue(idBeingEdited, out var original) && editor != null)
        {
            var editing = CurrentEdit(original);
            DrawCard(editing, editing.Box);
            return;
        }
        if (drag == "linePoint" && Selection is { } free)
        {
            DrawCard(free, free.Box);
            return;
        }
        if (selected.Count > 128 && drag is "move" or "copy")
        {
            // Inverse translate the viewport and query the existing spatial index.
            var delta = Delta();
            var sourceView = view.Translate(-delta);
            foreach (var card in Visible(sourceView))
                if (selected.Contains(card.Id) && sourceView.Intersects(card.VisualBox))
                    DrawCard(card, card.Box.Translate(delta));
        }
        else if (Moving || drag == "copy")
        {
            foreach (var id in selected)
            {
                if (!index.TryGetValue(id, out var card)) continue;
                var box = drag == "copy" ? card.Box.Translate(Delta()) : Preview(card);
                if (drag == "rotate" || view.Intersects(card.Transformed ? box.TransformToAABB(card.MatrixFor(box)) : box)) DrawCard(card, box);
            }
        }
        if (drag is "rotate" or "radius")
        {
            if (selected.Count > 1)
            {
                using var rotateFrame = dc.PushTransform(turnMatrix);
                DrawSelectionFrame();
            }
            int degrees = (baseAngle + turn + 720) % 360;
            var at = last + new Point(16, 14) / Zoom;
            using var badge = dc.PushTransform(Matrix.CreateScale(1 / Zoom, 1 / Zoom) * Matrix.CreateTranslation(at.X, at.Y));
            var text = new FormattedText(drag == "radius" && Selection is { } target ? $"R {PreviewRadius(target)}" : $"{degrees}°", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, weight: FontWeight.SemiBold), 13, Brushes.White);
            dc.DrawRectangle(Brush(degrees % 45 == 0 ? "#1765BD" : "#26262C"), null, new Rect(0, 0, 52, 26), 8, 8);
            dc.DrawText(text, new Point((52 - text.Width) / 2, (26 - text.Height) / 2));
        }
        void DrawSelectionFrame()
        {
            var bounds = SelectedBounds;
            dc.DrawRectangle(null, selectionFramePen!, bounds.Inflate(6 / Zoom));
            DrawGrip(bounds, false);
        }
        void DrawGrip(Rect bounds, bool flip)
        {
            var stem = new Point(bounds.Center.X, flip ? bounds.Bottom : bounds.Top);
            var grip = flip ? stem + new Point(0, 28 / Zoom) : TopGrip(bounds);
            var pen = selectionBoxPen!;
            dc.DrawLine(pen, stem, grip);
            dc.DrawEllipse(Brushes.White, pen, grip, 6 / Zoom, 6 / Zoom);
            dc.DrawEllipse(accent.Brush, null, grip, 2.5 / Zoom, 2.5 / Zoom);
        }
        if (drag == "create" && draft != null)
        {
            var box = CreationBox();
            if (box.Width * Zoom < 2 || box.Height * Zoom < 2) return;
            using var alpha = dc.PushOpacity(.78);
            DrawCard(draft, box);
            dc.DrawRectangle(null, new Pen(accent.Brush, 1 / Zoom, DashStyle.Dash), box);
        }
        void DrawCard(Card c, Rect b) => DrawCardOn(dc, c, b, overview != null);
        void DrawCardOn(DrawingContext targetDc, Card c, Rect b, bool isOverviewPass)
        {
            using var orientation = c.Transformed || drag == "rotate" ? targetDc.PushTransform(c.MatrixFor(b, RotationDelta(c))) : default;
            var appearance = AppearanceOf(c);
            var pen = appearance.Pen;
            var fill = opacityPreview is int opacity && selected.Contains(c.Id)
                ? Brush($"#{(opacity * 255 + 50) / 100:X2}{DisplayFill(c)[1..]}") : appearance.Fill;

            using var highlight = c.IsHighlighter ? targetDc.PushOpacity(.42) : default;
            switch (c.Shape)
            {
                case "symbol" or "plain": break;
                case "ink" when c.IsLine:
                    var pathPreview = Scene.FreeRoute(c, b);
                    Point[]? knots = null;
                    if (drag == "linePoint" && selected.Contains(c.Id))
                    {
                        knots = PreviewKnots().Select(c.Local).ToArray();
                        pathPreview = Scene.Routed(knots[0], knots[^1], EditMode, knots[1..^1]);
                    }
                    var route = board.Bridges(c, pathPreview, hidden, c.MatrixFor(b).Invert());
                    targetDc.DrawGeometry(null, pen, Scene.Polyline(route));
                    if (c.StartArrow) DrawHead(targetDc, pen.Brush!, c, route[1], route[0]);
                    if (c.EndArrow) DrawHead(targetDc, pen.Brush!, c, route[^2], route[^1]);
                    if (selected.Contains(c.Id) && !isOverviewPass && tool == Tool.Select)
                        DrawKnots(targetDc, knots ?? Knots(WireMode, pathPreview, Scene.Outline(c, b)[1..^1]));
                    break;
                case "ink":
                    using (targetDc.PushTransform(Matrix.CreateTranslation(b.X, b.Y)))
                        targetDc.DrawGeometry(c.Pressure == null ? null : pen.Brush, c.Pressure == null ? pen : null,
                            b.Size == c.Box.Size ? appearance.Ink! : InkPath.Build(Scene.Outline(c, new Rect(b.Size)), c.InkSpacing, c.Pressure, c.Weight));
                    break;
                case "highlight": targetDc.DrawRectangle(null, pen, b, 5, 5); break;
                case "marker" or "ellipse": targetDc.DrawEllipse(fill, pen, b); break;
                case var _ when StrokeStyles.Sketch(c):
                case "star" or "pentagon" or "octagon" or "trapezoid" or "chevron" or "arrow" or "cross" or "callout" or "triangle" or "hexagon" or "parallelogram" or "diamond":
                    if (b.Size == c.Box.Size && !(drag == "radius" && Selection == c) && appearance.ShapeGeometry != null)
                    {
                        using (targetDc.PushTransform(Matrix.CreateTranslation(b.X, b.Y)))
                            targetDc.DrawGeometry(c.IsFrame || c.Type == "group" ? null : fill, pen, appearance.ShapeGeometry);
                    }
                    else
                    {
                        var points = StrokeStyles.Sketch(c) ? StrokeStyles.Outline(c, b, DisplayRadius(c, b)) : Scene.Outline(c, b);
                        targetDc.DrawGeometry(c.IsFrame || c.Type == "group" ? null : fill, pen, BuildPolygonGeometry(points));
                    }
                    break;
                default:
                    var radius = DisplayRadius(c, b);
                    targetDc.DrawRectangle(c.Type == "group" ? null : fill, pen, b, radius, radius);
                    break;
            }
            if (c.Symbol is { } key && SymbolCatalog.Path(key) is { } symbol)
            {
                if (!symbols.TryGetValue(key, out var icon))
                {
                    if (symbols.Count >= 128) symbols.Clear();
                    symbols[key] = icon = Geometry.Parse(symbol);
                }
                var r = Scene.SymbolBox(c, b);
                var color = Brush(DisplaySymbol(c));
                using var offset = targetDc.PushTransform(Matrix.CreateScale(r.Width / 24, r.Height / 24) * Matrix.CreateTranslation(r.X, r.Y));
                targetDc.DrawGeometry(SymbolCatalog.Logo(key) != null ? color : null, c.SymbolWeight == 0 ? null : SymbolPen(color, c.SymbolWeight), icon);
            }
            using (var labelTransform = c.KeepLabelReadable && c.Type != "file" ? targetDc.PushTransform(c.Unflip(b)) : default)
            {
                if (c.Shape is "entity" or "class") targetDc.DrawLine(pen, new(b.Left, b.Top + 36), new(b.Right, b.Top + 36));
                if (c.Type == "file" && (!isOverviewPass ? Picture(c.Text) : pictures.GetValueOrDefault(c.Text)) is Bitmap img)
                {
                    var k = Math.Min(b.Width / img.Size.Width, b.Height / img.Size.Height);
                    targetDc.DrawImage(img, b.CenterRect(new Rect(img.Size * k)));
                }
                else if (isOverviewPass && c.Shape != "plain" && !c.IsFrame) { }
                else if (editingId == c.Id && editor != null) DrawEditing(targetDc, c, b);
                else if ((Zoom >= .18 || c.Shape == "plain" || selected.Contains(c.Id)) && c.Text.Length > 0)
                {
                    var lines = b.Size == c.Box.Size ? appearance.Lines : Scene.Lines(c, new Rect(b.Size)).ToArray();
                    foreach (var line in lines) Label(targetDc, line.Text, line.At + b.Position, line.Bold, c);
                }
            }
            if (!isOverviewPass && editingId != c.Id && selected.Contains(c.Id) && tool is not (Tool.Ink or Tool.Highlighter or Tool.Eraser or Tool.Recognize or Tool.Laser))
            {
                var handlePen = selectionBoxPen!;
                targetDc.DrawRectangle(null, handlePen, b.Inflate(3 / Zoom));
                targetDc.DrawRectangle(Brushes.White, handlePen, new Rect(b.BottomRight - new Point(5, 5) / Zoom, new Size(10, 10) / Zoom), 2 / Zoom, 2 / Zoom);
                if (Selection == c && tool == Tool.Select)
                {
                    DrawGrip(b, c.FlipY);
                    if (ShowRadiusGrip(c, b))
                        targetDc.DrawEllipse(Brushes.White, handlePen, RadiusGrip(c, b), 5 / Zoom, 5 / Zoom);
                }
                if (Selection == c && tool == Tool.Select && c.Shape != "ink")
                    foreach (var side in sides) targetDc.DrawEllipse(accent.Brush, portBorderPen!, Scene.Anchor(b, side), 4.5 / Zoom, 4.5 / Zoom);

            }
        }
        if (drag == "box") dc.DrawRectangle(selectionFill, accent, new Rect(start, last).Normalize());
        if (drag is "wire" or "extend")
        {
            var target = Hit(last);
            var tip = last;
            if (target != null && target.Id != source)
            {
                tip = target.Port(target.SideAt(last));
                dc.DrawRectangle(null, accent, target.VisualBox.Inflate(4 / Zoom), 8, 8);
            }
            dc.DrawLine(accent, start, tip);
            DrawEnds(dc, accent.Brush!, 2 / Zoom, start, tip, drag == "wire" && LineStart, drag == "extend" || LineEndArrow);
        }
        if (drag == "ink")
        {
            var brush = Brush(DrawingColor);
            if (tool == Tool.Line && source != null && index.TryGetValue(source, out var fromCard) && LineTarget(last) is { } dest)
            {
                var ports = Attachment(fromCard, dest);
                var a = fromCard.Port(ports.Start);
                var z = dest.Port(ports.End);
                dc.DrawLine(StrokeStyles.Pen(brush, DrawingWidth, DrawingStyle), a, z);
                DrawEnds(dc, brush, DrawingWidth, a, z, LineStart, LineEndArrow);
                dc.DrawRectangle(null, accent, dest.VisualBox.Inflate(4 / Zoom), 8, 8);
                return;
            }
            using var tint = tool == Tool.Highlighter ? dc.PushOpacity(.42) : default;
            IReadOnlyList<double>? levels = stroke.Count < 2 ? null : usePressure ? forces :
                DrawingStyle == "draw" ? InkPath.Simulate(stroke, new Size(1, 1)) : null;
            dc.DrawGeometry(levels == null ? null : brush, levels == null ? EdgeStyledPen(brush, DrawingWidth, DrawingStyle) : null,
                GetLiveStrokeGeometry(levels));
            if (tool == Tool.Line && stroke.Count > 1)
            {
                DrawEnds(dc, brush, DrawingWidth, start, last, LineStart, LineEndArrow);
            }
        }
        if (drag == "erase")
        {
            long now = Environment.TickCount64;
            while (trail.Count > 0 && now - trail[0].Time > 220) trail.RemoveAt(0);
            using (dc.PushOpacity(.55))
            {
                var coral = Brush("#F15A63");
                for (int i = 1; i < trail.Count; i++)
                {
                    var t = i / (double)trail.Count * Math.Clamp(1 - (now - trail[i].Time) / 220d, 0, 1);
                    dc.DrawLine(new Pen(coral, (1 + 12 * t) / Zoom, lineCap: PenLineCap.Round), trail[i - 1].At, trail[i].At);
                }
            }
            dc.DrawEllipse(Brush("#50FF8080"), new Pen(Brush("#F15A63"), 1.5 / Zoom), last, 7 / Zoom, 7 / Zoom);
        }
    }
    Bitmap? Picture(string path)
    {
        visibleImages.Add(path);
        if (pictures.TryGetValue(path, out var hit)) return hit;
        // Keep the first visible set stable when more than 16 images share a viewport.
        if (pictures.Count >= 16)
        {
            var key = pictures.Keys.FirstOrDefault(k => !visibleImages.Contains(k));
            if (key == null) return null;
            pictures[key]?.Dispose();
            pictures.Remove(key);
        }
        if (ResolvePng?.Invoke(path) is not { } png) return pictures[path] = null;
        using var stream = new MemoryStream(png);
        return pictures[path] = new Bitmap(stream);
    }
}
