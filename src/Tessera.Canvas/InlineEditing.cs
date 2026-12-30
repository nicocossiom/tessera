using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Tessera.Canvas;

public sealed partial class BoardView
{
    Card? editPreview;
    Card CurrentEdit(Card card)
    {
        var raw = editor?.Text ?? "";
        if (raw == card.Text) return card;
        if (editPreview?.Id != card.Id || editPreview.Text != raw) editPreview = WithContent(card, raw);
        return editPreview;
    }
    bool selectingText;
    int textAnchor;
    readonly record struct EditLine(TextLayout Layout, Point Origin, int[] Offsets);

    // Keep source indices for wrapping, Markdown delimiters and list bullets.
    IEnumerable<EditLine> EditLines(Card card, Rect bounds)
    {
        var raw = editor?.Text ?? "";
        var current = card;
        int start = 0;
        foreach (var line in Scene.Lines(current, bounds))
        {
            var text = line.Text;
            var search = text.StartsWith("• ") ? "- " + text[2..] : text;
            var found = raw.IndexOf(search, start, StringComparison.Ordinal);
            if (found >= 0) start = found;
            var offsets = new List<int> { start };
            int pos = 0;
            foreach (System.Text.RegularExpressions.Match m in Scene.Inline.Matches(text))
            {
                while (pos < m.Index) offsets.Add(start + ++pos);
                pos = m.Groups[2].Index;
                offsets[^1] = start + pos;
                while (pos < m.Groups[2].Index + m.Groups[2].Length) offsets.Add(start + ++pos);
                pos = m.Index + m.Length;
            }
            while (pos < text.Length) offsets.Add(start + ++pos);
            var layout = Layout(text, line.Bold, current);
            yield return new(layout, line.At - new Point(layout.WidthIncludingTrailingWhitespace * card.AnchorFraction, layout.Height / 2), offsets.ToArray());
            start = Math.Min(raw.Length, start + text.Length);
            if (line.Bold && raw.AsSpan(start).StartsWith("**")) start += 2;
            if (start < raw.Length && raw[start] == '\r') start++;
            if (start < raw.Length && raw[start] == '\n') start++;
        }
    }

    int TextPosition(Card card, Point world)
    {
        card = CurrentEdit(card);
        world = card.Local(world);
        if (card.KeepLabelReadable) world = card.Unflip(card.Box).Transform(world);
        var line = EditLines(card, card.Box).MinBy(x => Math.Abs(x.Origin.Y + x.Layout.Height / 2 - world.Y));
        if (line.Offsets.Length == 1) return line.Offsets[0];
        var hit = line.Layout.HitTestPoint(world - line.Origin);
        return line.Offsets[Math.Clamp(hit.TextPosition, 0, line.Offsets.Length - 1)];
    }

    void DrawEditing(DrawingContext dc, Card card, Rect bounds)
    {
        if (editor is not { } input) return;
        var lines = EditLines(card, bounds).ToArray();
        int lo = Math.Min(input.SelectionStart, input.SelectionEnd), hi = Math.Max(input.SelectionStart, input.SelectionEnd);
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            int Offset(int index)
            {
                int n = Array.BinarySearch(line.Offsets, index);
                return n >= 0 ? n : Math.Clamp(~n, 0, line.Offsets.Length - 1);
            }
            var a = Offset(lo); var b = Offset(hi);
            if (a < b) foreach (var rect in line.Layout.HitTestTextRange(a, b - a))
                dc.FillRectangle(Brush("#553982EE"), rect.Translate((Vector)line.Origin));
            line.Layout.Draw(dc, line.Origin);
            if (lo != hi || i > 0 && lo < line.Offsets[0] || i + 1 < lines.Length && lo >= lines[i + 1].Offsets[0]) continue;
            var caret = line.Offsets.Length == 1 ? 0 : line.Layout.HitTestTextPosition(a).X;
            var at = line.Origin + new Point(caret, 0);
            dc.DrawLine(new Pen(accent.Brush, 1.6 / Zoom), at, at + new Point(0, Math.Max(card.FontSize, line.Layout.Height)));
        }
    }
}
