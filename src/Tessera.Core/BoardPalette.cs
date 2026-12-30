namespace Tessera.Core;

public static class BoardPalette
{
    // Match JSON Canvas color ids 1–6, with a neutral default and a violet accent.
    static readonly string[] darkFill = ["#303033", "#46292F", "#493023", "#44391F", "#1A3932", "#20364D", "#352B50", "#402943"];
    static readonly string[] darkStroke = ["#C4C4CA", "#FA929B", "#FFB078", "#F2CF72", "#6DD8B2", "#85BFFF", "#BAA2FF", "#ED9AD6"];
    static readonly string[] lightFill = ["#F1F2F5", "#FFE5E8", "#FFEADB", "#FFF3C7", "#D9F5E9", "#DFEEFF", "#EEE7FF", "#FAE3F4"];
    static readonly string[] lightStroke = ["#52545E", "#B93852", "#BB531D", "#93680B", "#167552", "#2066AF", "#7345BE", "#A23480"];
    internal static IReadOnlyList<string> PaletteFor(bool fill, bool dark) => dark
        ? fill ? darkFill : darkStroke : fill ? lightFill : lightStroke;
    static int Tone(Card c) => c.Color is [>= '1' and <= '6'] ? c.Color[0] - '0' : c.Shape == "sticky" ? 3 : 0;
    internal static string DisplayFill(Card c, bool dark) => c.Style("fill") != null || c.Color is { Length: 7 } ? c.FillColor : PaletteFor(true, dark)[Tone(c)];
    internal static string DisplayOutline(Card c, bool dark) => c.Color is { Length: 7 } ? c.OutlineColor : PaletteFor(false, dark)[Tone(c)];
    public static bool DarkColor(string hex) => Luminance(hex) < .18;
    internal static double Luminance(string hex)
    {
        var c = Avalonia.Media.Color.Parse(hex);
        static double Linear(byte v) => v <= 10 ? v / 3294.6 : Math.Pow((v / 255d + .055) / 1.055, 2.4);
        return .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B);
    }
}
