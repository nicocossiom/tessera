using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Platform.Storage;
using Tessera.Canvas;

namespace Tessera.Editor;

public sealed class BoardFonts(string directory)
{
    sealed class LocalCollection : FontCollectionBase
    {
        public override Uri Key { get; } = new("fonts:studio" + Guid.NewGuid().ToString("N"));
    }
    readonly Dictionary<string, (string File, LocalCollection Fonts, FontFamily Family)> custom = new(StringComparer.OrdinalIgnoreCase);
    public IEnumerable<string> Names => custom.Keys;
    public bool Custom(string name) => custom.ContainsKey(name);
    public FontFamily Resolve(string name) => custom.TryGetValue(name, out var item) ? item.Family : new FontFamily(name);
    public void Load()
    {
        if (!Directory.Exists(directory)) return;
        foreach (var file in Directory.EnumerateFiles(directory, "*.font"))
            try { Register(file, false); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }
    public string Register(string source, bool copy = true)
    {
        if (new FileInfo(source).Length is <= 0 or > 32000000) throw new InvalidDataException(Path.GetFileName(source));
        var collection = new LocalCollection();
        using var buffer = new MemoryStream(File.ReadAllBytes(source));
        if (!collection.TryAddGlyphTypeface(buffer, out var face) || !Card.ValidFont(face.FamilyName))
            throw new InvalidDataException(Path.GetFileName(source));
        var name = face.FamilyName;
        if (custom.ContainsKey(name)) return name;
        if (copy)
        {
            Directory.CreateDirectory(directory);
            source = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".font");
            File.WriteAllBytes(source, buffer.ToArray());
        }
        FontManager.Current.AddFontCollection(collection);
        custom[name] = (source, collection, new FontFamily(collection.Key + "#" + name));
        return name;
    }
    public void Remove(string name)
    {
        if (!custom.TryGetValue(name, out var item)) return;
        File.Delete(item.File);
        custom.Remove(name);
        FontManager.Current.RemoveFontCollection(item.Fonts.Key);
    }
}

public partial class BoardWindow
{
    static readonly Lazy<BoardFonts> FontLibrary = new(() =>
    {
        var fonts = new BoardFonts(Path.Combine(EditorDefaults.DataDirectory, "BoardFonts"));
        fonts.Load();
        return fonts;
    });

    void FontPicker(StackPanel row, BoardView view, Card card)
    {
        var library = FontLibrary.Value;
        TextBlock Preview(string name) => new() { Text = name, FontFamily = library.Resolve(name), FontSize = 15,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var button = ActionItem(row, Preview(card.Font), T("Font family", "Tipo de letra"), () => { }, "BoardFont");
        button.Width = 132;
        var popup = new Flyout();
        button.Flyout = popup;
        popup.Opening += (_, _) =>
        {
            var panel = new StackPanel { Width = 246, Spacing = 5 };
            var filter = new TextBox { PlaceholderText = T("Search fonts", "Buscar fuentes"), Name = "FontSearch" };
            panel.Children.Add(filter);
            var results = new StackPanel();
            panel.Children.Add(new ScrollViewer { Content = results, MaxHeight = 264 });
            void Choose(string name)
            {
                popup.Hide();
                if (view.StyleTarget?.Id != card.Id) return;
                button.Content = Preview(name);
                view.RefreshFonts();
                Live(() => view.SetStyle("font", name));
            }
            string[] common = ["Segoe Print", "Ink Free", "Segoe Script", "Lucida Handwriting", "Segoe UI", "Arial", "Georgia", "Consolas", "Verdana", "Calibri", "Cambria", "Courier New", "Times New Roman", "Comic Sans MS", "Trebuchet MS"];
            var all = library.Names.Concat(common).Concat(FontManager.Current.SystemFonts.Select(f => f.Name).Where(Card.ValidFont).Order()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            void Refresh()
            {
                results.Children.Clear();
                int shown = 0;
                foreach (var name in all.Where(n => n.Contains(filter.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)))
                {
                    if (shown++ >= 40) { results.Children.Add(new TextBlock { Text = T("Search to narrow results", "Busca para filtrar resultados"), Opacity = .65 }); break; }
                    var line = Row(); results.Children.Add(line);
                    var item = ActionItem(line, Preview(name), name, () => Choose(name));
                    item.Width = 190; item.HorizontalContentAlignment = HorizontalAlignment.Left;
                    item.Classes.Set("format-active", name == view.StyleTarget?.Font);
                    if (library.Custom(name))
                        ActionItem(line, Glyph("lucide-trash-2"), T("Remove font", "Quitar fuente"), async () =>
                        {
                            popup.Hide();
                            if (!await Dialogs.Confirm(this, name, T("Remove this installed font? Documents keep the font name.", "¿Quitar esta fuente instalada? Los documentos conservan el nombre."), T("Remove", "Quitar"))) return;
                            try { library.Remove(name); view.RefreshFonts(); button.Content = Preview(view.StyleTarget?.Font ?? card.Font); }
                            catch (Exception ex) { await Dialogs.Warn(this, name, ex.Message); }
                        });
                }
            }
            filter.TextChanged += (_, _) => Refresh();
            Refresh();
            ActionItem(panel, GlyphWith("plus", T("Add font…", "Añadir fuente…")), "TTF / OTF", async () =>
            {
                popup.Hide();
                var files = await StorageProvider.OpenFilePickerAsync(new() { FileTypeFilter = [new FilePickerFileType("TrueType / OpenType") { Patterns = ["*.ttf", "*.otf"] }] });
                if (files.FirstOrDefault()?.TryGetLocalPath() is not string path) return;
                try { Choose(library.Register(path)); }
                catch (Exception ex) { await Dialogs.Warn(this, T("Font", "Fuente"), ex.Message); }
            }, "AddBoardFont");
            popup.Content = panel;
        };
        popup.Closed += (_, _) => popup.Content = null;
    }
}
