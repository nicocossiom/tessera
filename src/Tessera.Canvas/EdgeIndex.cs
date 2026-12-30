using Avalonia;
using Avalonia.Media;
using System.Runtime.InteropServices;

namespace Tessera.Canvas;

public sealed partial class BoardView
{
    sealed class EdgeRenderCache
    {
        public Rect CachedFromBox;
        public Rect CachedToBox;
        public Point[]? CachedRoute;
        public Point[]? CachedToArrow;
        public Point[]? CachedFromArrow;
        public Point[]? CachedBridged;
        public int CachedBridgedEdgeVersion = -1;
        public int CachedBridgedHiddenVersion = -1;
        public StreamGeometry? CachedPolyline;
        public Point[]? CachedPolylineSource;
    }

    struct EdgeRecord
    {
        public Edge Edge;
        public Card? FromCard;
        public Card? ToCard;
        public Rect Bounds;
        public EdgeRenderCache? Cache;
        public bool Indexed;
    }

    EdgeRecord[] edgeRecords = [];
    readonly Dictionary<long, List<int>> edgeTiles = [];
    readonly Stack<List<int>> edgeTilePool = [];
    readonly List<int> largeEdges = [];
    // Compact CSR adjacency: nodeId -> dense index k, incident edges are nodeEdgeList[nodeEdgeOffsets[k] .. nodeEdgeOffsets[k + 1]].
    readonly Dictionary<string, int> nodeEdgeIndex = [];
    int[] nodeEdgeOffsets = [];
    int[] nodeEdgeList = [];
    readonly Dictionary<string, int> edgeById = [];
    bool edgeByIdValid;
    readonly List<int> edgeCandidates = [];
    int[] edgeSeen = [];
    int edgeQueryStamp;
    int edgeVersion;
    int hiddenVersion;

    void EnsureEdgeById()
    {
        if (edgeByIdValid) return;
        edgeByIdValid = true;
        edgeById.Clear();
        int count = edgeRecords.Length;
        if (count == 0) return;
        edgeById.EnsureCapacity(count);
        for (int i = 0; i < count; i++) edgeById[edgeRecords[i].Edge.Id] = i;
    }

    List<int> RentEdgeTileList() => edgeTilePool.Count > 0 ? edgeTilePool.Pop() : [];
    void ClearEdgeTiles()
    {
        foreach (var list in edgeTiles.Values)
        {
            list.Clear();
            if (edgeTilePool.Count < 4096) edgeTilePool.Push(list);
        }
        edgeTiles.Clear();
        largeEdges.Clear();
    }

    readonly List<int> incidentEdgeIndices = [];
    readonly HashSet<int> movingEdgeIndices = [];

    // Incremental tile-range cache for edge viewport queries during pan/zoom.
    int cachedEdgeTileVersion = -1;
    int cachedEdgeX0, cachedEdgeX1, cachedEdgeY0, cachedEdgeY1;
    readonly List<int> cachedEdgeTileCandidates = [];

    // Cached overview edge batch by color for low-zoom pan/zoom.
    int overviewEdgeVersion = -1;
    bool overviewEdgeDark;
    readonly List<(Pen Pen, StreamGeometry Geometry)> overviewEdgeBatches = [];

    readonly Dictionary<string, Pen> edgePens = [];
    readonly Dictionary<(IBrush Brush, double Width, string Stroke), Pen> edgeStyledPens = [];
    Pen EdgePen(string color)
    {
        if (edgePens.TryGetValue(color, out var pen)) return pen;
        if (edgePens.Count >= 128) edgePens.Clear();
        return edgePens[color] = new Pen(Brush(color), 2);
    }
    Pen EdgeStyledPen(IBrush brush, double width, string stroke)
    {
        var key = (brush, width, stroke);
        if (edgeStyledPens.TryGetValue(key, out var pen)) return pen;
        if (edgeStyledPens.Count >= 256) edgeStyledPens.Clear();
        return edgeStyledPens[key] = StrokeStyles.Pen(brush, width, stroke);
    }

