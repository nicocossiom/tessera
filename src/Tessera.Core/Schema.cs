using Avalonia;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Tessera.Core;

/// <summary>Portable CREATE TABLE subset. Never connects to a database or executes input.</summary>
public static class Schema
{
    const string Name = "[A-Za-z_][A-Za-z_0-9]*";
    const string Reference = @"(?<target>" + Name + @")\s*\(\s*(?<other>" + Name + @")\s*\)";
    static Regex Pattern(string source) => new(@"\A\s*" + source + @"\s*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    static readonly Regex Table = Pattern(@"CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?(?<name>" + Name + @")\s*\((?<body>[\s\S]+)\)");
    static readonly Regex Field = Pattern(@"(?<key>" + Name + @")\s+(?:SERIAL|BIGSERIAL|TINYINT|MEDIUMINT|INT|INTEGER|BIGINT|SMALLINT|REAL|FLOAT|DOUBLE(?:\s+PRECISION)?|MONEY|BLOB|BYTEA|JSONB?|BIT|BOOL|TIMESTAMPTZ|DATETIME2?|TIME|NVARCHAR|NCHAR|VARBINARY|TEXT|UUID|BOOLEAN|DATE|TIMESTAMP|VARCHAR|CHAR|NUMERIC|DECIMAL)(?:\s*\(\s*\d+(?:\s*,\s*\d+)?\s*\))?(?:\s+(?:PRIMARY\s+KEY|UNIQUE|NOT\s+NULL|NULL|UNSIGNED|AUTO_INCREMENT|AUTOINCREMENT|IDENTITY\(\d+,\s*\d+\)|DEFAULT\s+(?:-?\d+(?:\.\d+)?|TRUE|FALSE|NULL|CURRENT_TIMESTAMP|CURRENT_DATE)))*(?:\s+REFERENCES\s+" + Reference + ")?");
    static readonly Regex Constraint = Pattern(@"(?:PRIMARY\s+KEY|UNIQUE)\s*\(\s*" + Name + @"(?:\s*,\s*" + Name + @")*\s*\)|FOREIGN\s+KEY\s*\(\s*(?<key>" + Name + @")\s*\)\s+REFERENCES\s+" + Reference);
    static IEnumerable<string> Rows(string text)
    {
        int start = 0, depth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            if (text[i] == ')' && --depth < 0) throw new FormatException(text);
            if (text[i] == ',' && depth == 0) { yield return text[start..i].Trim(); start = i + 1; }
        }
        if (depth != 0) throw new FormatException(text);
        yield return text[start..].Trim();
    }
    public static Board Import(string sql)
    {
        var tables = new Dictionary<string, Card>(StringComparer.OrdinalIgnoreCase);
        var links = new List<(string From, string To, string Label)>();
        var definitions = new List<(string Name, string[] Rows)>();
        foreach (var part in sql.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var match = Table.Match(part);
            if (!match.Success) throw new FormatException("CREATE TABLE: " + part[..Math.Min(100, part.Length)]);
            var name = match.Groups["name"].Value;
            var rows = Rows(match.Groups["body"].Value).Select(r => Regex.Replace(r, @"\s+", " ")).ToArray();
            foreach (var row in rows)
            {
                var field = Field.Match(row);
                if (!field.Success) field = Constraint.Match(row);
                if (!field.Success) throw new FormatException(name + " · " + row);
                if (field.Groups["target"].Success)
                    links.Add((name, field.Groups["target"].Value, field.Groups["key"].Value + " → " + field.Groups["other"].Value));
            }
            definitions.Add((name, rows));
        }
        if (definitions.Count == 0) throw new FormatException("CREATE TABLE");
        int width = Math.Max(260, definitions.Max(d => Math.Max(d.Name.Length, d.Rows.Max(r => r.Length))) * 10 + 32);
        int height = definitions.Max(d => d.Rows.Length) * 22 + 52;
        int cols = (int)Math.Ceiling(Math.Sqrt(definitions.Count));
        foreach (var (name, rows) in definitions)
        {
            int n = tables.Count;
            tables.Add(name, Card.Create(new Rect(n % cols * (width + 220), n / cols * (height + 120), width, rows.Length * 22 + 52),
                name + "\n" + string.Join("\n", rows), "entity", "5"));
        }
        var edges = new List<Edge>();
        foreach (var (from, to, label) in links)
        {
            if (!tables.TryGetValue(to, out var target)) throw new FormatException("REFERENCES " + to);
            edges.Add(Board.Edge(tables[from].Id, target.Id, label: label));
        }
        var board = new Board();
        board.Commit(tables.Values.ToArray(), edges.ToArray());
        return board;
    }
    public static string Export(Board board)
    {
        var sql = string.Join("\n\n", board.Cards.Where(c => c.Shape == "entity").Select(c =>
        {
            var lines = c.Text.ReplaceLineEndings("\n").Split('\n');
            if (!Pattern(Name).IsMatch(lines[0]) || lines.Skip(1).Any(l => !Field.IsMatch(l) && !Constraint.IsMatch(l)))
                throw new FormatException(c.Text);
            return "CREATE TABLE " + lines[0] + " (\n  " + string.Join(",\n  ", lines.Skip(1)) + "\n);";
        }));
        _ = Import(sql);
        return sql + "\n";
    }
}
