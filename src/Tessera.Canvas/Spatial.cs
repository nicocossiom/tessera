using Avalonia;
using System.Runtime.InteropServices;

namespace Tessera.Canvas;

public sealed partial class BoardView
{
    readonly Dictionary<long, List<int>> tiles = [];
    readonly Stack<List<int>> tileListPool = [];
    readonly List<int> large = [];
    readonly List<int> candidates = [];
    readonly List<Card> visible = [];
    readonly List<int> changedIndices = [];
    int[] cardSeen = [];
    int cardQueryStamp;
    int spatialVersion;

    enum SyncOutcome { NoRemovals, StyleOnly, GeometryRebuilt, FullRebuild }

    // Incremental tile-range cache for viewport queries during pan/zoom.
    int cachedTileVersion = -1;
    int cachedX0, cachedX1, cachedY0, cachedY1;
    readonly List<int> cachedTileCandidates = [];

    static int Tile(double n) => (int)Math.Floor(n / 512);
    static long TileKey(int x, int y) => ((long)x << 32) | (uint)y;
    static bool IsLarge(Rect r) => (r.Width + 512) * (r.Height + 512) > 16000000;

    List<int> RentTileList() => tileListPool.Count > 0 ? tileListPool.Pop() : [];
    void ClearTiles()
    {
        foreach (var list in tiles.Values)
        {
            list.Clear();
            if (tileListPool.Count < 4096) tileListPool.Push(list);
        }
        tiles.Clear();
        large.Clear();
    }

    SyncOutcome SyncIndex(IReadOnlyList<Card>? previous, IReadOnlyList<Card> current)
    {
        spatialVersion++;
        cachedTileVersion = -1;
        int newCount = current.Count;
        if (newCount < 256)
        {
            if (tiles.Count > 0 || large.Count > 0) ClearTiles();
            index.Clear();
            for (int i = 0; i < newCount; i++)
            {
                var c = current[i];
                index[c.Id] = c;
            }
            return SyncOutcome.FullRebuild;
        }
        if (previous == null || previous.Count < 256)
        {
            RebuildIndex(current);
            return SyncOutcome.FullRebuild;
        }
        int oldCount = previous.Count;
        int limit = Math.Max(64, newCount / 8);
        if (oldCount - newCount > limit)
        {
            RebuildIndex(current);
            return SyncOutcome.FullRebuild;
        }
        int common = Math.Min(oldCount, newCount);
        changedIndices.Clear();
        int movedCount = 0;
        bool bulkSameIds = false;
        if (previous is Card[] prevArray && current is Card[] currArray)
        {
            for (int i = 0; i < common; i++)
            {
                var oldCard = prevArray[i];
                var newCard = currArray[i];
                if (ReferenceEquals(oldCard, newCard)) continue;
                if (oldCard.Id != newCard.Id)
                {
                    RebuildIndex(current);
                    return SyncOutcome.FullRebuild;
                }
                if (oldCard.VisualBox != newCard.VisualBox || oldCard.Layer != newCard.Layer) movedCount++;
                if (!bulkSameIds)
                {
                    if (changedIndices.Count < limit) changedIndices.Add(i);
                    else bulkSameIds = true;
                }
            }
        }
        else
        {
            for (int i = 0; i < common; i++)
            {
                var oldCard = previous[i];
                var newCard = current[i];
                if (ReferenceEquals(oldCard, newCard)) continue;
                if (oldCard.Id != newCard.Id)
                {
                    RebuildIndex(current);
                    return SyncOutcome.FullRebuild;
                }
                if (oldCard.VisualBox != newCard.VisualBox || oldCard.Layer != newCard.Layer) movedCount++;
                if (!bulkSameIds)
                {
                    if (changedIndices.Count < limit) changedIndices.Add(i);
                    else bulkSameIds = true;
                }
            }
        }

        if (bulkSameIds)
        {
            // All common indices kept their IDs (e.g. bulk style or bulk move).
            // Update index in-place without clearing it, and only rebuild tiles if geometry actually moved.
            if (current is Card[] currArr && previous is Card[] prevArr)
            {
                for (int i = 0; i < common; i++)
                    if (!ReferenceEquals(prevArr[i], currArr[i])) index[currArr[i].Id] = currArr[i];
            }
            else
            {
                for (int i = 0; i < common; i++)
                    if (!ReferenceEquals(previous[i], current[i])) index[current[i].Id] = current[i];
            }
            if (newCount > oldCount)
            {
                index.EnsureCapacity(newCount);
                for (int i = oldCount; i < newCount; i++)
                {
                    var c = current[i];
                    index[c.Id] = c;
                    if (movedCount == 0) AddTile(i, c.VisualBox);
                }
            }
            else if (newCount < oldCount)
            {
                for (int i = newCount; i < oldCount; i++)
                {
                    var oldCard = previous[i];
                    index.Remove(oldCard.Id);
                    if (movedCount == 0) RemoveTile(i, oldCard.VisualBox);
                }
                if (movedCount > 0) BuildTiles();
                return SyncOutcome.FullRebuild;
            }
            if (movedCount == 0) return SyncOutcome.StyleOnly;
            BuildTiles();
            return SyncOutcome.GeometryRebuilt;
        }

        for (int k = 0; k < changedIndices.Count; k++)
        {
            int i = changedIndices[k];
            var oldCard = previous[i];
            var newCard = current[i];
            index[newCard.Id] = newCard;
            if (oldCard.VisualBox != newCard.VisualBox) UpdateTile(i, oldCard.VisualBox, newCard.VisualBox);
        }
        if (newCount > oldCount)
        {
            index.EnsureCapacity(newCount);
            for (int i = oldCount; i < newCount; i++)
            {
                var c = current[i];
                index[c.Id] = c;
                AddTile(i, c.VisualBox);
            }
        }
        else if (newCount < oldCount)
        {
            for (int i = newCount; i < oldCount; i++)
            {
                var oldCard = previous[i];
                index.Remove(oldCard.Id);
                RemoveTile(i, oldCard.VisualBox);
            }
            return SyncOutcome.FullRebuild;
        }
        return movedCount == 0 && newCount == oldCount ? SyncOutcome.StyleOnly : SyncOutcome.NoRemovals;
    }