    void RefreshEdgeGeometryOnly()
    {
        ClearEdgeTiles();
        overviewEdgeVersion = -1;
        cachedEdgeTileVersion = -1;
        edgeVersion++;

        int count = edgeRecords.Length;
        bool useSpatial = count >= 128;
        for (int i = 0; i < count; i++)
        {
            ref var rec = ref edgeRecords[i];
            rec.Cache = null;
            var edge = rec.Edge;
            if (index.TryGetValue(edge.FromNode, out var a) && index.TryGetValue(edge.ToNode, out var b))
            {
                rec.FromCard = a;
                rec.ToCard = b;
                rec.Bounds = ComputeEdgeBounds(edge, a.VisualBox, b.VisualBox);
                if (useSpatial)
                {
                    AddEdgeTile(i, rec.Bounds);
                    rec.Indexed = true;
                }
                else rec.Indexed = false;
            }
            else
            {
                rec.FromCard = null;
                rec.ToCard = null;
                rec.Indexed = false;
            }
        }
    }

    void RebuildEdgeIndex(Edge[] edges)
    {
        ClearEdgeTiles();
        nodeEdgeIndex.Clear();
        edgeById.Clear();
        edgeByIdValid = false;
        overviewEdgeVersion = -1;
        cachedEdgeTileVersion = -1;
        edgeVersion++;

        int count = edges.Length;
        if (count == 0)
        {
            edgeRecords = [];
            nodeEdgeOffsets = [];
            nodeEdgeList = [];
            return;
        }

        if (edgeRecords.Length != count) edgeRecords = new EdgeRecord[count];
        else Array.Clear(edgeRecords);

        // Pass 1: assign dense node IDs and count incident edges per node.
        int uniqueNodes = 0;
        int totalIncidence = 0;
        int[] counts = System.Buffers.ArrayPool<int>.Shared.Rent(Math.Max(16, Math.Min(count * 2, index.Count + 16)));
        try
        {
            int GetOrAddNode(string nodeId)
            {
                ref int slot = ref CollectionsMarshal.GetValueRefOrAddDefault(nodeEdgeIndex, nodeId, out bool exists);
                if (!exists)
                {
                    slot = uniqueNodes++;
                    if (uniqueNodes > counts.Length)
                    {
                        var grown = System.Buffers.ArrayPool<int>.Shared.Rent(counts.Length * 2);
                        Array.Copy(counts, grown, counts.Length);
                        System.Buffers.ArrayPool<int>.Shared.Return(counts);
                        counts = grown;
                    }
                    counts[slot] = 0;
                }
                return slot;
            }

            bool useSpatial = count >= 128;
            for (int i = 0; i < count; i++)
            {
                var e = edges[i];
                int fi = GetOrAddNode(e.FromNode);
                counts[fi]++;
                totalIncidence++;
                if (e.ToNode != e.FromNode)
                {
                    int ti = GetOrAddNode(e.ToNode);
                    counts[ti]++;
                    totalIncidence++;
                }

                ref var rec = ref edgeRecords[i];
                rec.Edge = e;
                if (index.TryGetValue(e.FromNode, out var a) && index.TryGetValue(e.ToNode, out var b))
                {
                    rec.FromCard = a;
                    rec.ToCard = b;
                    rec.Bounds = ComputeEdgeBounds(e, a.VisualBox, b.VisualBox);
                    if (useSpatial)
                    {
                        AddEdgeTile(i, rec.Bounds);
                        rec.Indexed = true;
                    }
                }
            }

            // Pass 2: prefix sum into CSR offsets, reuse counts[] as write cursor.
            if (nodeEdgeOffsets.Length < uniqueNodes + 1) nodeEdgeOffsets = new int[uniqueNodes + 1];
            int offset = 0;
            for (int k = 0; k < uniqueNodes; k++)
            {
                nodeEdgeOffsets[k] = offset;
                int deg = counts[k];
                counts[k] = offset;
                offset += deg;
            }
            nodeEdgeOffsets[uniqueNodes] = offset;

            if (nodeEdgeList.Length < totalIncidence) nodeEdgeList = new int[totalIncidence];
            for (int i = 0; i < count; i++)
            {
                var e = edges[i];
                int fi = nodeEdgeIndex[e.FromNode];
                nodeEdgeList[counts[fi]++] = i;
                if (e.ToNode != e.FromNode)
                {
                    int ti = nodeEdgeIndex[e.ToNode];
                    nodeEdgeList[counts[ti]++] = i;
                }
            }
        }
        finally
        {
            System.Buffers.ArrayPool<int>.Shared.Return(counts);
        }
    }

