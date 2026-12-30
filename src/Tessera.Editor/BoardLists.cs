using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using System.Text.RegularExpressions;

namespace Tessera.Editor;

public partial class BoardWindow
{
    static string Alphabet(int n) => n <= 0 ? "" : Alphabet((n - 1) / 26) + (char)('A' + (n - 1) % 26);
    static string Roman(int n)
    {
        if (n > 3999) return n.ToString();
        string value = "";
        foreach (var (amount, token) in new[] { (1000,"M"),(900,"CM"),(500,"D"),(400,"CD"),(100,"C"),(90,"XC"),(50,"L"),(40,"XL"),(10,"X"),(9,"IX"),(5,"V"),(4,"IV"),(1,"I") })
            while (n >= amount) { value += token; n -= amount; }
        return value;
    }
    public static string ListText(string text, string style)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        string Prefix(int n) => style switch
        {
            "1" => n + ".", "A" => Alphabet(n) + ".", "a" => Alphabet(n).ToLowerInvariant() + ".",
            "I" => Roman(n) + ".", "i" => Roman(n).ToLowerInvariant() + ".", _ => style
        };
        bool clear = style == "" || lines.Select((line, i) => line.TrimStart().StartsWith(Prefix(i + 1) + " ", StringComparison.Ordinal)).All(x => x);
        return string.Join("\n", lines.Select((line, i) =>
        {
            var body = line.TrimStart();
            var indent = line[..(line.Length - body.Length)];
            body = Regex.Replace(body, @"^(?:[-•◦▪☐☑✓–]|(?:\d+|[A-Za-z]{1,2}|[IVXLCDMivxlcdm]+)\.) ", "");
            return indent + (clear ? "" : Prefix(i + 1) + " ") + body;
        }));
    }
    void ListMenu(Panel parent, TextBox input)
    {
        var button = ActionItem(parent, "• ≡  ⌄", T("List style", "Tipo de lista"), () => { }, "BoardLists");
        button.Width = 78;
        button.Focusable = false;
        var popup = new Flyout();
        button.Flyout = popup;
        popup.Opening += (_, _) =>
        {
            var menu = new StackPanel();
            foreach (var (style, label) in new[] {
                ("",T("No list","Sin lista")), ("-",T("•   Bullets","•   Viñetas")), ("◦",T("◦   Circles","◦   Círculos")),
                ("▪",T("▪   Squares","▪   Cuadrados")), ("–",T("–   Dashes","–   Guiones")), ("☐",T("☐   Checklist","☐   Tareas")),
                ("✓",T("✓   Checks","✓   Marcas")), ("1","1.  2.  3."), ("a","a.  b.  c."), ("A","A.  B.  C."), ("i","i.  ii.  iii."), ("I","I.  II.  III.") })
            {
                var item = ActionItem(menu, label, label, () =>
                {
                    var text = input.Text ?? "";
                    int lo = Math.Min(input.SelectionStart, input.SelectionEnd), hi = Math.Max(input.SelectionStart, input.SelectionEnd);
                    if (lo == hi) { lo = 0; hi = text.Length; }
                    else
                    {
                        lo = text.LastIndexOf('\n', Math.Max(0, lo - 1), lo) + 1;
                        if (text[hi - 1] != '\n') { var end = text.IndexOf('\n', hi); hi = end < 0 ? text.Length : end; }
                        else hi--;
                    }
                    var result = ListText(text[lo..hi], style);
                    popup.Hide();
                    input.Text = text[..lo] + result + text[hi..];
                    input.Focus(); input.SelectionStart = lo; input.SelectionEnd = lo + result.Length;
                }, style == "1" ? "BoardNumberList" : null);
                item.HorizontalAlignment = HorizontalAlignment.Stretch;
                item.HorizontalContentAlignment = HorizontalAlignment.Left;
                item.Height = 30;
            }
            popup.Content = new ScrollViewer { Content = menu, MaxHeight = 330 };
        };
        popup.Closed += (_, _) => popup.Content = null;
    }
}
