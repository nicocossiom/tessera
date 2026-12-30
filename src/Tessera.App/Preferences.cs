using System.Text.Json;
using System.ComponentModel;
using Tessera.Editor;

namespace Tessera.App;

internal sealed class Preferences : IBoardPreferences, INotifyPropertyChanged
{
    static string FileName => Path.Combine(EditorDefaults.DataDirectory, "preferences.json");
    public event PropertyChangedEventHandler? PropertyChanged;
    string theme = "System", gridStyle = "Mosaic", icon = "Mosaic";
    bool roundedCorner = true;
    int iconSize = 36, barHeight = 30;
    string? accent;
    public string? Accent
    {
        get => accent;
        set
        {
            if (value == accent || value != null && (value.Length != 7 || !Avalonia.Media.Color.TryParse(value, out _))) return;
            accent = value;
            PropertyChanged?.Invoke(this, new(nameof(Accent)));
        }
    }
    public int BarHeight
    {
        get => barHeight;
        set
        {
            value = Math.Clamp(value, 28, 44);
            if (value == barHeight) return;
            barHeight = value;
            PropertyChanged?.Invoke(this, new(nameof(BarHeight)));
        }
    }
    public bool RoundedCorner
    {
        get => roundedCorner;
        set
        {
            if (roundedCorner == value) return;
            roundedCorner = value;
            PropertyChanged?.Invoke(this, new(nameof(RoundedCorner)));
        }
    }
    public int IconSize
    {
        get => iconSize;
        set
        {
            value = Math.Clamp(value, 24, 48);
            if (iconSize == value) return;
            iconSize = value;
            PropertyChanged?.Invoke(this, new(nameof(IconSize)));
        }
    }
    public string Icon
    {
        get => icon;
        set
        {
            if (value is not ("Mosaic" or "T") || icon == value) return;
            icon = value;
            PropertyChanged?.Invoke(this, new(nameof(Icon)));
        }
    }
    public string Theme
    {
        get => theme;
        set
        {
            if (value == null || theme == value) return;
            theme = value;
            PropertyChanged?.Invoke(this, new(nameof(Theme)));
        }
    }
    public string GridStyle
    {
        get => gridStyle;
        set
        {
            if (value is not ("Mosaic" or "Dots") || gridStyle == value) return;
            gridStyle = value;
            PropertyChanged?.Invoke(this, new(nameof(GridStyle)));
        }
    }
    public List<string> Recent { get; set; } = [];
    public string BoardAppearance { get; set; } = "auto";
    public string? BoardLightBackground { get; set; }
    public string? BoardDarkBackground { get; set; }
    public bool BoardGrid { get; set; } = true;
    public bool BoardMinimap { get; set; } = true;
    public Dictionary<string, string> CustomAccents { get; set; } = [];

    public static Preferences Load()
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(EditorDefaults.DataDirectory);
            File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(this));
            File.Move(FileName + ".tmp", FileName, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
        }
    }
}