    void UpdateEdgesForChangedCards(IReadOnlyList<Card> current, List<int> changedCardIndices)
    {
        if (edgeRecords.Length == 0 || changedCardIndices.Count == 0) return;
        bool useSpatial = edgeRecords.Length >= 128;
        int stamp = NextEdgeStamp();
        bool anyChanged = false;

        for (int k = 0; k < changedCardIndices.Count; k++)
        {
            var card = current[changedCardIndices[k]];
            if (!nodeEdgeIndex.TryGetValue(card.Id, out int nodeSlot)) continue;
            int start = nodeEdgeOffsets[nodeSlot];
            int end = nodeEdgeOffsets[nodeSlot + 1];
            for (int j = start; j < end; j++)
            {
                int ei = nodeEdgeList[j];
                if (edgeSeen[ei] == stamp) continue;
                edgeSeen[ei] = stamp;

                ref var rec = ref edgeRecords[ei];
                var edge = rec.Edge;
                var oldBounds = rec.Bounds;
                bool wasIndexed = rec.Indexed;
                if (index.TryGetValue(edge.FromNode, out var a) && index.TryGetValue(edge.ToNode, out var b))
                {
                    rec.FromCard = a;
                    rec.ToCard = b;
                    rec.Bounds = ComputeEdgeBounds(edge, a.VisualBox, b.VisualBox);
                    rec.Cache = null;
                    if (useSpatial)
                    {
                        if (wasIndexed) UpdateEdgeTile(ei, oldBounds, rec.Bounds);
                        else { AddEdgeTile(ei, rec.Bounds); rec.Indexed = true; }
                    }
                    anyChanged = true;
                }
            }
        }
        if (anyChanged)
        {
            overviewEdgeVersion = -1;
            cachedEdgeTileVersion = -1;
            edgeVersion++;
        }
    }

    static Rect ComputeEdgeBounds(Edge edge, Rect a, Rect b)
    {
        var bounds = a.Union(b);
        var controls = edge.Controls;
        if (controls.Length > 0)
        {
            for (int i = 0; i < controls.Length; i++)
                bounds = bounds.Union(new Rect(controls[i], new Size(1, 1)));
        }
        else if (edge.Mode == "curve")
        {
            bounds = bounds.Inflate(60);
        }
        return bounds;
    }

    int NextEdgeStamp()
    {
        if (edgeSeen.Length < edgeRecords.Length) edgeSeen = new int[edgeRecords.Length];
        if (++edgeQueryStamp == int.MaxValue)
        {
            Array.Clear(edgeSeen);
            edgeQueryStamp = 1;
        }
        return edgeQueryStamp;
    }

    void AddEdgeTile(int edgeIndex, Rect r)
    {
        if (IsLarge(r)) { largeEdges.Add(edgeIndex); return; }
        int x0 = Tile(r.Left), x1 = Tile(r.Right), y0 = Tile(r.Top), y1 = Tile(r.Bottom);
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            {
                ref var list = ref CollectionsMarshal.GetValueRefOrAddDefault(edgeTiles, TileKey(x, y), out _);
                (list ??= RentEdgeTileList()).Add(edgeIndex);
            }
    }

    void RemoveEdgeTile(int edgeIndex, Rect r)
    {
        if (IsLarge(r)) { RemoveIndex(largeEdges, edgeIndex); return; }
        int x0 = Tile(r.Left), x1 = Tile(r.Right), y0 = Tile(r.Top), y1 = Tile(r.Bottom);
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                if (edgeTiles.TryGetValue(TileKey(x, y), out var list))
                {
                    RemoveIndex(list, edgeIndex);
                    if (list.Count == 0)
                    {
                        edgeTiles.Remove(TileKey(x, y));
                        if (edgeTilePool.Count < 4096) edgeTilePool.Push(list);
                    }
                }
    }

