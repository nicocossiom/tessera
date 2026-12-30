using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Tessera.Editor;

/// <summary>A value a dialog asks for. With options it is a drop-down list.</summary>
internal sealed record Field(string Label, string Value = "", int Lines = 1, IReadOnlyList<string>? Options = null);

internal sealed record Option(string Text, string Detail = "", string? Image = null);

/// <summary>
/// Prompts open as styled modal dialogs owned by the requesting window.
/// </summary>
internal static class Dialogs
{
    public static Window Window(string title, Control content, double width = 460, double? height = null)
    {
        var v = new Window
        {
            Title = title, Width = width, CanResize = height != null, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = new FontFamily("fonts:Inter#Inter"), FontSize = 13,
        };
        v.Content = content;
        if (height != null) v.Height = height.Value;
        else v.SizeToContent = SizeToContent.Height;

        v.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) v.Close(); };
        return v;
    }

    internal static void Style(Window owner, Window dialog)
    {
        for (Window? parent = owner; parent != null; parent = parent.Owner as Window)
            if (parent is BoardWindow { StyleDialog: { } style }) { style(dialog); return; }
    }

    public static Button Button(string text, Action? action = null, bool primary = false)
    {
        var b = new Button { Content = text, Classes = { "dialog-action" }, CornerRadius = new(8), Padding = new(14, 8), MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        if (primary) b.Classes.Add("primary");
        if (action != null) b.Click += (_, _) => action();
        return b;
    }

    public static WrapPanel Footer(params Control[] buttons)
    {
        var p = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        p.Children.AddRange(buttons);
        return p;
    }

    public static TextBlock Text(string text, string className = "")
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        if (className.Length > 0) t.Classes.AddRange(className.Split(' '));
        return t;
    }

    public static async Task<string[]?> Ask(Window owner, string title, string accept, params Field[] fields)
    {
        var list = new StackPanel { Spacing = 10 };
        var values = new List<Func<string>>();
        Control? first = null;
        foreach (var c in fields)
        {
            var group = new StackPanel { Spacing = 4 };
            group.Children.Add(Text(c.Label, "muted small"));
            Control entry;
            if (c.Options != null)
            {
                var combo = new ComboBox { ItemsSource = c.Options, SelectedItem = c.Value, HorizontalAlignment = HorizontalAlignment.Stretch };
                values.Add(() => combo.SelectedItem as string ?? "");
                entry = combo;
            }
            else
            {
                var box = new TextBox { Text = c.Value, AcceptsReturn = c.Lines > 1, TextWrapping = c.Lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap };
                if (c.Lines > 1) box.Height = 20 * c.Lines + 16;
                values.Add(() => box.Text?.Replace("\r\n", "\n") ?? "");
                entry = box;
            }
            Avalonia.Automation.AutomationProperties.SetName(entry, c.Label);
            if (first == null) entry.Name = "PromptInput";
            first ??= entry;
            group.Children.Add(entry);
            list.Children.Add(group);
        }
        OverlaySurface v = null!;
        string[]? result = null;
        var ok = Button(accept, () => { result = values.Select(f => f()).ToArray(); v.Close(); }, true);
        ok.Name = "Accept";
        ok.IsDefault = true;
        var root = new StackPanel { Margin = new Thickness(20), Spacing = 16 };
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 560 });
        root.Children.Add(Footer(Button(EditorDefaults.Label("Common_Cancel"), () => v.Close()), ok));
        v = new OverlaySurface(owner, title, 460);
        await v.Show(root, first, modal: true);
        return result;
    }

    /// <summary>Asks for confirmation; <paramref name="cancel"/> is the text of the cancel button ("Cancel" if null).</summary>
    public static async Task<bool> Confirm(Window owner, string title, string message, string accept, string? cancel = null)
    {
        var accepted = false;
        OverlaySurface v = null!;
        var root = new StackPanel { Margin = new Thickness(20), Spacing = 16 };
        root.Children.Add(new ScrollViewer { Content = Text(message), MaxHeight = 420 });
        var ok = Button(accept, () => { accepted = true; v.Close(); }, true);
        ok.Name = "Accept";
        root.Children.Add(Footer(Button(cancel ?? EditorDefaults.Label("Common_Cancel"), () => v.Close()), ok));
        v = new OverlaySurface(owner, title, 460);
        await v.Show(root, modal: true);
        return accepted;
    }

    internal enum Decision { Cancel, Discard, Save }

    internal static Task<Decision> Unsaved(Window owner)
    {
        bool es = EditorDefaults.Language == "es";
        var panel = new StackPanel { Margin = new(24), Spacing = 18 };
        var dialog = Window(es ? "Cambios sin guardar" : "Unsaved changes", panel);
        dialog.RequestedThemeVariant = owner.ActualThemeVariant;
        dialog.Background = owner.Background;
        dialog.Foreground = owner.Foreground;
        var heading = Text(es ? "¿Guardar el diagrama antes de cerrar?" : "Save Untitled before closing?");
        heading.FontSize = 19;
        heading.FontWeight = FontWeight.SemiBold;
        panel.Children.Add(heading);
        panel.Children.Add(Text(es ? "Si descartas los cambios, se perderán." : "Discarding will permanently remove your changes."));
        var save = Button(EditorDefaults.Label("Common_Save"), () => dialog.Close(Decision.Save), true);
        save.IsDefault = true;
        if (owner.Resources.TryGetValue("Action", out var accent) && accent is IBrush brush)
            save.Background = brush;
        if (owner.Resources.TryGetValue("OnAction", out var ink) && ink is IBrush foreground)
            save.Foreground = foreground;
        panel.Children.Add(Footer(Button(es ? "Descartar" : "Discard", () => dialog.Close(Decision.Discard)),
            Button(EditorDefaults.Label("Common_Cancel"), () => dialog.Close()), save));
        Style(owner, dialog);
        return dialog.ShowDialog<Decision>(owner);
    }

    public static async Task Warn(Window owner, string title, string message)
    {
        OverlaySurface v = null!;
        var root = new StackPanel { Margin = new Thickness(20), Spacing = 16 };
        root.Children.Add(new ScrollViewer { Content = new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, MaxHeight = 420 });
        root.Children.Add(Footer(Button(EditorDefaults.Label("Common_Close"), () => v.Close(), true)));
        v = new OverlaySurface(owner, title, 460);
        await v.Show(root, modal: true);
    }

    /// <summary>Choose an item from a list, with its thumbnail if it has one. Returns the index or -1.</summary>
    public static async Task<int> Choose(Window owner, string title, string accept, IReadOnlyList<Option> options)
    {
        var chosen = -1;
        OverlaySurface v = null!;
        var list = new ListBox { Name = "PromptOptions" };
        foreach (var o in options)
        {
            var row = new DockPanel();
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(Text(o.Text));
            if (o.Detail.Length > 0) texts.Children.Add(Text(o.Detail, "muted small"));
            row.Children.Add(texts);
            var item = new ListBoxItem { Content = row, Tag = (o.Text + " " + o.Detail).ToLowerInvariant() };
            Avalonia.Automation.AutomationProperties.SetName(item, $"{o.Text} {o.Detail}".TrimEnd());
            list.Items.Add(item);
        }
        var search = new TextBox { PlaceholderText = EditorDefaults.Label("Common_Search") };
        Avalonia.Automation.AutomationProperties.SetName(search, EditorDefaults.Label("Common_Search"));
        void Accept()
        {
            if (list.SelectedItem is not ListBoxItem { IsVisible: true }) return;
            chosen = list.SelectedIndex;
            v.Close();
        }
        var ok = Button(accept, Accept, true);
        ok.IsEnabled = false;
        list.SelectionChanged += (_, _) => ok.IsEnabled = list.SelectedItem is ListBoxItem { IsVisible: true };
        search.TextChanged += (_, _) =>
        {
            var query = (search.Text ?? "").ToLowerInvariant();
            foreach (var i in list.Items.Cast<ListBoxItem>()) i.IsVisible = ((string)i.Tag!).Contains(query);
            if (list.SelectedItem is ListBoxItem { IsVisible: false }) list.SelectedIndex = -1;
        };
        list.DoubleTapped += (_, _) => Accept();
        ok.Name = "Accept";
        ok.IsDefault = true;
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(search, Dock.Top);
        var footer = Footer(Button(EditorDefaults.Label("Common_Cancel"), () => v.Close()), ok);
        footer.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(search);
        root.Children.Add(footer);
        list.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(list);
        v = new OverlaySurface(owner, title, 640, 560);
        await v.Show(root, search, modal: true);
        return chosen;
    }

    sealed class OverlaySurface(Window owner, string title, double width, double? height = null)
    {
        Window? dialog;
        public void Close() => dialog?.Close();
        public Task Show(Control content, Control? focus = null, bool modal = true)
        {
            dialog = Window(title, content, width, height);
            Style(owner, dialog);
            dialog.Opened += (_, _) => focus?.Focus();
            return dialog.ShowDialog(owner);
        }
    }
}
