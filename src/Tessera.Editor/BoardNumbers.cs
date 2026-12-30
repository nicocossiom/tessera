using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Tessera.Editor;

public partial class BoardWindow
{
    static NumericUpDown Number(string name, int value, int min, int max, double width, Action<int> change, string? label = null) =>
        Spinner(name, value, min, max, width, 1, n => change((int)n), label);

    static NumericUpDown Spinner(string name, decimal value, decimal min, decimal max, double width, decimal increment, Action<decimal> change, string? label = null)
    {
        var input = new NumericUpDown
        {
            FocusAdorner = null, Name = name, Width = width, Height = 34, MinWidth = 0, MinHeight = 0, Minimum = min, Maximum = max,
            Increment = increment, FormatString = increment == 1 ? "0" : "0.0", Value = value,
            ClipValueToMinMax = true, VerticalAlignment = VerticalAlignment.Center
        };
        input.Template = new FuncControlTemplate<NumericUpDown>((field, scope) =>
        {
            var grid = new Grid { ColumnDefinitions = new("Auto,*,Auto") };
            var shell = new Border { Child = grid, CornerRadius = new(7), BorderThickness = new(1) };
            shell.Bind(Border.BackgroundProperty, shell.GetResourceObservable("CaptionHover"));
            var editor = new TextBox
            {
                Name = "PART_TextBox", MinHeight = 0, MinWidth = 0, FontSize = 14,
                VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new(0),
                Padding = new(label == null ? 9 : 3, 0, 0, 0), Background = Brushes.Transparent
            };
            editor.FocusAdorner = null;
            editor.Template = new FuncControlTemplate<TextBox>((box, names) =>
            {
                var presenter = new TextPresenter { Name = "PART_TextPresenter", VerticalAlignment = VerticalAlignment.Center,
                    Cursor = new Cursor(StandardCursorType.Ibeam), Background = Brushes.Transparent };
                presenter.Bind(TextPresenter.TextProperty, box.GetObservable(TextBox.TextProperty));
                presenter.Bind(TextPresenter.CaretIndexProperty, box.GetObservable(TextBox.CaretIndexProperty));
                presenter.Bind(TextPresenter.SelectionStartProperty, box.GetObservable(TextBox.SelectionStartProperty));
                presenter.Bind(TextPresenter.SelectionEndProperty, box.GetObservable(TextBox.SelectionEndProperty));
                presenter.Bind(TextPresenter.SelectionBrushProperty, box.GetObservable(TextBox.SelectionBrushProperty));
                presenter.Bind(TextPresenter.SelectionForegroundBrushProperty, box.GetObservable(TextBox.SelectionForegroundBrushProperty));
                presenter.Bind(TextPresenter.CaretBrushProperty, box.GetObservable(TextBox.CaretBrushProperty));
                presenter.Bind(TextPresenter.ShowSelectionHighlightProperty, box.GetObservable(IsFocusedProperty));
                names.Register(presenter.Name, presenter);
                return new Border { Child = presenter, Padding = box.Padding, ClipToBounds = true };
            });
            scope.Register(editor.Name, editor);
            editor.Bind(TextBox.TextProperty, new Binding(nameof(NumericUpDown.Text)) { Source = field, Mode = BindingMode.TwoWay });
            Grid.SetColumn(editor, 1);
            grid.Children.Add(editor);
            if (label != null)
            {
                var tag = new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new(9, 0, 3, 0), MinWidth = 16 };
                tag.Bind(TextBlock.ForegroundProperty, tag.GetResourceObservable("Muted"));
                grid.Children.Add(tag);
            }
            var arrows = new StackPanel { Width = 24, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(arrows, 2);
            grid.Children.Add(arrows);
            void Highlight()
            {
                arrows.Opacity = field.IsPointerOver || field.IsKeyboardFocusWithin ? 1 : 0;
                shell.BorderBrush = field.IsKeyboardFocusWithin ? editor.Foreground :
                    field.IsPointerOver ? Brush.Parse("#55888888") : Brushes.Transparent;
            }
            field.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty) Highlight();
            };
            Highlight();
            void Step(int direction)
            {
                field.Value = Math.Clamp((field.Value ?? value) + direction * field.Increment, field.Minimum, field.Maximum);
            }
            foreach (var direction in new[] { 1, -1 })
            {
                var step = new RepeatButton
                {
                    Focusable = false, Padding = new(0), MinHeight = 0, MinWidth = 0, Height = 16, Width = 24,
                    Template = new FuncControlTemplate<RepeatButton>((button, _) =>
                    {
                        var chevron = new Avalonia.Controls.Shapes.Path
                        {
                            Width = 10, Height = 6, StrokeThickness = 1.5, StrokeLineCap = PenLineCap.Round,
                            StrokeJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Data = Geometry.Parse(direction > 0 ? "M1 5L5 1L9 5" : "M1 1L5 5L9 1")
                        };
                        chevron.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, chevron.GetResourceObservable("Ink"));
                        var hit = new Border { Child = chevron, Background = Brushes.Transparent, CornerRadius = new(5) };
                        button.PointerEntered += (_, _) => hit.Background = Brush.Parse("#30888888");
                        button.PointerExited += (_, _) => hit.Background = Brushes.Transparent;
                        return hit;
                    })
                };
                Avalonia.Automation.AutomationProperties.SetName(step, direction > 0 ? T("Increase", "Aumentar") : T("Decrease", "Disminuir"));
                step.Click += (_, _) => Step(direction);
                arrows.Children.Add(step);
            }
            editor.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key is not (Key.Up or Key.Down)) return;
                Step((e.Key == Key.Up ? 1 : -1) * (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1));
                e.Handled = true;
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            return shell;
        });
        input.ValueChanged += (_, e) => { if (e.NewValue is decimal n && n >= min && n <= max) change(n); };
        return input;
    }
}