    void UpdateEdgeTile(int edgeIndex, Rect oldBox, Rect newBox)
    {
        bool oldLarge = IsLarge(oldBox), newLarge = IsLarge(newBox);
        if (oldLarge && newLarge) return;
        if (!oldLarge && !newLarge)
        {
            int ox0 = Tile(oldBox.Left), ox1 = Tile(oldBox.Right), oy0 = Tile(oldBox.Top), oy1 = Tile(oldBox.Bottom);
            int nx0 = Tile(newBox.Left), nx1 = Tile(newBox.Right), ny0 = Tile(newBox.Top), ny1 = Tile(newBox.Bottom);
            if (ox0 == nx0 && ox1 == nx1 && oy0 == ny0 && oy1 == ny1) return;
        }
        RemoveEdgeTile(edgeIndex, oldBox);
        AddEdgeTile(edgeIndex, newBox);
    }

    void BeginMotionIndexed()
    {
        incidentEdgeIndices.Clear();
        movingEdgeIndices.Clear();
        if (edgeRecords.Length == 0) return;

        if (Moving)
        {
            foreach (var id in selected)
            {
                if (!nodeEdgeIndex.TryGetValue(id, out int nodeSlot)) continue;
                int start = nodeEdgeOffsets[nodeSlot];
                int end = nodeEdgeOffsets[nodeSlot + 1];
                for (int i = start; i < end; i++)
                {
                    int ei = nodeEdgeList[i];
                    if (movingEdgeIndices.Add(ei)) incidentEdgeIndices.Add(ei);
                }
            }
        }
        else if (drag == "point")
        {
            EnsureEdgeById();
            foreach (var id in selected)
            {
                if (edgeById.TryGetValue(id, out int ei) && movingEdgeIndices.Add(ei))
                    incidentEdgeIndices.Add(ei);
            }
        }
    }

    // Rasterize only exceptionally dense crossing geometry, at device resolution.
    // Wait for a second frame at the same scale so zoom gestures stay vector-only.
    Avalonia.Media.Imaging.RenderTargetBitmap? crossingImage;
    Rect crossingArea;
    (int Edges, int Layers, double Zoom, double Dpi, string Paper) crossingKey;
    int visibleJumpVertices;

    void ClearCrossingImage()
    {
        crossingImage?.Dispose();
        crossingImage = null;
        visibleJumpVertices = 0;
    }

