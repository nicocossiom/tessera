using Tessera.Symbols;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using System.Text.Json.Nodes;

namespace Tessera.Canvas;

public sealed partial class BoardView
{
    Card? draft;
    string? editingId;
    bool constrain;
    int? number;
    public string ActiveLayer { get; set; } = "";
    public void ContinueNumbers(int next) { Tool = Tool.Marker; number = next; Focus(); }
    Rect CreationBox(bool commit = false)
    {
        var size = tool switch { Tool.Frame => new Size(420, 270), Tool.Sticky => new Size(160, 160), Tool.Text => new Size(200, 40), Tool.Marker => new Size(40, 40), _ => new Size(200, 100) };
        var d = last - start;
        var w = Math.Max(Math.Abs(d.X), Math.Abs(d.Y));
        var end = constrain ? start + new Point(Math.CopySign(w, d.X), Math.CopySign(w, d.Y)) : last;
        var box = new Rect(start, end).Normalize();
        return tool == Tool.Marker || commit && Math.Max(box.Width, box.Height) * Zoom < 5 ? new Rect(start - new Point(size.Width / 2, size.Height / 2), size) : box;
    }
    Rect editBounds;
    protected override Size MeasureOverride(Size availableSize)
    {
        motion.Measure(availableSize);
        editor?.Measure(editBounds.Size);
        return new Size();
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        motion.Arrange(new Rect(finalSize));
        editor?.Arrange(editBounds);
        return finalSize;
    }
    public void Finish(bool commit = true)
    {
        if (editor is not { } box) return;
        editor = null; editingId = null; editPreview = null; selectingText = false;
        var save = apply;
        apply = null;
        VisualChildren.Remove(box);
        LogicalChildren.Remove(box);
        if (commit) save?.Invoke(box.Text ?? "");
        Updated();
    }
    void Edit(string text, Rect b, Action<string> save, Card? card = null)
    {
        Finish();
        apply = save;
        var box = editor = new TextBox { Text = text, AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var w = Math.Clamp(b.Width * Zoom, 180, 520);
        var h = Math.Clamp(b.Height * Zoom, 70, 320);
        var p = b.Center * Zoom + origin;
        editBounds = new Rect(Math.Clamp(p.X - w / 2, 0, Math.Max(0, Bounds.Width - w)),
            Math.Clamp(p.Y - h / 2, 0, Math.Max(0, Bounds.Height - h)), w, h);
        editingId = card?.Id;
        if (card != null)
        {
            editBounds = new Rect(Screen(card.VisualBox.TopLeft), card.VisualBox.Size * Zoom);
            // Native input provides keyboard, IME, clipboard and undo. Only the board paints the node.
            box.Opacity = 0;
            box.Cursor = textCursor;
            box.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                textAnchor = TextPosition(card, World(e.GetPosition(this)));
                box.CaretIndex = textAnchor;
                box.SelectionStart = box.SelectionEnd = textAnchor;
                selectingText = true;
                e.Pointer.Capture(this);
                e.Handled = true;
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            box.PropertyChanged += (_, change) =>
            {
                if (editor == box && (change.Property == TextBox.TextProperty || change.Property == TextBox.SelectionStartProperty || change.Property == TextBox.SelectionEndProperty || change.Property == TextBox.CaretIndexProperty))
                    motion.InvalidateVisual();
            };
            box.Background = Avalonia.Media.Brushes.Transparent;
            box.Foreground = Avalonia.Media.Brush.Parse("#182C46");
            box.BorderThickness = box.Padding = new Thickness(0);
            box.MinWidth = box.MinHeight = 0;
            box.FontFamily = ResolveFont(card.Font);
            box.FontSize = card.FontSize * Zoom;
            box.FontWeight = card.Shape == "marker" ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal;
            box.TextAlignment = Avalonia.Media.TextAlignment.Center;
            box.VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center;
            if (!card.Transformed && SymbolCatalog.Path(card.Shape) != null && b.Height >= 74) editBounds = editBounds.Deflate(new Thickness(0, 35 * Zoom, 0, 0));
        }
        LogicalChildren.Add(box);
        VisualChildren.Add(box);
        InvalidateMeasure();
        box.LostFocus += (_, _) => { if (editor == box) Finish(); };
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape || e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                Finish(e.Key == Key.Enter);
                Focus();
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Updated();
        box.Focus();
        box.SelectAll();
    }
    public event Action? ModelRequested;
    void EditCard(Card c)
    {
        if (c.Shape is "class" or "entity" && ModelRequested != null) { ModelRequested(); return; }
        if (c.Shape is "ink" or "symbol" && !c.IsLine || c.Type is not ("file" or "link" or "group" or "text")) return;
        Edit(c.Text, c.Box, t => { if (t != c.Text) board.Update(new HashSet<string> { c.Id }, v => WithContent(v, t)); }, c);
    }

    public string PenColor { get; set; } = "#465E7C";
    public int PenWidth { get; set; } = 2;
    public string HighlighterColor { get; set; } = "#FFCC19";
    public int HighlighterWidth { get; set; } = 12;
    public string StrokeStyle { get; set; } = "solid";
    public string FrameTitle { get; set; } = "Frame";
    public int DrawingWidth => tool == Tool.Highlighter ? HighlighterWidth : PenWidth;
    public string DrawingColor => tool == Tool.Bucket ? BucketColor : tool == Tool.Highlighter ? HighlighterColor : PenColor;
    public string DrawingStyle => tool == Tool.Highlighter ? "solid" : StrokeStyle;
    string? movingFrame;
    Point LineEnd(Point end, KeyModifiers modifiers)
    {
        if (!modifiers.HasFlag(KeyModifiers.Shift)) return end;
        var delta = end - start;
        var angle = Math.Round(Math.Atan2(delta.Y, delta.X) * 4 / Math.PI) * Math.PI / 4;
        return start + new Point(Math.Cos(angle), Math.Sin(angle)) * ((Vector)delta).Length;
    }
    public bool PressureEnabled { get; set; } = true;
    public bool Stabilize { get; set; } = true;
    readonly List<double> forces = [];
    readonly HashSet<string> erased = [];
    IPointer? dragPointer;
    bool usePressure;
    double inkSpacing;
    Avalonia.Media.Pen? inkHitPen;
    double inkHitWidth = -1;
    Avalonia.Media.Pen InkHitPen(double width)
    {
        if (inkHitPen != null && Math.Abs(inkHitWidth - width) < 0.001) return inkHitPen;
        inkHitWidth = width;
        return inkHitPen = new Avalonia.Media.Pen(Avalonia.Media.Brushes.Black, width,
            lineCap: Avalonia.Media.PenLineCap.Round, lineJoin: Avalonia.Media.PenLineJoin.Round);
    }
    bool TouchesInk(Card c, Point p, double tolerance)
    {
        var local = c.Local(p) - c.Box.Position;
        if (c.IsLine && c.Text.Length > 0)
        {
            var label = Layout(c.Text, false, c);
            var at = Scene.Lines(c, new Rect(c.Box.Size)).First().At;
            if (new Rect(at - new Point(label.Width * c.AnchorFraction, label.Height / 2), new Size(label.Width, label.Height)).Contains(local)) return true;
        }
        if (c.IsLine)
        {
            var route = board.Bridges(c, Scene.FreeRoute(c, c.Box), hidden, c.MatrixFor(c.Box).Invert());
            for (int i = 1; i < route.Length; i++)
                if (Distance(c.Local(p), route[i - 1], route[i]) <= tolerance + c.Weight / 2) return true;
            return false;
        }
        var path = AppearanceOf(c).Ink!;
        return (c.Pressure != null && path.FillContains(local)) ||
            path.StrokeContains(InkHitPen(c.Weight + 2 * tolerance), local);
    }
    readonly List<(Point At, long Time)> trail = [];
    Avalonia.Threading.DispatcherTimer? trailTimer;
    static bool FrameHit(Card card, Point at, double margin)
    {
        var p = card.Local(at);
        var b = card.Box;
        return b.Inflate(margin).Contains(p) && !b.Deflate(margin).Contains(p) ||
            new Rect(b.X, b.Y - 26, Math.Min(b.Width, card.Text.Length * card.FontSize * .7 + 12), 26).Contains(p);
    }
    bool EraserHit(Card c, Point at, double margin)
    {
        if (c.Shape == "ink") return TouchesInk(c, at, margin);
        if (c.IsFrame || c.Shape == "highlight" || c.Type == "group") return FrameHit(c, at, margin);
        var p = c.Local(at);
        var b = c.Box.Inflate(margin);
        if (!b.Contains(p)) return false;
        if (c.Shape is "ellipse" or "marker")
            return new Vector(2 * (p.X - b.Center.X) / b.Width, 2 * (p.Y - b.Center.Y) / b.Height).Length <= 1;
        var polygon = Scene.Outline(c, c.Box);
        if (polygon.Length == 0) return true;
        bool inside = false;
        for (int i = 0; i < polygon.Length; i++)
        {
            var a = polygon[i]; var z = polygon[(i + 1) % polygon.Length];
            if (Distance(p, a, z) <= margin) return true;
            if ((a.Y > p.Y) != (z.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (z.X - a.X) / (z.Y - a.Y)) inside = !inside;
        }
        return inside;
    }
    void Erase(Point from, Point to)
    {
        if (trailTimer == null)
        {
            trailTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
            trailTimer.Tick += (_, _) =>
            {
                if (trail.Count == 0 || drag != "erase") { trailTimer.Stop(); return; }
                motion.InvalidateVisual();
            };
        }
        trail.Add((to, Environment.TickCount64));
        if (trail.Count > 64) trail.RemoveAt(0);
        if (!trailTimer.IsEnabled) trailTimer.Start();
        var margin = 7 / Zoom;
        var area = new Rect(from, to).Normalize().Inflate(margin + 8);
        int steps = Math.Clamp((int)Math.Ceiling(((Vector)(to - from)).Length * Zoom / 5), 1, 2048);
        int old = erased.Count;
        static double SegmentDistance(Point a, Point b, Point c, Point d)
        {
            double Cross(Point u, Point v) => u.X * v.Y - u.Y * v.X;
            var r = b - a; var s = d - c;
            double det = Cross(r, s);
            if (Math.Abs(det) > 1e-9)
            {
                var ca = c - a;
                double t = Cross(ca, s) / det;
                double u = Cross(ca, r) / det;
                if (t is >= 0 and <= 1 && u is >= 0 and <= 1) return 0;
            }
            return Math.Min(Math.Min(Distance(a, c, d), Distance(b, c, d)), Math.Min(Distance(c, a, b), Distance(d, a, b)));
        }
        foreach (var c in Visible(area))
        {
            if (!Available(c) || erased.Contains(c.Id) || !area.Intersects(c.VisualBox)) continue;
            var hitBox = c.VisualBox.Inflate(margin + (c.Shape == "ink" ? c.Weight / 2 + 2 : 2));
            for (int i = 0; i <= steps; i++)
            {
                var pt = from + (to - from) * (i / (double)steps);
                if (!hitBox.Contains(pt) || !EraserHit(c, pt, margin)) continue;
                erased.Add(c.Id);
                break;
            }
        }
        bool indexed = CollectEdges(area);
        int count = indexed ? edgeCandidates.Count : edgeRecords.Length;
        for (int n = 0; n < count; n++)
        {
            int ei = indexed ? edgeCandidates[n] : n;
            ref var edgeRec = ref edgeRecords[ei];
            var edge = edgeRec.Edge;
            if (!edgeRec.Bounds.Intersects(area) || erased.Contains(edge.Id) || edgeRec.FromCard is not { } a ||
                edgeRec.ToCard is not { } b || !Available(a) || !Available(b)) continue;
            var route = EnsureStaticRoute(ref edgeRec, a.Box, b.Box);
            for (int j = 1; j < route.Length; j++)
            {
                if (SegmentDistance(from, to, route[j - 1], route[j]) <= margin)
                {
                    erased.Add(edge.Id);
                    break;
                }
            }
        }
        if (old != erased.Count) InvalidateVisual();
    }
    Card? Hit(Point p, double radius = 4)
    {
        foreach (var c in Visible(new Rect(p, new Size(1, 1)).Inflate(radius / Zoom + 8)).Reverse())
        {
            if (c.IsFrame && Available(c) && FrameHit(c, p, 5 / Zoom)) return c;
            if (c.IsLine && Available(c) && TouchesInk(c, p, radius / Zoom)) return c;
            if (!c.IsFrame && Available(c) && c.Box.Inflate(radius / Zoom + (c.Shape == "ink" ? 8 : 0)).Contains(c.Local(p)) && (c.Shape != "ink" || TouchesInk(c, p, radius / Zoom))) return c;
        }
        return null;
    }
    Edge? Wire(Point p, double radius = 6)
    {
        if (edgeRecords.Length == 0) return null;
        var area = new Rect(p, new Size(1, 1)).Inflate(radius / Zoom + 48);
        bool indexed = CollectEdges(area);
        int count = indexed ? edgeCandidates.Count : edgeRecords.Length;
        for (int n = count - 1; n >= 0; n--)
        {
            ref var rec = ref edgeRecords[indexed ? edgeCandidates[n] : n];
            var a = rec.FromCard;
            var b = rec.ToCard;
            if (a == null || b == null || !Available(a) || !Available(b)) continue;
            var edge = rec.Edge;
            if (!edge.HasRouteKey && !rec.Bounds.Intersects(area)) continue;
            var route = EnsureStaticRoute(ref rec, a.Box, b.Box);
            if (edge.HasStrokeKey || edge.Label != null)
            {
                var style = Scene.LineCard(edge);
                if (edge.Jumps) route = board.Bridges(style, route, hidden);
                if (style.Text.Length > 0)
                {
                    var layout = Layout(style.Text, false, style);
                    var at = Scene.LabelPosition(style, route) - new Point(layout.Width * style.AnchorFraction, layout.Height / 2);
                    if (new Rect(at, new Size(layout.Width, layout.Height)).Contains(p)) return edge;
                }
            }
            for (int i = 1; i < route.Length; i++)
                if (Distance(p, route[i - 1], route[i]) * Zoom <= radius) return edge;
        }
        return null;
    }
    Card? HitSelectedGrip(Point at, double radius)
    {
        if (selected.Count == 0) return null;
        if (selected.Count <= 64)
        {
            Card? found = null;
            foreach (var id in selected)
                if (index.TryGetValue(id, out var c) && ((Vector)(at - c.Grip)).Length * Zoom < radius)
                    found = c;
            return found;
        }
        var hitArea = new Rect(at, new Size(1, 1)).Inflate(radius / Zoom + 4);
        var nearby = Visible(hitArea);
        for (int i = nearby.Count - 1; i >= 0; i--)
        {
            var c = nearby[i];
            if (selected.Contains(c.Id) && ((Vector)(at - c.Grip)).Length * Zoom < radius)
                return c;
        }
        return null;
    }
    void Select(Card c, bool add)
    {
        SelectionChanged();
        if (!add) selected.Clear();
        bool remove = selected.Contains(c.Id);
        if (c.Group == null)
        {
            if (remove) selected.Remove(c.Id); else selected.Add(c.Id);
            return;
        }
        var allCards = board.Cards;
        for (int i = 0; i < allCards.Count; i++)
        {
            var item = allCards[i];
            if (Available(item) && (item == c || item.Group == c.Group))
            {
                if (remove) selected.Remove(item.Id); else selected.Add(item.Id);
            }
        }
    }
    Card OnActiveLayer(Card card) =>
        ActiveLayer != "" && board.Layers.Contains(ActiveLayer) && IsVisibleLayer(ActiveLayer) && !IsLocked(ActiveLayer)
            ? card.Change(style: x => x["layer"] = ActiveLayer) : card;

    public void InsertDiagram(Card[] cards, params (int From, int To, string? Label)[] links)
    {
        Finish();
        board.AddDiagram(cards.Select(OnActiveLayer).ToArray(), links);
    }
    public void Insert(Card c)
    {
        Finish();
        c = OnActiveLayer(c);
        board.Add(c);
        Select(c, false);
        Updated();
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (editor != null && e.Source != this || BeginContact(e)) return;
        var props = e.GetCurrentPoint(this).Properties;
        bool pen = e.Pointer.Type == PointerType.Pen;
        bool finger = e.Pointer.Type == PointerType.Touch;
        bool rubber = props.IsEraser || props.IsInverted;
        bool barrel = pen && props.IsBarrelButtonPressed && !rubber;
        if (props.IsRightButtonPressed && !rubber && !barrel)
        {
            Finish(); Focus(); var point = World(e.GetPosition(this));
            var knots = EditableKnots();
            int vertex = knots.Length > 2 ? Array.FindIndex(knots, 1, knots.Length - 2, at => ((Vector)(at - point)).Length * Zoom <= 10) : -1;
            ChoosePoint(vertex - 1);
            if (vertex > 0) { Updated(); base.OnPointerPressed(e); return; }
            if (Hit(point) is { } target) { if (!selected.Contains(target.Id)) Select(target, false); }
            else { selected.Clear(); if (Wire(point) is { } link) selected.Add(link.Id); }
            Updated(); base.OnPointerPressed(e); return;
        }
        if (!finger && !pen && !props.IsLeftButtonPressed && !props.IsMiddleButtonPressed) return;
        Focus();
        Finish();
        start = last = World(e.GetPosition(this));
        var hit = tool is Tool.Ink or Tool.Eraser or Tool.Highlighter or Tool.Recognize or Tool.Lasso or Tool.Laser or Tool.Bucket ? null : Hit(start, finger ? 11 : 4);
        if (tool == Tool.Select)
            hit = HitSelectedGrip(start, finger ? 18 : 10) ?? hit;
        bool add = (e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control)) != 0;
        ChoosePoint(-1);
        if (rubber) { drag = "erase"; Erase(start, start); }
        else if (space || props.IsMiddleButtonPressed || barrel || tool == Tool.Pan ||
            finger && !DrawWithTouch && tool is Tool.Ink or Tool.Highlighter or Tool.Eraser or Tool.Recognize) drag = "pan";
        else if (tool == Tool.Laser) { laser.Clear(); drag = "laser"; LaserSample(start); }
        else if (tool == Tool.Bucket) drag = "bucket";
        else if (tool == Tool.Lasso) { drag = "lasso"; stroke.Add(start); }
        else if (tool == Tool.Recognize)
        {
            drag = "ink"; usePressure = false; inkSpacing = 2 / Zoom;
            stroke.Add(start); forces.Add(1);
        }
        else if (tool == Tool.Select && StartPoint(finger ? 19 : pen ? 12 : 9))
        {
            if (e.ClickCount == 2 && !inserting) { Cancel(); RemovePoint(); e.Handled = true; return; }
        }
        else if (OnRadiusGrip(start, finger ? 14 : 8)) drag = "radius";
        else if (OnRotationGrip(start, finger ? 18 : 11))
        {
            pivot = SelectedBounds.Center;
            baseAngle = Selection?.Rotation ?? 0;
            turn = 0;
            turnMatrix = Matrix.Identity;
            drag = "rotate";
        }
        else if (Handle(start, finger ? 16 : 9) is string side && Selection is { } anchor)
        {
            source = anchor.Id;
            start = anchor.Port(side);
            drag = "extend";
        }
        else if (tool == Tool.Eraser)
        {
            drag = "erase"; Erase(start, start);
        }
        else if (tool is Tool.Ink or Tool.Line or Tool.Highlighter or Tool.Connect)
        {
            if (tool == Tool.Connect) { tool = Tool.Line; LineEndArrow = true; }
            if (tool == Tool.Line && hit is { Shape: not "ink" }) source = hit.Id;
            drag = "ink";
            inkSpacing = (Stabilize ? 4.5 : 1.0) / Zoom;
            usePressure = tool == Tool.Ink && PressureEnabled && e.Pointer.Type == PointerType.Pen && StrokeStyle is "solid" or "draw";
            stroke.Add(start);
            forces.Add(props.Pressure);
        }
        else if (tool != Tool.Select)
        {
            drag = "create";
            constrain = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            draft = Card.Create(new Rect(0, 0, 1, 1), tool == Tool.Frame ? FrameTitle : "", tool == Tool.Text ? "plain" : tool.ToString().ToLowerInvariant(), tool is Tool.Highlight or Tool.Marker ? Color ?? "1" : Color);
            if (StrokeStyle != "solid" && tool is not (Tool.Text or Tool.Link))
                draft = draft.Change(style: ext => ext["dash"] = StrokeStyle);
        }
        else if (hit != null)
        {
            if (add || !selected.Contains(hit.Id)) Select(hit, add);
            if (e.ClickCount == 2)
            {
                if (hit.Type == "file" && Activated != null) Activated(hit); else EditCard(hit);
            }
            else if (selected.Contains(hit.Id)) drag = ((Vector)(start - hit.Grip)).Length * Zoom < (finger ? 18 : 11) ? "size" : e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? "copy" : "move";
        }
        else if (Wire(start, finger ? 13 : 6) is { } edge)
        {
            selected.Clear();
            selected.Add(edge.Id);
            if (e.ClickCount == 2) Edit(edge.Label ?? "", new Rect(start, new Size(1, 1)), t => ChangeEdges(v => v["label"] = t));
        }
        else if (finger) drag = "pan";
        else
        {
            if (!add) selected.Clear();
            drag = "box";
        }
        if (drag == "move" && Selection is { IsFrame: true } frame)
        {
            movingFrame = frame.Id;
            foreach (var child in Visible(frame.VisualBox))
                if (Available(child) && child.Layer == frame.Layer && frame.Box.Contains(child.VisualBox.TransformToAABB(frame.MatrixFor(frame.Box).Invert())))
                    selected.Add(child.Id);
        }
        if (drag != null) dragPointer = e.Pointer;
        if (drag != null) { BeginMotion(); e.Pointer.Capture(this); }
        e.Handled = true;
        Updated();
    }
    readonly Cursor textCursor = new(StandardCursorType.Ibeam);
    readonly Cursor resizeCursor = new(StandardCursorType.BottomRightCorner);
    readonly Cursor connectionCursor = new(StandardCursorType.Cross);
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (NavigateContact(e) || dragPointer != null && dragPointer != e.Pointer) return;
        if (selectingText && editor is { } input && editingId != null && index.TryGetValue(editingId, out var editing))
        {
            input.SelectionStart = textAnchor;
            input.SelectionEnd = TextPosition(editing, World(e.GetPosition(this)));
            e.Handled = true; return;
        }
        if (drag == null)
        {
            var at = World(e.GetPosition(this));
            var nextCursor = OnRadiusGrip(at) ? resizeCursor : OnRotationGrip(at) ? connectionCursor : tool == Tool.Select && HitSelectedGrip(at, 11) != null ? resizeCursor : Handle(at) != null || tool is not (Tool.Select or Tool.Pan) ? connectionCursor : null;
            if (Cursor != nextCursor) Cursor = nextCursor;
            return;
        }
        var previous = last;
        last = World(e.GetPosition(this));
        if (drag == "laser") LaserSample(last);
        if (drag == "lasso" && ((Vector)(last - stroke[^1])).Length * Zoom >= 2) stroke.Add(last);
        if (drag == "rotate") UpdateTurn(e.KeyModifiers);
        if (drag == "erase")
        {
            foreach (var sample in e.GetIntermediatePoints(this))
            {
                var point = World(sample.Position);
                if (point == previous) continue;
                Erase(previous, point);
                previous = point;
            }
            if (previous != last) Erase(previous, last);
        }
        constrain = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (drag == "pan") { origin = e.GetPosition(this) - start * Zoom; }
        if (drag == "ink" && tool == Tool.Line)
        {
            last = LineEnd(last, e.KeyModifiers);
            if (stroke.Count == 1) stroke.Add(last); else stroke[1] = last;
        }
        else if (drag == "ink")
        {
            foreach (var sample in e.GetIntermediatePoints(this))
            {
                var point = World(sample.Position);
                if (((Vector)(point - stroke[^1])).Length * Zoom >= .75) { stroke.Add(point); forces.Add(sample.Properties.Pressure); }
            }
        }
        if (drag == "pan") InvalidateVisual(); else motion.InvalidateVisual();
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (EndContact(e.Pointer) || dragPointer != null && dragPointer != e.Pointer) return;
        if (selectingText) { selectingText = false; e.Pointer.Capture(null); e.Handled = true; return; }
        if (drag == null) { base.OnPointerReleased(e); return; }
        if (drag == "pan" && e.Pointer.Type == PointerType.Touch && tool == Tool.Select && ((Vector)(World(e.GetPosition(this)) - start)).Length * Zoom < 4 &&
            ((Vector)(e.GetPosition(this) - touchDown)).Length < 4) selected.Clear();
        if (drag == "erase") Erase(last, World(e.GetPosition(this)));
        last = World(e.GetPosition(this));
        switch (drag)
        {
            case "laser": LaserSample(last); break;
            case "bucket": PaintAt(last); break;
            case "lasso":
                stroke.Add(last);
                FinishLasso((e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control)) != 0);
                break;
            case "ink" when tool == Tool.Recognize:
                stroke.Add(last);
                Recognize();
                break;
            case "linePoint" or "point":
                var preview = PreviewKnots();
                if (inserting || preview[movingPoint + 1] != pendingKnots![movingPoint + 1])
                    SaveKnots(preview, movingPoint);
                pendingKnots = null;
                break;
            case "copy" when Delta() != default:
                Duplicate(Delta()); break;
            case "move" when Delta() != default && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && AttachMovedSymbol(last): break;
            case "radius" when Selection is { } rounded:
                int radius = PreviewRadius(rounded);
                if (radius != rounded.CornerRadius) SetStyle("radius", radius.ToString());
                break;
            case "rotate":
                UpdateTurn(e.KeyModifiers);
                Rotate(turn); break;
            case "move" when selected.Count > 1 && Delta() != default:
                MoveTogether(Delta()); break;
            case "size" or "move" when Delta() != default:
                board.Update(selected, c => c.Change(Preview(c))); break;
            case "create":
                constrain = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                var b0 = CreationBox(true);
                b0 = new Rect(b0.Position, new Size(Math.Max(1, b0.Width), Math.Max(1, b0.Height)));
                if (tool == Tool.Marker)
                {
                    int next = number ?? board.Cards.Where(c => c.Shape == "marker").Select(c => int.TryParse(c.Text, out var n) && n < 100000 ? n : 0).DefaultIfEmpty().Max() + 1;
                    number = next + 1;
                    Insert(Card.Create(new Rect(start - new Point(20, 20), new Size(40, 40)), next.ToString(), "marker", Color ?? "1"));
                    break;
                }
                var card = draft!.Change(b0);
                bool edit = tool is Tool.Text or Tool.Link or Tool.Sticky;
                tool = Tool.Select;
                Insert(card);
                if (edit) EditCard(card);
                break;
            case "box":
                if (((Vector)(last - start)).Length * Zoom < 3) break;
                var area = new Rect(start, last).Normalize();
                HashSet<string>? groups = null;
                var hitCards = Visible(area);
                for (int i = 0; i < hitCards.Count; i++)
                {
                    var c = hitCards[i];
                    if (Available(c) && area.Intersects(c.VisualBox))
                    {
                        selected.Add(c.Id);
                        if (c.Group != null) (groups ??= []).Add(c.Group);
                    }
                }
                if (groups != null)
                {
                    var allCards = board.Cards;
                    for (int i = 0; i < allCards.Count; i++)
                    {
                        var c = allCards[i];
                        if (c.Group != null && groups.Contains(c.Group) && Available(c)) selected.Add(c.Id);
                    }
                }
                SelectionChanged();
                break;
            case "wire" or "extend" when Hit(last) is Card target && source != target.Id && index.TryGetValue(source!, out var from):
                board.Connect(from.Id, target.Id, from.SideAt(start), target.SideAt(last));
                tool = Tool.Select;
                break;
            case "extend" when index.TryGetValue(source!, out var parent):
                Extend(parent, parent.SideAt(start), last);
                break;
            case "erase":
                if (erased.Count > 0) board.Delete(erased);
                break;
            case "ink":
                if (tool == Tool.Line)
                {
                    if (source != null && index.TryGetValue(source, out var originCard) && LineTarget(last) is { } destination)
                    {
                        Join(originCard, destination);
                        break;
                    }
                    last = LineEnd(last, e.KeyModifiers);
                    if (ChooseDestination != null && source != null && index.TryGetValue(source, out var parentCard) &&
                        Hit(last) == null && ((Vector)(last - start)).Length * Zoom >= 8)
                    {
                        Extend(parentCard, parentCard.SideAt(parentCard.Box.Deflate(10 / Zoom).Contains(parentCard.Local(start)) ? last : start), last, true);
                        break;
                    }
                    if (last == start) last = start + new Point(140, 0);
                    stroke.Clear(); stroke.Add(start); stroke.Add(last);
                }
                if (tool != Tool.Line)
                    foreach (var sample in e.GetIntermediatePoints(this))
                    {
                        var point = World(sample.Position);
                        if (((Vector)(point - stroke[^1])).Length * Zoom < .75) continue;
                        stroke.Add(point);
                        forces.Add(sample.Properties.Pressure > 0 ? sample.Properties.Pressure : forces[^1]);
                    }
                if (last != stroke[^1]) { stroke.Add(last); forces.Add(forces[^1]); }
                var b = new Rect(new Point(Math.Floor(stroke.Min(p => p.X)) - 1, Math.Floor(stroke.Min(p => p.Y)) - 1),
                    new Point(Math.Ceiling(stroke.Max(p => p.X)) + 1, Math.Ceiling(stroke.Max(p => p.Y)) + 1));
                var points = new JsonArray();
                foreach (var p in stroke) points.Add(new JsonArray(Math.Round((p.X - b.X) / b.Width, 10), Math.Round((p.Y - b.Y) / b.Height, 10)));
                Insert(Card.Create(b, "", "ink", DrawingColor).Change(style: ext =>
                {
                    ext["points"] = points;
                    ext["weight"] = DrawingWidth;
                    if (tool == Tool.Highlighter) ext["instrument"] = "highlighter";
                    if (tool == Tool.Line)
                    {
                        ext["instrument"] = "line";
                        if (LineStart) ext["fromEnd"] = "arrow";
                        if (LineEndArrow) ext["toEnd"] = "arrow";
                    }
                    if (DrawingStyle != "solid") ext["dash"] = DrawingStyle;
                    ext["inkSpacing"] = inkSpacing;
                    if (usePressure && stroke.Count > 1)
                        ext["pressure"] = new JsonArray(forces.Select(value => (JsonNode?)JsonValue.Create(Math.Round(value, 3))).ToArray());
                }));
                if (tool == Tool.Line) tool = Tool.Select;
                break;
        }
        Cancel();
        e.Pointer.Capture(null);
    }
    void Cancel()
    {
        if (movingFrame != null) { selected.Clear(); selected.Add(movingFrame); movingFrame = null; }
        if (pendingKnots != null && inserting) ChoosePoint(-1);
        pendingKnots = null;
        drag = source = null;
        incidentEdgeIndices.Clear(); draft = null; dragPointer = null;
        stroke.Clear(); forces.Clear(); erased.Clear(); trail.Clear();
        Updated();
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (EndContact(e.Pointer) || dragPointer != null && dragPointer != e.Pointer) return;
        selectingText = false;
        if (drag != null) Cancel();
    }

    void ChangeEdges(Action<JsonObject> change)
    {
        var current = board.Edges;
        var next = new Edge[current.Length];
        for (int i = 0; i < current.Length; i++)
        {
            var e = current[i];
            next[i] = selected.Contains(e.Id) ? e.Change(change) : e;
        }
        board.Commit(board.Cards.ToArray(), next);
    }
    public void SetColor(string color)
    {
        Color = color;
        if (selected.Any(index.ContainsKey)) board.Update(selected, c => c.Change(color: color));
        else if (selected.Count > 0) ChangeEdges(e => e["color"] = color);
    }
    public void ToggleArrow()
    {
        if (selected.Any(id => !index.ContainsKey(id)))
            ChangeEdges(e => e["toEnd"] = (string?)e["toEnd"] == "none" ? "arrow" : "none");
    }
    public void Group(bool group)
    {
        if (group && !CanGroup || !group && !CanUngroup) return;
        if (selected.Count == 0 || selected.Any(id => index.TryGetValue(id, out var c) && c.UnsupportedStyle)) return;
        var key = Guid.NewGuid().ToString("N");
        board.Update(selected, c => c.Change(style: ext => { if (group) ext["group"] = key; else ext.Remove("group"); }));
    }
    public void Layer(bool front)
    {
        if (selected.Count > 0) board.Commit(board.Cards.OrderBy(c => selected.Contains(c.Id) == front).ToArray(), board.Edges);
    }
    public void ArrangeCards(bool grid)
    {
        var cards = board.Cards.Where(c => selected.Contains(c.Id)).ToList();
        if (cards.Count < 2) return;
        double x = cards.Min(c => c.Box.X), y = cards.Min(c => c.Box.Y);
        double w = cards.Max(c => c.Box.Width) + 60, h = cards.Max(c => c.Box.Height) + 60;
        int i = 0, cols = (int)Math.Ceiling(Math.Sqrt(cards.Count));
        board.Update(selected, c =>
        {
            int n = i++;
            return c.Change(new Rect(grid ? new Point(x + n % cols * w, y + n / cols * h) : new Point(x, c.Box.Y), c.Box.Size));
        });
    }
    public void Delete() { if (selected.Count > 0) board.Delete(selected); }
    protected override void OnKeyUp(KeyEventArgs e) { if (e.Key == Key.Space) space = false; }
    protected override void OnLostFocus(FocusChangedEventArgs e) { space = false; base.OnLostFocus(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (editor != null) return;
        if (drag != null && e.Key != Key.Escape) return;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        int step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        switch (e.Key)
        {
            case Key.C when e.KeyModifiers == KeyModifiers.Alt: CopyStyle(); break;
            case Key.V when e.KeyModifiers == KeyModifiers.Alt: PasteStyle(); break;
            case Key.Space: space = true; break;
            case Key.Escape when SelectedPoint >= 0:
                ChoosePoint(-1); Cancel(); break;
            case Key.Delete or Key.Back when SelectedPoint >= 0: RemovePoint(); break;
            case Key.Insert when StyleTarget?.IsLine == true: AddPoint(); break;
            case Key.Escape: Tool = Tool.Select; selected.Clear(); break;
            case Key.A when ctrl: selected.UnionWith(index.Values.Where(Available).Select(c => c.Id)); break;
            case Key.Z when ctrl && step == 1: board.Undo(); break;
            case Key.Z or Key.Y when ctrl: board.Redo(); break;
            case Key.D when ctrl: Duplicate(); break;
            case Key.G when ctrl: Group(step == 1); break;
            case Key.Delete or Key.Back: Delete(); break;
            case Key.F2 or Key.Enter when SelectedWire is { } wire && index.TryGetValue(wire.FromNode, out var a) && index.TryGetValue(wire.ToNode, out var b):
                var route = Scene.Route(wire, a.Box, b.Box, a, b);
                Edit(WireLabel, new Rect((route[0] + route[^1]) / 2, new Size(1, 1)), LabelWire); break;
            case Key.F2 or Key.Enter when selected.Count == 1 && index.TryGetValue(selected.First(), out var c): EditCard(c); break;
            case Key.Left: Nudge(new(-step, 0)); break;
            case Key.Right: Nudge(new(step, 0)); break;
            case Key.Up: Nudge(new(0, -step)); break;
            case Key.Down: Nudge(new(0, step)); break;
            case Key.D0: Fit(); break;
            case Key.V when !ctrl: Tool = Tool.Select; break;
            case Key.T when !ctrl: Tool = Tool.Text; break;
            case Key.R when !ctrl: Tool = Tool.Rectangle; break;
            case Key.O when !ctrl: Tool = Tool.Ellipse; break;
            case Key.D when !ctrl: Tool = Tool.Diamond; break;
            case Key.N when !ctrl: Tool = Tool.Sticky; break;
            case Key.H when !ctrl: Tool = Tool.Pan; break;
            case Key.M when !ctrl: Tool = Tool.Marker; break;
            case Key.B when !ctrl: Tool = Tool.Highlight; break;
            case Key.E when !ctrl: Tool = Tool.Eraser; break;
            case Key.J when !ctrl: LineStart = LineEndArrow = false; Tool = Tool.Line; break;
            case Key.G when !ctrl: Tool = Tool.Frame; break;
            case Key.Y when !ctrl: Tool = Tool.Highlighter; break;
            case Key.Q when !ctrl: Tool = Tool.Lasso; break;
            case Key.K when !ctrl: Tool = Tool.Bucket; break;
            case Key.U when !ctrl: Tool = Tool.Laser; break;
            case Key.S when e.KeyModifiers == KeyModifiers.None: Tool = Tool.Recognize; break;
            case Key.P when !ctrl: Tool = Tool.Ink; break;
            case Key.C when !ctrl: LineEndArrow = true; LineStart = false; Tool = Tool.Line; break;
            default: return;
        }
        e.Handled = true;
        Updated();
    }
}
