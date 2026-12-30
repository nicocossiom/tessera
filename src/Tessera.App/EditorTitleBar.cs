using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Tessera.Editor;

namespace Tessera.App;

internal sealed class EditorTitleBar : Panel
{
    internal const int BarHeight = 30;
    internal BoardHeader Slots { get; }
    internal Control DragArea { get; } = new TitleSurface { Name = "TitleDrag" };

    // Only outline the exposed part of the icon corner below the title bar.
    sealed class TitleSurface : Control
    {
        static readonly StyledProperty<IBrush?> FillProperty = Panel.BackgroundProperty.AddOwner<TitleSurface>();
        static readonly StyledProperty<IBrush?> LineProperty = Border.BorderBrushProperty.AddOwner<TitleSurface>();

        static TitleSurface() => AffectsRender<TitleSurface>(FillProperty, LineProperty);

        public TitleSurface()
        {
            this.Bind(FillProperty, this.GetResourceObservable("Panel"));
            this.Bind(LineProperty, this.GetResourceObservable("Line"));
        }

        public double RowHeight { get; set; } = BarHeight;
        public double CornerWidth { get; set; } = 52;
        public override void Render(DrawingContext context)
        {
            double top = RowHeight - .5, bottom = Bounds.Height - .5;
            var outline = new StreamGeometry();
            using (var path = outline.Open())
            {
                path.BeginFigure(new(-1, -1), true);
                path.LineTo(new(-1, bottom));
                if (bottom > top)
                {
                    double right = CornerWidth - .5;
                    double ease = Math.Min(3, (bottom - top) / 4);
                    double radius = Math.Min(15, bottom - top - ease);
                    path.LineTo(new(right - radius, bottom));
                    path.ArcTo(new(right, bottom - radius), new(radius, radius), 0, false, SweepDirection.CounterClockwise);
                    path.LineTo(new(right, top + ease));
                    path.ArcTo(new(right + ease, top), new(ease, ease), 0, false, SweepDirection.Clockwise);
                }
                path.LineTo(new(Bounds.Width + 1, top));
                path.LineTo(new(Bounds.Width + 1, -1));
                path.EndFigure(true);
            }
            context.DrawGeometry(GetValue(FillProperty), new Pen(GetValue(LineProperty), 1), outline);
        }
    }

    static StackPanel Row() => new() { Orientation = Orientation.Horizontal, Height = BarHeight - 1, VerticalAlignment = VerticalAlignment.Top };
    readonly StackPanel document = Row(), actions = Row();
    internal StackPanel Captions { get; } = Row();
    readonly Border corner = new()
    {
        Name = "IconCorner", IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
    };

    readonly Border center;
    readonly StackPanel right;
    internal EditorTitleBar()
    {
        Name = "EditorTitleBar";
        VerticalAlignment = VerticalAlignment.Top;
        var title = new TextBlock
        {
            Name = "DocumentName", HorizontalAlignment = HorizontalAlignment.Center,
            FontSize = 12, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
        // Equal margins keep the document centered regardless of the left and right command widths.
        center = new Border
        {
            Height = BarHeight - 1, VerticalAlignment = VerticalAlignment.Top, Margin = new(204, 0),
            Child = title, IsHitTestVisible = false
        };
        Slots = new BoardHeader(this, BarHeight, document, actions, title);
        document.HorizontalAlignment = HorizontalAlignment.Left;
        right = Row();
        right.HorizontalAlignment = HorizontalAlignment.Right;
        right.Children.Add(actions);
        right.Children.Add(Divider());
        right.Children.Add(Captions);
        Children.Add(DragArea);
        Children.Add(corner);
        Children.Add(document);
        Children.Add(center);
        Children.Add(right);
    }

    static Border Divider()
    {
        var line = new Border { Width = 1, Height = 15, Margin = new(5, 0), VerticalAlignment = VerticalAlignment.Center };
        line.Bind(Border.BackgroundProperty, line.GetResourceObservable("Line"));
        return line;
    }

    internal void Attach(BoardWindow owner, Preferences preferences)
    {
        var mark = Chrome.Mark(owner, preferences.IconSize);
        mark.Name = "TitleIcon";
        mark.IsHitTestVisible = false;
        corner.Child = mark;
        document.Children.Insert(1, Divider());
        document.Children.Insert(4, Divider());
        var commands = document.Children.Concat(actions.Children).OfType<Button>().ToArray();
        foreach (var b in commands)
        {
            b.MinWidth = b.MinHeight = 0;
            b.Padding = new(0);
            b.CornerRadius = new(4);
            b.VerticalContentAlignment = VerticalAlignment.Center;
            WindowDecorationProperties.SetElementRole(b, WindowDecorationsElementRole.User);
        }
        void LayoutIcon()
        {
            bool rounded = preferences.RoundedCorner;
            int height = preferences.BarHeight;
            mark.Width = mark.Height = rounded ? preferences.IconSize : height - 9;
            corner.Height = rounded ? Math.Max(height + 12, preferences.IconSize + 10) : height;
            corner.Width = rounded ? preferences.IconSize + 16 : height + 6;
            var surface = (TitleSurface)DragArea;
            surface.RowHeight = height;
            surface.CornerWidth = corner.Width;
            surface.InvalidateVisual();
            center.Height = right.Height = document.Height = actions.Height = Captions.Height = height - 1;
            center.Margin = new(Math.Max(204, corner.Width + height * 5 + 30), 0);
            double scale = (double)height / BarHeight;
            foreach (var button in commands)
            {
                button.Width = height;
                button.Height = height - 1;
                if (button.Content is Viewbox icon)
                    icon.Width = icon.Height = Math.Round((button.Name switch
                    {
                        "BoardMenu" => 23,
                        "BoardUndo" or "BoardRedo" => 19,
                        "BoardFocus" => 17,
                        _ => 21
                    }) * scale);
            }
            foreach (var button in Captions.Children.OfType<Button>()) button.Height = height - 1;
            document.Margin = new(corner.Width, 0, 0, 0);
            Slots.Resize(height, corner.Height);
        }
        LayoutIcon();
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(Preferences.IconSize) or nameof(Preferences.RoundedCorner) or nameof(Preferences.BarHeight)) LayoutIcon();
        }
        preferences.PropertyChanged += Changed;
        owner.Closed += (_, _) => preferences.PropertyChanged -= Changed;
    }
}
