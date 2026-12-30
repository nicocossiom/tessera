global using Tessera.Exchange;
using Avalonia.Controls;
using Avalonia.Media;

namespace Tessera.Editor;

public interface IBoardPreferences
{
    string BoardAppearance { get; set; }
    string? BoardLightBackground { get; set; }
    string? BoardDarkBackground { get; set; }
    bool BoardGrid { get; set; }
    bool BoardMinimap { get; set; }
    Dictionary<string, string> CustomAccents { get; }
    void Save();
}

public static class EditorDefaults
{
    public static string Language { get; set; } = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    public static string DataDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tessera");
    internal static string Label(string key) => (key, Language) switch
    {
        ("Common_Cancel", "es") => "Cancelar",
        ("Common_Close", "es") => "Cerrar",
        ("Common_Save", "es") => "Guardar",
        ("Common_Search", "es") => "Buscar",
        ("Settings_ColorName", "es") => "Nombre del color",
        ("Settings_ColorName", _) => "Color name",
        _ => key.Split('_')[^1]
    };
}

internal static class Themes
{
    public static bool IsColour(string value) => value.Length == 7 && value[0] == '#' && Color.TryParse(value, out _);
    public static void Populate(IResourceDictionary resources, bool dark)
    {
        void Brush(string key, string light, string night) => resources[key] = SolidColorBrush.Parse(dark ? night : light);
        Brush("Panel", "#FAFAFC", "#25272D");
        Brush("Canvas", "#FFFFFF", "#1C1D22");
        Brush("Ink", "#20232B", "#F8F9FB");
        Brush("Muted", "#555965", "#B6BBC7");
        Brush("Line", "#DADDE5", "#424652");
        Brush("CaptionHover", "#EBEDF4", "#393D48");
    }
}
