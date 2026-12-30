namespace Tessera.Symbols;

/// <summary>24-unit outline symbols shared by the library, canvas and SVG exporter.</summary>
public static class SymbolCatalog
{
    // Original shape identifiers remain stable. Only load the catalog when a Lucide symbol is requested.
    static readonly Lazy<Dictionary<string, (string Tags, string Path)>> catalog = new(() => Read("Lucide"));
    static readonly Lazy<Dictionary<string, (string Tags, string Path)>> tabler = new(() => Read("Tabler"));
    static Dictionary<string, (string Tags, string Path)> Read(string pack)
    {
        using var stream = typeof(SymbolCatalog).Assembly.GetManifestResourceStream($"Tessera.Symbols.{pack}.tsv")!;
        using var reader = new StreamReader(stream);
        var result = new Dictionary<string, (string, string)>();
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split('\t');
            result.Add(pack.ToLowerInvariant() + "-" + fields[0], (fields[1], fields[2]));
        }
        return result;
    }
    public static IEnumerable<(string Id, string Tags)> Catalog => catalog.Value.Concat(tabler.Value).Select(pair => (pair.Key, pair.Value.Tags));
    public record Brand(string Id, string Title, string Color, string Data);
    static readonly Lazy<Dictionary<string, Brand>> brands = new(() =>
    {
        using var reader = new StreamReader(typeof(SymbolCatalog).Assembly.GetManifestResourceStream("Tessera.Symbols.Brands.tsv")!);
        var result = new Dictionary<string, Brand>();
        while (reader.ReadLine() is { } line)
        {
            var v = line.Split('\t');
            var id = "brand-" + v[0];
            result.Add(id, new(id, v[1], v[2], v[3]));
        }
        return result;
    });
    public static IEnumerable<Brand> Brands => brands.Value.Values;
    public static Brand? Logo(string id) => id.StartsWith("brand-", StringComparison.Ordinal) ? brands.Value.GetValueOrDefault(id) : null;
    public static string? Path(string name) => name switch
    {
        _ when name.StartsWith("brand-", StringComparison.Ordinal) => Logo(name)?.Data,
        "cloud" => "M6 19A5 5 0 0 1 5 9A7 7 0 0 1 18.5 10A4.5 4.5 0 0 1 18 19Z",
        "server" => "M3 3H21V10H3ZM3 14H21V21H3ZM6 6.5H8M6 17.5H8",
        "database" => "M3 6A9 3 0 1 0 21 6A9 3 0 1 0 3 6V18A9 3 0 0 0 21 18V6M3 12A9 3 0 0 0 21 12",
        "network" => "M9 2H15V8H9ZM2 16H8V22H2ZM16 16H22V22H16ZM12 8V12M5 16V12H19V16",
        "cpu" => "M5 5H19V19H5ZM9 9H15V15H9ZM9 2V5M15 2V5M9 19V22M15 19V22M2 9H5M2 15H5M19 9H22M19 15H22",
        "radio" => "M12 13V21M8 21H16M15 10A3 3 0 1 1 9 10A3 3 0 1 1 15 10M7 5Q2 10 7 15M17 5Q22 10 17 15M4 2Q-3 10 4 18M20 2Q27 10 20 18",
        "screen" => "M2 4H22V17H2ZM12 17V21M8 21H16M6 13L10 9L13 12L18 7",
        "user" => "M16 7A4 4 0 1 1 8 7A4 4 0 1 1 16 7M4 21V19Q4 14 12 14T20 19V21Z",
        "box" => "M12 2L22 7V17L12 22L2 17V7ZM2 7L12 12L22 7M12 12V22",
        "router" => "M3 12H21V20H3ZM6 16H7M10 16H11M17 12V7M13 5Q17 1 21 5M15 8Q17 6 19 8",
        "shield" => "M12 2L21 6V12Q21 18 12 22Q3 18 3 12V6ZM8 12L11 15L16 9",
        "mail" => "M2 5H22V19H2ZM2 6L12 13L22 6",
        "sensor" => "M2 12H7L10 3L14 21L17 12H22",
        "storage" => "M3 4H21V20H3ZM3 12H21M6 8H7M6 16H7M11 8H17M11 16H17",
        "gateway" => "M3 3H21V21H3ZM7 12H17M14 9L17 12L14 15M7 6V18",
        "balancer" => "M2 12H9L15 5H22M18 2L22 5L18 8M9 12L15 19H22M18 16L22 19L18 22",
        "queue" => "M2 6H22M2 18H22M3 9H7V15H3ZM10 9H14V15H10ZM17 9H21V15H17Z",
        "function" => "M17 4Q11 1 10 8L8 17Q7 22 3 20M5 10H14M14 14L21 21M21 14L14 21",
        "bucket" => "M3 5Q12 0 21 5L18 20Q12 23 6 20ZM3 5Q12 10 21 5",
        "container" => "M2 5H22V19H2ZM6 9V15M10 9V15M14 9V15M18 9V15",
        "key" => "M13 8A5 5 0 1 1 3 8A5 5 0 1 1 13 8M12 12L21 21M17 17L20 14",
        "globe" => "M22 12A10 10 0 1 1 2 12A10 10 0 1 1 22 12M2 12H22M12 2Q3 12 12 22Q21 12 12 2",
        "firewall" => "M2 4H22V20H2ZM2 9H22M2 15H22M12 4V9M7 9V15M17 9V15M12 15V20",
        "terminal" => "M2 4H22V20H2ZM6 8L10 12L6 16M13 16H18",
        "cache" => "M14 2L4 14H11L10 22L20 10H13Z",
        "logs" => "M4 3H20V21H4ZM8 8H16M8 12H16M8 16H13",
        _ when name.StartsWith("tabler-", StringComparison.Ordinal) => tabler.Value.GetValueOrDefault(name).Path,
        _ when name.StartsWith("lucide-", StringComparison.Ordinal) => catalog.Value.GetValueOrDefault(name).Path,
        _ => null
    };
}