    void DrawSceneEdges(DrawingContext dc, Rect view, bool dark, bool transient, double zoom, bool overview)
    {
        if (transient || overview)
        {
            DrawEdgesFast(dc, view, dark, transient, zoom, overview);
            return;
        }
        var dpi = (VisualRoot as Avalonia.Controls.TopLevel)?.RenderScaling ?? 1;
        var key = (edgeVersion, hiddenVersion, zoom, dpi, Paper);
        if (crossingKey != key)
        {
            ClearCrossingImage();
            crossingKey = key;
        }
        if (selected.Count > 0 || erased.Count > 0 || Moving || drag == "point")
        {
            DrawEdgesFast(dc, view, dark, false, zoom);
            return;
        }
        if (crossingImage != null && crossingArea.Contains(view))
        {
            dc.DrawImage(crossingImage, crossingArea);
            return;
        }
        var scale = zoom * dpi;
        var area = view.Inflate(192 / scale);
        var width = (int)Math.Ceiling(area.Width * scale);
        var height = (int)Math.Ceiling(area.Height * scale);
        if ((long)width * height > 3_145_728)
        {
            area = view.Inflate(96 / scale);
            width = (int)Math.Ceiling(area.Width * scale);
            height = (int)Math.Ceiling(area.Height * scale);
        }
        bool cache = visibleJumpVertices >= 8192 && width > 0 && height > 0 && (long)width * height <= 3_145_728;
        ClearCrossingImage();
        if (!cache)
        {
            DrawEdgesFast(dc, view, dark, false, zoom);
            return;
        }
        crossingArea = new Rect(area.X, area.Y, width / scale, height / scale);
        crossingImage = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(width, height));
        using (var buffer = crossingImage.CreateDrawingContext())
        using (buffer.PushTransform(Matrix.CreateTranslation(-area.X, -area.Y) * Matrix.CreateScale(scale, scale)))
            DrawEdgesFast(buffer, crossingArea, dark, false, zoom);
        dc.DrawImage(crossingImage, crossingArea);
    }

    void DrawEdgesFast(DrawingContext dc, Rect view, bool dark, bool transient, double zoom, bool isOverview = false)
    {
        if (edgeRecords.Length == 0) return;

        if (transient)
        {
            if (incidentEdgeIndices.Count == 0) return;
            for (int i = 0; i < incidentEdgeIndices.Count; i++)
                DrawSingleEdge(dc, ref edgeRecords[incidentEdgeIndices[i]], view, dark, transient: true, zoom, isOverview);
            return;
        }

        bool hasMoving = !isOverview && (Moving || drag == "point") && movingEdgeIndices.Count > 0;

        // Overview LOD batch: at very low zoom with no hidden layers, selected edges, or moving edges,
        // cache one StreamGeometry per color so panning thousands of edges is a handful of draw calls.
        if ((isOverview || (erased.Count == 0 && selected.Count == 0)) && zoom < 0.14 && !hasMoving && hidden.Count == 0 && edgeRecords.Length >= 256)
        {
            DrawOverviewEdgesBatched(dc, dark, zoom);
            return;
        }

        if (!CollectEdges(view))
        {
            for (int i = 0; i < edgeRecords.Length; i++)
            {
                if (hasMoving && movingEdgeIndices.Contains(i)) continue;
                DrawSingleEdge(dc, ref edgeRecords[i], view, dark, transient: false, zoom, isOverview);
            }
            return;
        }

        for (int i = 0; i < edgeCandidates.Count; i++)
        {
            int ei = edgeCandidates[i];
            if (hasMoving && movingEdgeIndices.Contains(ei)) continue;
            DrawSingleEdge(dc, ref edgeRecords[ei], view, dark, transient: false, zoom, isOverview);
        }
    }

    // Shared by rendering, wire hit testing, and swept eraser. False means scan the small or fully visible set.
    bool CollectEdges(Rect view)
    {
        if (edgeRecords.Length < 128) return false;
        int x0 = Tile(view.Left), x1 = Tile(view.Right), y0 = Tile(view.Top), y1 = Tile(view.Bottom);
        long tileSpan = (long)(x1 - x0 + 1) * (y1 - y0 + 1);
        if (tileSpan > Math.Max(64, edgeTiles.Count / 2)) return false;

        edgeCandidates.Clear();
        if (cachedEdgeTileVersion == edgeVersion && cachedEdgeX0 == x0 && cachedEdgeX1 == x1 && cachedEdgeY0 == y0 && cachedEdgeY1 == y1)
        {
            for (int k = 0; k < cachedEdgeTileCandidates.Count; k++)
            {
                int ei = cachedEdgeTileCandidates[k];
                if (view.Intersects(edgeRecords[ei].Bounds)) edgeCandidates.Add(ei);
            }
            return true;
        }

        int stamp = NextEdgeStamp();
        bool cacheTiles = tileSpan >= 4;
        var target = cacheTiles ? cachedEdgeTileCandidates : edgeCandidates;
        if (cacheTiles) target.Clear();

        for (int i = 0; i < largeEdges.Count; i++)
        {
            int ei = largeEdges[i];
            if (edgeSeen[ei] == stamp) continue;
            edgeSeen[ei] = stamp;
            if (cacheTiles || view.Intersects(edgeRecords[ei].Bounds)) target.Add(ei);
        }
        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                if (!edgeTiles.TryGetValue(TileKey(x, y), out var list)) continue;
                for (int k = 0; k < list.Count; k++)
                {
                    int ei = list[k];
                    if (edgeSeen[ei] == stamp) continue;
                    edgeSeen[ei] = stamp;
                    if (cacheTiles || view.Intersects(edgeRecords[ei].Bounds)) target.Add(ei);
                }
            }
        }
        if (target.Count > 1) target.Sort();

        if (cacheTiles)
        {
            cachedEdgeTileVersion = edgeVersion;
            cachedEdgeX0 = x0; cachedEdgeX1 = x1; cachedEdgeY0 = y0; cachedEdgeY1 = y1;
            for (int k = 0; k < cachedEdgeTileCandidates.Count; k++)
            {
                int ei = cachedEdgeTileCandidates[k];
                if (view.Intersects(edgeRecords[ei].Bounds)) edgeCandidates.Add(ei);
            }
        }

        return true;
    }

    void DrawOverviewEdgesBatched(DrawingContext dc, bool dark, double zoom)
    {
        if (overviewEdgeVersion != edgeVersion || overviewEdgeDark != dark)
        {
            overviewEdgeVersion = edgeVersion;
            overviewEdgeDark = dark;
            overviewEdgeBatches.Clear();

            var byColor = new Dictionary<string, List<(Point A, Point B)>>();
            for (int i = 0; i < edgeRecords.Length; i++)
            {
                ref var rec = ref edgeRecords[i];
                var a = rec.FromCard;
                var b = rec.ToCard;
                if (a == null || b == null) continue;
                var edge = rec.Edge;
                var color = VisibleInk(dark ? edge.DarkColor : edge.LightColor, Paper, false);
                ref var list = ref CollectionsMarshal.GetValueRefOrAddDefault(byColor, color, out _);
                list ??= [];
                if (!edge.HasRouteKey)
                {
                    var (p, q) = Scene.StraightEndpoints(edge, a.Box, b.Box, a, b);
                    list.Add((p, q));
                }
                else
                {
                    var p = EnsureStaticRoute(ref rec, a.Box, b.Box);
                    for (int j = 1; j < p.Length; j++) list.Add((p[j - 1], p[j]));
                }
            }

            foreach (var (color, segments) in byColor)
            {
                var geom = new StreamGeometry();
                using (var ctx = geom.Open())
                {
                    for (int i = 0; i < segments.Count; i++)
                    {
                        ctx.BeginFigure(segments[i].A, false);
                        ctx.LineTo(segments[i].B);
                        ctx.EndFigure(false);
                    }
                }
                overviewEdgeBatches.Add((EdgePen(color), geom));
            }
        }

        using var opts = zoom < 0.09 ? dc.PushRenderOptions(new RenderOptions { EdgeMode = EdgeMode.Aliased }) : default;
        for (int i = 0; i < overviewEdgeBatches.Count; i++)
        {
            var (pen, geom) = overviewEdgeBatches[i];
            dc.DrawGeometry(null, pen, geom);
        }
    }

    void DrawSingleEdge(DrawingContext dc, ref EdgeRecord rec, Rect view, bool dark, bool transient, double zoom, bool isOverview)
    {
        var a = rec.FromCard;
        var b = rec.ToCard;
        if (a == null || b == null) return;
        if (hidden.Count > 0 && (hidden.Contains(a.Layer) || hidden.Contains(b.Layer))) return;

        var edge = rec.Edge;
        Rect r = transient ? Preview(a) : a.Box;
        Rect s = transient ? Preview(b) : b.Box;
        if (!transient && !view.Intersects(rec.Bounds) && !edge.HasRouteKey) return;
        if (transient && !view.Intersects(r.Union(s)) && !edge.HasRouteKey) return;

        using var fade = !isOverview && erased.Count > 0 && (erased.Contains(edge.Id) || erased.Contains(a.Id) || erased.Contains(b.Id))
            ? dc.PushOpacity(.24) : default;
        bool isSelected = !isOverview && selected.Count > 0 && selected.Contains(edge.Id);
        Point[] p;
        Point[]? toArrow = null;
        Point[]? fromArrow = null;

        if (isSelected && drag == "point")
        {
            var knots = PreviewKnots();
            p = Scene.Routed(knots[0], knots[^1], EditMode, knots[1..^1]);
            if (edge.HasToArrow) toArrow = Scene.Arrow(p[^2], p[^1]);
            if (edge.HasFromArrow) fromArrow = Scene.Arrow(p[1], p[0]);
        }
        else if (transient)
        {
            var controlPoints = edge.Controls;
            if (drag == "move" && controlPoints.Length > 0 && selected.Contains(a.Id) && selected.Contains(b.Id))
                controlPoints = controlPoints.Select(pt => pt + Delta()).ToArray();
            if (drag == "rotate" && controlPoints.Length > 0 && selected.Contains(a.Id) && selected.Contains(b.Id))
                controlPoints = controlPoints.Select(pt => turnMatrix.Transform(pt)).ToArray();
            p = Scene.Route(edge, r, s, a, b, controlPoints, RotationDelta(a), RotationDelta(b));
            if (edge.HasToArrow) toArrow = Scene.Arrow(p[^2], p[^1]);
            if (edge.HasFromArrow) fromArrow = Scene.Arrow(p[1], p[0]);
        }
        else
        {
            p = EnsureStaticRoute(ref rec, r, s);
            if (zoom >= 0.25 && rec.Cache is { } cache)
            {
                toArrow = cache.CachedToArrow;
                fromArrow = cache.CachedFromArrow;
            }
        }

        var plain = isSelected ? accent : EdgePen(VisibleInk(dark ? edge.DarkColor : edge.LightColor, Paper, false));
        var pen = edge.Weight == 2 && edge.StrokeStyle == "solid" ? plain : EdgeStyledPen(plain.Brush!, isSelected ? plain.Thickness : edge.Weight, edge.StrokeStyle);
        var styled = edge.RenderStyle;
        var originalRoute = p;
        if (edge.Jumps)
        {
            if (!transient && !(isSelected && drag == "point"))
            {
                var cache = rec.Cache ??= new EdgeRenderCache();
                if (cache.CachedBridged == null || cache.CachedBridgedEdgeVersion != edgeVersion || cache.CachedBridgedHiddenVersion != hiddenVersion)
                {
                    cache.CachedBridged = board.Bridges(styled!, p, hidden);
                    cache.CachedBridgedEdgeVersion = edgeVersion;
                    cache.CachedBridgedHiddenVersion = hiddenVersion;
                }
                p = cache.CachedBridged;
                if (!isOverview && selected.Count == 0 && erased.Count == 0)
                    visibleJumpVertices += p.Length - originalRoute.Length;
            }
            else p = board.Bridges(styled!, p, hidden);
        }
        if (p.Length == 2) dc.DrawLine(pen, p[0], p[1]);
        else if (edge.Jumps || edge.StrokeStyle is "dashed" or "dotted")
        {
            StreamGeometry geom;
            if (!transient && !(isSelected && drag == "point"))
            {
                var cache = rec.Cache ??= new EdgeRenderCache();
                if (cache.CachedPolyline == null || !ReferenceEquals(cache.CachedPolylineSource, p))
                {
                    cache.CachedPolyline = Scene.Polyline(p);
                    cache.CachedPolylineSource = p;
                }
                geom = cache.CachedPolyline;
            }
            else geom = Scene.Polyline(p);
            dc.DrawGeometry(null, pen, geom);
        }
        else Line(dc, pen, p);
        if (styled != null)
        {
            if (toArrow != null) DrawHead(dc, plain.Brush!, styled, p[^2], p[^1]);
            if (fromArrow != null) DrawHead(dc, plain.Brush!, styled, p[1], p[0]);
        }
        else
        {
            if (toArrow != null) Line(dc, plain, toArrow);
            if (fromArrow != null) Line(dc, plain, fromArrow);
        }
        if (edge.Label is { Length: > 0 } label && zoom >= 0.18)
        {
            var at = Scene.LabelPosition(styled!, p);
            var layout = Layout(label, false, styled);
            var position = at - new Point(layout.WidthIncludingTrailingWhitespace * styled!.AnchorFraction, layout.Height / 2);
            dc.FillRectangle(Brush(Paper), new Rect(position, new Size(layout.WidthIncludingTrailingWhitespace, layout.Height)).Inflate(1));
            layout.Draw(dc, position);
        }
        if (isSelected && selected.Count == 1)
            DrawKnots(dc, pendingKnots != null ? PreviewKnots() : Knots(WireMode, originalRoute, edge.Controls));
    }

    static Point[] EnsureStaticRoute(ref EdgeRecord rec, Rect r, Rect s)
    {
        var cache = rec.Cache;
        if (cache != null && cache.CachedRoute != null && cache.CachedFromBox == r && cache.CachedToBox == s)
            return cache.CachedRoute;

        var edge = rec.Edge;
        var route = Scene.Route(edge, r, s, rec.FromCard!, rec.ToCard!, edge.Controls);
        cache ??= rec.Cache = new EdgeRenderCache();
        cache.CachedFromBox = r;
        cache.CachedToBox = s;
        cache.CachedRoute = route;
        cache.CachedToArrow = edge.HasToArrow && route.Length >= 2 ? Scene.Arrow(route[^2], route[^1]) : null;
        cache.CachedFromArrow = edge.HasFromArrow && route.Length >= 2 ? Scene.Arrow(route[1], route[0]) : null;
        return route;
    }
}
