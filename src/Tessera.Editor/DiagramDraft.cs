using Avalonia;
using Tessera.Canvas;

namespace Tessera.Editor;

public partial class BoardWindow
{
    public sealed class DiagramDraft(DiagramTemplate template, DiagramEdit? edit = null)
    {
        public readonly List<(int X, int Y, string Shape, string Name, string Color)> Nodes = [.. template.Nodes];
        public readonly List<(int From, int To, string? Label)> Links = [.. template.Links];
        public int Direction, Spacing = 1, Palette;
        public bool Labels = true;
        public bool KeepLayout = edit != null;
        readonly List<int> originals = Enumerable.Range(0, template.Nodes.Length).ToList();
        readonly List<int> originalLinks = Enumerable.Range(0, template.Links.Length).ToList();
        internal bool Modified => Direction != 0 || Spacing != 1 || Palette != 0 || !Labels ||
            KeepLayout != (edit != null) || !Nodes.SequenceEqual(template.Nodes) || !Links.SequenceEqual(template.Links);

        public Board Preview()
        {
            var (cards, links) = Build(edit?.Bounds.TopLeft ?? default);
            if (edit != null) return edit.Render(cards, links, originals, originalLinks, KeepLayout, Palette == 0);
            var sample = new Board();
            sample.AddDiagram(cards, links);
            return sample;
        }
        public void AddLink(int from, int to) { Links.Add((from, to, null)); originalLinks.Add(-1); }
        public void RemoveLink(int i) { Links.RemoveAt(i); originalLinks.RemoveAt(i); }

        public void AddNode(int from)
        {
            var n = Nodes[from];
            int x = n.X + 2, y = n.Y;
            while (Nodes.Any(other => Math.Abs(other.X - x) < 2 && Math.Abs(other.Y - y) < 2)) y += 2;
            var shape = n.Shape == "entity" ? "entity" : n.Shape == "class" ? "class" : "rounded";
            var title = shape switch
            {
                "entity" => $"Table{Nodes.Count+1}\nid INT PRIMARY KEY",
                "class" => $"Class{Nodes.Count+1}\n+ run()",
                _ => T("Step ", "Paso ") + (Nodes.Count+1)
            };
            Nodes.Add((x, y, shape, title, n.Color));
            originals.Add(-1);
            AddLink(from, Nodes.Count - 1);
        }
        public void RemoveNode(int i)
        {
            if (Nodes.Count == 1) return;
            Nodes.RemoveAt(i);
            originals.RemoveAt(i);
            for (int j = Links.Count - 1; j >= 0; j--)
                if (Links[j].From == i || Links[j].To == i) RemoveLink(j);
            for (int j = 0; j < Links.Count; j++)
            {
                var e = Links[j];
                Links[j] = (e.From > i ? e.From - 1 : e.From, e.To > i ? e.To - 1 : e.To, e.Label);
            }
        }
        public (Card[] Cards, (int From, int To, string? Label)[] Edges) Build(Point origin)
        {
            var lines = Nodes.Select(n => n.Name.ReplaceLineEndings("\n").Split('\n')).ToArray();
            int w = Math.Clamp(lines.Max(row => row.Max(s => s.Length)) * 10 + 36, 184, 680);
            int h = Math.Clamp(lines.Max(row => row.Length) * 23 + 46, 104, 720);
            int gap = Spacing switch { 0 => 74, 2 => 174, _ => 116 };
            int right = Nodes.Max(n => n.X);
            var cards = Nodes.Select(n =>
            {
                var (x, y) = Direction switch
                {
                    1 => (n.Y, n.X), 2 => (right - n.X, n.Y), 3 => (n.Y, right - n.X), _ => (n.X, n.Y)
                };
                var at = origin + new Point(x * (w + gap) / 2d, y * (h + gap * .75) / 2d);
                string? color = Palette switch { 1 => "5", 2 => "4", 3 => null, _ => n.Color };
                return Card.Create(new Rect(at, new Size(w, h)), n.Name, n.Shape, color);
            }).ToArray();
            return (cards, Links.Select(e => (e.From, e.To, Labels && !string.IsNullOrWhiteSpace(e.Label) ? e.Label : null)).ToArray());
        }
        public void Insert(Board board, BoardView view)
        {
            view.Tool = Tool.Select;
            var area = Build(default).Cards.Select(c => c.Box).Aggregate((a,b) => a.Union(b));
            var origin = view.World(view.ViewCenter) - area.Center;
            if (board.Cards.Any(c => c.VisualBox.Intersects(area.Translate((Vector)origin).Inflate(40))))
                origin = new Point(origin.X, board.Cards.Max(c => c.VisualBox.Bottom) + 110);
            var (cards, links) = Build(origin);
            view.InsertTemplate(cards, links);
            view.SelectRows(cards);
            view.Fit(area.Translate((Vector)origin).Inflate(32));
            view.Focus();
        }
    }
}
