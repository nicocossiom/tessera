using Tessera.Symbols;
namespace Tessera.Canvas;

public sealed partial class BoardView
{
    public IReadOnlyList<string> SuggestedColors(bool fill) => BoardPalette.PaletteFor(fill, IsDarkPaper);
    public string DisplayFill(Card c)
    {
        var fill = BoardPalette.DisplayFill(c, IsDarkPaper);
        // Keep imported white paper masks in step with the editor background.
        return IsDarkPaper && c.Style("sourcePaper") is { } source &&
            fill.Equals(source, StringComparison.OrdinalIgnoreCase) ? Paper : fill;
    }
    public string DisplayOutline(Card c) => VisibleInk(BoardPalette.DisplayOutline(c, IsDarkPaper), Paper, false);
    public string DisplaySymbol(Card c) => c.Style("symbolColor") != null || SymbolCatalog.Logo(c.Symbol ?? "") != null ? c.SymbolColor : DisplayOutline(c);
    public string DisplayText(Card c)
    {
        var surface = c.IsLine || c.Shape is "plain" or "ink" || c.Type == "group" || c.FillOpacity == 0
            ? Paper : DisplayFill(c);
        if (surface != Paper && c.FillOpacity < 100)
            surface = Blend(Paper, surface, c.FillOpacity / 100d);
        if (c.TextColor is { } custom) return VisibleInk(custom, surface, true);
        return DarkColor(surface) ? "#FAFAFA" : "#20232B";
    }

    readonly Dictionary<(string Ink, string Surface, bool Text), string> contrasts = [];
    string VisibleInk(string ink, string surface, bool text)
    {
        var key = (ink, surface, text);
        if (contrasts.TryGetValue(key, out var cached)) return cached;
        if (contrasts.Count >= 512) contrasts.Clear();
        double background = BoardPalette.Luminance(surface);
        double Ratio(string color)
        {
            var value = BoardPalette.Luminance(color);
            return (Math.Max(value, background) + .05) / (Math.Min(value, background) + .05);
        }
        var result = ink;
        double minimum = text ? 4.5 : 3;
        if (background < .05 && BoardPalette.Luminance(ink) < .025)
            minimum = text ? 12 : 8;
        if (Ratio(ink) < minimum)
        {
            var target = background < .179 ? "#FFFFFF" : "#000000";
            for (int step = 1; step <= 20; step++)
            {
                result = Blend(ink, target, step / 20d);
                if (Ratio(result) >= minimum) break;
            }
        }
        return contrasts[key] = result;
    }

    static string Blend(string first, string last, double amount)
    {
        var a = Avalonia.Media.Color.Parse(first);
        var b = Avalonia.Media.Color.Parse(last);
        int Mix(int x, int y) => (int)Math.Round(x + (y - x) * amount);
        return $"#{Mix(a.R,b.R):X2}{Mix(a.G,b.G):X2}{Mix(a.B,b.B):X2}";
    }

    public static bool DarkColor(string hex) => BoardPalette.DarkColor(hex);
    string? previousPaper;
    void SyncPaper()
    {
        if (previousPaper == Paper) return;
        previousPaper = Paper;
        overviewEdgeVersion = -1;
        DisposeOverviewCache();
        appearances.Clear(); appearanceOrder.Clear(); overviewCardVersion = -1;
    }
}