    void RebuildIndex(IReadOnlyList<Card> cards)
    {
        index.Clear();
        index.EnsureCapacity(cards.Count);
        for (int i = 0; i < cards.Count; i++)
        {
            var c = cards[i];
            index[c.Id] = c;
        }
        BuildTiles();
    }

    void AddTile(int cardIndex, Rect r)
    {
        if (IsLarge(r)) { large.Add(cardIndex); return; }
        int x0 = Tile(r.Left), x1 = Tile(r.Right), y0 = Tile(r.Top), y1 = Tile(r.Bottom);
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            {
                ref var list = ref CollectionsMarshal.GetValueRefOrAddDefault(tiles, TileKey(x, y), out _);
                (list ??= RentTileList()).Add(cardIndex);
            }
    }

    static void RemoveIndex(List<int> list, int value)
    {
        int pos = list.IndexOf(value);
        if (pos < 0) return;
        int last = list.Count - 1;
        if (pos != last) list[pos] = list[last];
        list.RemoveAt(last);
    }

    void RemoveTile(int cardIndex, Rect r)
    {
        if (IsLarge(r)) { RemoveIndex(large, cardIndex); return; }
        int x0 = Tile(r.Left), x1 = Tile(r.Right), y0 = Tile(r.Top), y1 = Tile(r.Bottom);
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                if (tiles.TryGetValue(TileKey(x, y), out var list))
                {
                    RemoveIndex(list, cardIndex);
                    if (list.Count == 0)
                    {
                        tiles.Remove(TileKey(x, y));
                        if (tileListPool.Count < 4096) tileListPool.Push(list);
                    }
                }
    }

