using Avalonia;
using System.Text.Json.Nodes;

namespace Tessera.Canvas;

// An editing snapshot keeps references to the original immutable cards and edges.
// Names are presentation only. All joins and replacements use JSON Canvas IDs.
public sealed class DiagramEdit
{
    internal const string Key = "diagramId";
    public Card[] Cards { get; }
    internal Edge[] Edges { get; }
    internal string Instance { get; }
    public (int From, int To, string? Label)[] Links { get; }
    public Rect Bounds { get; }
    internal DiagramEdit(Board board, Card[] cards)
    {
        Cards = cards;
        Instance = cards[0].Style(Key)!;
        Bounds = cards.Select(c => c.Box).Aggregate((a,b) => a.Union(b));
        var ids = cards.Select((c,i) => (c.Id,i)).ToDictionary(x => x.Id,x => x.i);
        Edges = board.Edges.Where(e => ids.ContainsKey(e.FromNode) && ids.ContainsKey(e.ToNode)).ToArray();
        Links = Edges.Select(e => (ids[e.FromNode],ids[e.ToNode],e.Label)).ToArray();
    }

    public Board Render(Card[] proposed, (int From, int To, string? Label)[] links,
        IReadOnlyList<int> originals, IReadOnlyList<int> originalLinks, bool keepLayout, bool keepColors)
    {
        var cards = new Card[proposed.Length];
        for (int i = 0; i < cards.Length; i++)
        {
            var next = proposed[i];
            var prior = originals[i] < 0 ? null : Cards[originals[i]];
            var box = keepLayout && prior != null ? prior.Box : next.Box;
            if (prior == null && keepLayout)
            {
                while (Cards.Any(c => c.Box.Intersects(box.Inflate(12))) || cards.Take(i).Any(c => c.Box.Intersects(box.Inflate(12))))
                    box = box.Translate(new Vector(0, box.Height + 64));
            }
            var changed = (prior ?? next).Change(box, next.Text, style: ext =>
            {
                ext[Key] = Instance;
                if (prior == null && Cards[0].Layer != "") ext["layer"] = Cards[0].Layer;
                if (prior?.Shape != next.Shape)
                {
                    ext["shape"] = next.Shape;
                    ext.Remove("symbol");
                }
            });
            if (!keepColors)
            {
                var data = changed.CopyData();
                if (next.Color == null) data.Remove("color"); else data["color"] = next.Color;
                data[Card.Extension]!.AsObject().Remove("fill");
                changed = new Card(data);
            }
            cards[i] = changed;
        }
        var edges = links.Select((link,i) =>
        {
            var from = cards[link.From].Id;
            var to = cards[link.To].Id;
            if (originalLinks[i] < 0) return Board.Edge(from, to, label: link.Label);
            var orig = Edges[originalLinks[i]];
            return orig.Change(edge =>
            {
                if ((string?)edge["fromNode"] != from || (string?)edge["toNode"] != to || !keepLayout)
                {
                    edge.Remove("fromSide"); edge.Remove("toSide");
                    if (edge[Scene.RouteKey] is JsonObject route) route.Remove("points");
                }
                edge["fromNode"] = from;
                edge["toNode"] = to;
                if (link.Label == null) edge.Remove("label"); else edge["label"] = link.Label;
            });
        }).ToArray();
        var sample = new Board();
        sample.Commit(cards, edges);
        return sample;
    }
}

public sealed partial class BoardView
{
    string? SelectedDiagram
    {
        get
        {
            if (selected.Count == 0) return null;
            if (selected.Count == 1)
            {
                EnsureEdgeById();
                if (edgeById.TryGetValue(selected.First(), out var n))
                {
                    var edge = edgeRecords[n];
                    var key = edge.FromCard?.Style(DiagramEdit.Key);
                    return key == edge.ToCard?.Style(DiagramEdit.Key) ? key : null;
                }
            }
            string? instance = null;
            foreach (var id in selected)
            {
                if (!index.TryGetValue(id, out var item) || item.Style(DiagramEdit.Key) is not string key ||
                    instance != null && instance != key) return null;
                instance = key;
            }
            return instance;
        }
    }
    public bool CanEditDiagram => SelectedDiagram != null;
    public DiagramEdit? OpenDiagram()
    {
        if (SelectedDiagram is not string key) return null;
        var cards = board.Cards.Where(c => c.Style(DiagramEdit.Key) == key).ToArray();
        return cards.All(Available) ? new DiagramEdit(board, cards) : null;
    }
    public void InsertTemplate(Card[] cards, (int From, int To, string? Label)[] links)
    {
        string key = Guid.NewGuid().ToString("N");
        InsertDiagram(cards.Select(c => c.Change(style: ext => ext[DiagramEdit.Key] = key)).ToArray(), links);
    }
    public void ApplyDiagram(DiagramEdit edit, Board sample)
    {
        Finish();
        var old = edit.Cards.Select(c => c.Id).ToHashSet();
        var changes = sample.Cards.ToDictionary(c => c.Id);
        var removed = old.Except(changes.Keys).ToHashSet();
        var cards = board.Cards.Where(c => !removed.Contains(c.Id)).Select(c => changes.GetValueOrDefault(c.Id,c))
            .Concat(sample.Cards.Where(c => !old.Contains(c.Id))).ToArray();
        var replacements = sample.Edges.ToDictionary(e => e.Id);
        var originalEdges = edit.Edges.Select(e => e.Id).ToHashSet();
        var edges = board.Edges.Where(e => !removed.Contains(e.FromNode) && !removed.Contains(e.ToNode))
            .Select(e => originalEdges.Contains(e.Id) ? replacements.GetValueOrDefault(e.Id) : e)
            .OfType<Edge>().Concat(sample.Edges.Where(e => !originalEdges.Contains(e.Id))).ToArray();
        board.Commit(cards, edges);
        SelectRows(sample.Cards);
        Focus();
    }
}