    void UpdateTile(int cardIndex, Rect oldBox, Rect newBox)
    {
        bool oldLarge = IsLarge(oldBox), newLarge = IsLarge(newBox);
        if (oldLarge && newLarge) return;
        if (!oldLarge && !newLarge)
        {
            int ox0 = Tile(oldBox.Left), ox1 = Tile(oldBox.Right), oy0 = Tile(oldBox.Top), oy1 = Tile(oldBox.Bottom);
            int nx0 = Tile(newBox.Left), nx1 = Tile(newBox.Right), ny0 = Tile(newBox.Top), ny1 = Tile(newBox.Bottom);
            if (ox0 == nx0 && ox1 == nx1 && oy0 == ny0 && oy1 == ny1) return;
        }
        RemoveTile(cardIndex, oldBox);
        AddTile(cardIndex, newBox);
    }

    void BuildTiles()
    {
        ClearTiles();
        var cards = board.Cards;
        if (cards.Count < 256) return;
        for (int i = 0; i < cards.Count; i++) AddTile(i, cards[i].VisualBox);
    }

    int NextCardStamp(int cardCount)
    {
        if (cardSeen.Length < cardCount) cardSeen = new int[cardCount];
        if (++cardQueryStamp == int.MaxValue)
        {
            Array.Clear(cardSeen);
            cardQueryStamp = 1;
        }
        return cardQueryStamp;
    }

    void PruneSelection()
    {
        List<string>? missing = null;
        foreach (var id in selected)
            if (!index.ContainsKey(id)) (missing ??= []).Add(id);
        if (missing == null) return;
        if (board.Edges.Length == 0)
        {
            foreach (var id in missing) selected.Remove(id);
            return;
        }
        EnsureEdgeById();
        foreach (var id in missing)
            if (!edgeById.ContainsKey(id)) selected.Remove(id);
    }

    IReadOnlyList<Card> Visible(Rect r)
    {
        var cards = board.Cards;
        int count = cards.Count;
        if (count < 256) return cards;

        int x0 = Tile(r.Left), x1 = Tile(r.Right), y0 = Tile(r.Top), y1 = Tile(r.Bottom);
        long tileSpan = (long)(x1 - x0 + 1) * (y1 - y0 + 1);
        if (tileSpan > Math.Max(64, tiles.Count / 2)) return cards;

        visible.Clear();
        if (cachedTileVersion == spatialVersion && cachedX0 == x0 && cachedX1 == x1 && cachedY0 == y0 && cachedY1 == y1)
        {
            for (int k = 0; k < cachedTileCandidates.Count; k++)
            {
                var c = cards[cachedTileCandidates[k]];
                if (r.Intersects(c.VisualBox)) visible.Add(c);
            }
            return visible;
        }

        int stamp = NextCardStamp(count);
        candidates.Clear();
        for (int i = 0; i < large.Count; i++)
        {
            int idx = large[i];
            if (cardSeen[idx] == stamp) continue;
            cardSeen[idx] = stamp;
            candidates.Add(idx);
        }
        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                if (!tiles.TryGetValue(TileKey(x, y), out var list)) continue;
                for (int k = 0; k < list.Count; k++)
                {
                    int idx = list[k];
                    if (cardSeen[idx] == stamp) continue;
                    cardSeen[idx] = stamp;
                    candidates.Add(idx);
                }
            }
        }
        if (candidates.Count == 0) return visible;
        if (candidates.Count > 1) candidates.Sort();

        if (tileSpan >= 4)
        {
            cachedTileCandidates.Clear();
            cachedTileCandidates.AddRange(candidates);
            cachedTileVersion = spatialVersion;
            cachedX0 = x0; cachedX1 = x1; cachedY0 = y0; cachedY1 = y1;
        }

        for (int k = 0; k < candidates.Count; k++)
        {
            var c = cards[candidates[k]];
            if (r.Intersects(c.VisualBox)) visible.Add(c);
        }
        return visible;
    }
}
