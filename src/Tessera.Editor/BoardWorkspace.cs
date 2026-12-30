using Tessera.Symbols;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Tessera.Canvas;
using Avalonia.Interactivity;

namespace Tessera.Editor;

public partial class BoardWindow
{
    static StackPanel Row() => new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    static Button ActionItem(Panel parent, object content, string tip, Action run, string? name = null)
    {
        var b = new Button
        {
            Content = content,
            Name = name,
            Height = 36,
            MinWidth = 36,
            Padding = new Thickness(7, 3),
            CornerRadius = new(8),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Classes = { "tool" }
        };
        AutomationProperties.SetName(b, tip);
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => run();
        parent.Children.Add(b);
        return b;
    }

    public void SetAccent(Color color) => documentView.SetAccent(color);
    public Action? OpenDiagram { get; set; }
    public Action<Func<Control>>? ShowAppearance { get; set; }
    public Action<Window>? StyleDialog { get; set; }

    public bool TileGrid
    {
        get => documentView.TileGrid;
        set => documentView.TileGrid = value;
    }

    public Func<string, string>? FormatTitle { get; set; }

    Control Workspace(BoardView view, Board board, BoardFiles files, Action<bool> copy, Action pickImage, string title, BoardHeader? header)
    {
        var root = new Panel { Children = { view } };
        var overlay = new Panel();
        root.Children.Add(overlay);
        Border Island(Control content, HorizontalAlignment x, VerticalAlignment y, Thickness margin)
        {
            var border = new Border
            {
                Child = content,
                HorizontalAlignment = x,
                VerticalAlignment = y,
                Margin = margin,
                BorderThickness = new(1),
                CornerRadius = new(14),
                Padding = new(6),
                BoxShadow = BoxShadows.Parse("0 2 0 0 #160D1933")
            };
            border.Bind(Border.BackgroundProperty, border.GetResourceObservable("Panel"));
            border.Bind(Border.BorderBrushProperty, border.GetResourceObservable("Line"));
            overlay.Children.Add(border);
            return border;
        }
        var doc = header?.Document ?? Row();
        var dock = Row(); var nav = Row(); var rail = new StackPanel { Spacing = 2 };
        if (header == null) Island(doc, HorizontalAlignment.Left, VerticalAlignment.Top, new(16));
        else
        {
            view.Margin = new(0, header.RowHeight, 0, 0);
            view.ClipToBounds = true;
        }
        double leftTop = header == null ? 82 : header.RowHeight + 32;
        double rightTop = header == null ? 82 : header.RowHeight + 12;
        var tools = Island(dock, HorizontalAlignment.Center, VerticalAlignment.Bottom, new(0, 0, 0, 16));
        tools.Name = "DrawingTools";
        var zoomPanel = Island(nav, HorizontalAlignment.Left, VerticalAlignment.Bottom, new(16));
        zoomPanel.Name = "ZoomPanel";
        nav.Spacing = 0;
        var map = view.CreateMap();
        map.HorizontalAlignment = HorizontalAlignment.Right;
        map.VerticalAlignment = VerticalAlignment.Bottom;
        map.Margin = new(16);
        overlay.Children.Add(map);
        map.IsVisible = boardPreferences?.BoardMinimap ?? true;
        var side = header == null ? Island(rail, HorizontalAlignment.Left, VerticalAlignment.Top, new(16, leftTop, 0, 0)) : null;
        var quick = Row();
        var context = Island(quick, HorizontalAlignment.Center, VerticalAlignment.Top, new(0, 82, 0, 0));
        var hint = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0) };
        var hintRow = Row(); hintRow.Children.Add(hint);
        view.FrameTitle = T("Frame", "Marco");
        var penTools = Row();
        hintRow.Children.Add(penTools);
        var penChip = Chip(view.DrawingColor);
        var chooseInk = ActionItem(penTools, penChip, T("Ink color", "Color de tinta"), () => { }, "PenColor");
        var inkPicker = new Flyout();
        chooseInk.Flyout = inkPicker;
        inkPicker.Opening += (_, _) =>
        {
            var panel = new StackPanel { Width = 224, Spacing = 8 };
            var colors = new WrapPanel { Width = 224 };
            panel.Children.Add(colors);
            var custom = new TextBox { Text = view.DrawingColor, MaxLength = 7, PlaceholderText = "#RRGGBB" };
            panel.Children.Add(custom);
            void Set(string value)
            {
                if (view.Tool == Tool.Bucket) view.BucketColor = value; else if (view.Tool == Tool.Highlighter) view.HighlighterColor = value; else view.PenColor = value;
                penChip.Background = Brush.Parse(value);
            }
            foreach (var value in BoardColors(view, view.Tool == Tool.Bucket))
            {
                var swatch = ActionItem(colors, Chip(value), SavedColors.GetValueOrDefault(value, value), () => { Set(value); inkPicker.Hide(); });
                swatch.Width = swatch.MinWidth = swatch.Height = 28; swatch.Padding = new(3);
            }
            custom.TextChanged += (_, _) => { if (custom.Text is { Length: 7 } value && value.StartsWith('#') && Color.TryParse(value, out _)) Set(value); };
            CustomColor(colors, "InkPicker", () => view.DrawingColor, color => { Set(color); inkPicker.Hide(); });
            inkPicker.Content = panel;
        };
        var thickness = Number("PenWidth", view.PenWidth, 1, 12, 88, value =>
        {
            if (view.Tool == Tool.Highlighter) view.HighlighterWidth = value;
            else view.PenWidth = value;
        });
        penTools.Children.Add(thickness);
        var ends = Endings(view, true);
        penTools.Children.Add(ends);
        var styles = StrokeOptions(view.StrokeStyle, style => { view.StrokeStyle = style; view.Focus(); });
        penTools.Children.Add(styles);
        var smooth = ActionItem(penTools, Glyph("stabilize"), T("Smooth handwriting", "Suavizar escritura"), () => view.Stabilize = !view.Stabilize, "PenSmooth");
        var pressure = ActionItem(penTools, Glyph("pressure"), T("Pen pressure", "Presión del lápiz"), () => view.PressureEnabled = !view.PressureEnabled, "PenPressure");
        var finger = ActionItem(penTools, Glyph("Pan"), T("Draw with touch · turn off to pan with a finger", "Dibujar con el dedo · desactivar para desplazar"), () => view.DrawWithTouch = !view.DrawWithTouch, "DrawWithTouch");
        finger.Classes.Set("format-active", view.DrawWithTouch);
        finger.Click += (_, _) => finger.Classes.Set("format-active", view.DrawWithTouch);
        smooth.Classes.Add("format-active"); pressure.Classes.Add("format-active");
        smooth.Click += (_, _) => smooth.Classes.Set("format-active", view.Stabilize);
        pressure.Click += (_, _) => pressure.Classes.Set("format-active", view.PressureEnabled);
        ActionItem(hintRow, "Esc", T("Select", "Seleccionar"), () => { view.Tool = Tool.Select; view.Focus(); });
        var toolHint = Island(hintRow, HorizontalAlignment.Center, VerticalAlignment.Bottom, new(0, 0, 0, 80));
        var props = new StackPanel { Width = 218, Spacing = 8, Margin = new(8) };
        var inspector = Island(new ScrollViewer { Content = props }, HorizontalAlignment.Right, VerticalAlignment.Top, new(0, rightTop, 16, 85));
        inspector.Margin = new(0, rightTop, 16, map.IsVisible ? 155 : 85);
        var listing = new StackPanel { Width = 218, Spacing = 6, Margin = new(8) };
        var left = Island(listing, HorizontalAlignment.Left, VerticalAlignment.Top, new(16, leftTop, 0, 86));
        var shapes = new WrapPanel { Width = 168, Margin = new(5) };
        var geometry = Island(shapes, HorizontalAlignment.Center, VerticalAlignment.Bottom, new(0, 0, 0, 78));
        var menu = new StackPanel { Width = header == null ? 204 : 158, Margin = new(2) };
        var options = Island(new ScrollViewer { Content = menu }, HorizontalAlignment.Left, VerticalAlignment.Top, new(16, 76, 0, 0));
        inspector.IsVisible = left.IsVisible = geometry.IsVisible = options.IsVisible = false;
        void HideMenus() { options.IsVisible = geometry.IsVisible = false; }
        void Insets() => view.SetInsets(header == null && overlay.IsVisible && left.IsVisible ? listing.Width + 54 : 0, overlay.IsVisible && inspector.IsVisible ? 272 : 0);
        bool propertiesPinned = false;
        var offset = new TranslateTransform();
        ScrollViewer? layerScroll = null;
        if (header != null)
        {
            left.Name = "LayersPanel";
            left.RenderTransform = offset;
            left.SizeChanged += (_, _) => MoveLayers(offset.X, offset.Y);
            listing.Margin = new(4);
            listing.Spacing = 4;
        }
        void MoveLayers(double x, double y)
        {
            offset.X = Math.Clamp(x, 0, Math.Max(0, root.Bounds.Width - left.Bounds.Width - 24));
            offset.Y = Math.Clamp(y, 0, Math.Max(0, root.Bounds.Height - left.Margin.Top - left.Margin.Bottom - left.Bounds.Height));
        }
        void DragLayers(Control grip)
        {
            grip.Name = "LayersDrag";
            grip.Cursor = new Cursor(StandardCursorType.SizeAll);
            IPointer? pointer = null;
            Point start = default;
            grip.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
                start = e.GetPosition(root) - new Vector(offset.X, offset.Y);
                pointer = e.Pointer;
                pointer.Capture(grip);
                e.Handled = true;
            };
            grip.PointerMoved += (_, e) =>
            {
                if (pointer != e.Pointer) return;
                var delta = e.GetPosition(root) - start;
                MoveLayers(delta.X, delta.Y);
            };
            grip.PointerReleased += (_, e) => { if (pointer == e.Pointer) e.Pointer.Capture(null); };
            grip.PointerCaptureLost += (_, _) => pointer = null;
        }
        void PositionPanels()
        {
            if (header == null) return;
            double bottom = Math.Max(zoomPanel.Margin.Bottom + 62, map.IsVisible ? map.Margin.Bottom + map.Height + 12 : 0);
            left.Margin = new(12, leftTop, 12, bottom);
            if (layerScroll != null) layerScroll.MaxHeight = Math.Max(0, Bounds.Height - leftTop - bottom - 96);
            MoveLayers(offset.X, offset.Y);
            inspector.Margin = new(0, rightTop, 16, map.IsVisible ? bottom : 85);
        }
        root.SizeChanged += (_, _) => PositionPanels();
        if (header != null) header.LayoutChanged += () =>
        {
            if (overlay.IsVisible) view.Margin = new(0, header.RowHeight, 0, 0);
            rightTop = header.RowHeight + 12;
            leftTop = header.CornerHeight + 10;
            PositionPanels();
        };
        void CloseLeft() { left.IsVisible = false; if (side != null) side.IsVisible = true; Insets(); }
        void HideLeft() { if (side != null) CloseLeft(); }
        void DismissPanels()
        {
            HideMenus();
            if (header != null && !propertiesPinned) inspector.IsVisible = false;
            HideLeft();
            Insets();
        }
        void Mode(Tool mode) { HideMenus(); view.Tool = mode; view.Focus(); }
        Button Icon(Panel panel, string icon, string label, Action action, string? name = null) =>
            ActionItem(panel, Glyph(icon), label, () => { view.Finish(); view.Focus(); action(); }, name);
        void Header(Panel panel, string label, Action close)
        {
            var header = new DockPanel();
            var x = Icon(header, "close", T("Close", "Cerrar"), close);
            DockPanel.SetDock(x, Dock.Right);
            bool movable = side == null && panel == listing;
            if (movable)
            {
                x.Name = "CloseLayers";
                CompactLayerButton(x);
            }
            else if (side == null)
            {
                var pin = Icon(header, "lucide-pin", T("Pin panel", "Fijar panel"), () => { }, "PinProperties");
                DockPanel.SetDock(pin, Dock.Right);
                pin.Classes.Set("format-active", propertiesPinned);
                pin.Click += (_, _) =>
                {
                    propertiesPinned = !propertiesPinned;
                    pin.Classes.Set("format-active", propertiesPinned);
                };
            }
            var caption = new Border { Background = Brushes.Transparent, Child = new TextBlock { Text = label,
                VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold, FontSize = movable ? 14 : 16 } };
            if (movable) DragLayers(caption);
            header.Children.Add(caption);
            panel.Children.Add(header);
        }
        void Entry(Panel p, string glyph, string label, Action run)
        {
            var button = ActionItem(p, GlyphWith(glyph, label), label, () => { HideMenus(); view.Focus(); run(); });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
        }
        var status = header?.Title ?? new TextBlock
        {
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 195,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new(5, 0, 12, 0)
        };
        Icon(doc, "menu", T("Document", "Documento"), () => { HideLeft(); geometry.IsVisible = false; if (options.IsVisible) HideMenus(); else MainMenu(); }, "BoardMenu");
        if (header == null) doc.Children.Add(status);
        void HistoryButtons()
        {
            Icon(doc, "undo", T("Undo", "Deshacer") + " · Ctrl+Z", board.Undo, "BoardUndo");
            Icon(doc, "redo", T("Redo", "Rehacer") + " · Ctrl+Y", board.Redo, "BoardRedo");
        }
        if (header == null) HistoryButtons();
        void MenuItem(string icon, string caption, Action run, string? id = null)
        {
            var action = ActionItem(menu, GlyphWith(icon, caption), caption, run, id);
            if (header != null) { action.Height = 32; action.Padding = new(6, 2); }
            action.HorizontalContentAlignment = HorizontalAlignment.Left;
            action.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        bool gridEnabled = view.ShowGrid;
        void SetGrid(bool enabled)
        {
            gridEnabled = view.ShowGrid = enabled;
            view.InvalidateVisual();
            if (boardPreferences != null) { boardPreferences.BoardGrid = enabled; boardPreferences.Save(); }
        }
        void Appearance()
        {
            if (ShowAppearance != null)
            {
                HideMenus();
                ShowAppearance(() =>
                {
                    var paper = new StackPanel { Width = 236, HorizontalAlignment = HorizontalAlignment.Left, Spacing = 3 };
                    void Refresh()
                    {
                        paper.Children.Clear();
                        CanvasSettings(paper, Refresh);
                    }
                    Refresh();
                    return paper;
                });
                return;
            }
            Submenu(T("Appearance", "Apariencia"));
            CanvasSettings(menu, Appearance);
        }
        void CanvasSettings(StackPanel panel, Action rebuild)
        {
            PaperMenu(panel, view, rebuild, enabled => { SetGrid(enabled); RefreshInspector(); });
            var toggle = new CheckBox { Content = T("Minimap", "Minimapa"), IsChecked = map.IsVisible, Margin = new(6, 0), Name = "PaperMinimap" };
            toggle.IsCheckedChanged += (_, _) =>
            {
                map.IsVisible = toggle.IsChecked == true;
                if (header == null) inspector.Margin = new(0, rightTop, 16, map.IsVisible ? 155 : 85);
                else PositionPanels();
                if (boardPreferences != null) { boardPreferences.BoardMinimap = map.IsVisible; boardPreferences.Save(); }
            };
            panel.Children.Add(toggle);
        }
        void MainMenu()
        {
            if (header != null && doc.TranslatePoint(default, overlay) is { } anchor)
                options.Margin = new(anchor.X, anchor.Y + header.RowHeight + 3, 0, 0);
            menu.Children.Clear();
            options.IsVisible = true;
            if (OpenDiagram != null) MenuItem("lucide-folder-open", T("Open…", "Abrir…"), () => { HideMenus(); OpenDiagram(); }, "BoardOpen");
            MenuItem("lucide-save", T("Save", "Guardar"), () => { HideMenus(); _ = SaveDocumentAsync(); }, "BoardSave");
            MenuItem("export", T("Export…", "Exportar…"), () => SaveOptions(false, null), "BoardExport");
            MenuItem("duplicate", T("Save a copy…", "Guardar copia…"), () => SaveOptions(true, null), "BoardSaveCopy");
            MenuItem("import", T("Import…", "Importar…"), () =>
            {
                Submenu(T("Import", "Importar"));
                MenuItem("file", "JSON Canvas…", () => { HideMenus(); _ = Import(board, view, true); });
                MenuItem("Ink", "tldraw…", () => { HideMenus(); _ = Import(board, view, false, true); });
                MenuItem("Ink", "Excalidraw…", () => { HideMenus(); _ = Import(board, view, false); });
                MenuItem("table", T("SQL schema…", "Esquema SQL…"), () => { HideMenus(); _ = Sql(true, board, view); });
                MenuItem("image", T("Insert images…", "Insertar imágenes…"), () => { HideMenus(); pickImage(); });
            }, "BoardImport");
            menu.Children.Add(new Separator());
            MenuItem("lucide-palette", T("Appearance…", "Apariencia…"), Appearance, "BoardAppearance");
            MenuItem("close", T("Close", "Cerrar"), Close, "BoardClose");
        }
        void Submenu(string name)
        {
            HideLeft(); geometry.IsVisible = false;
            options.IsVisible = true;
            menu.Children.Clear();
            MenuItem("previous", name, MainMenu, "BoardBack");
            menu.Children.Add(new Separator());
        }
        void SaveOptions(bool editable, bool? fixedSelection)
        {
            Submenu(editable ? T("Save a copy", "Guardar copia") : T("Export", "Exportar"));
            bool selection = fixedSelection ?? view.SelectionCount > 0;
            if (fixedSelection == null && view.SelectionCount > 0)
            {
                var scope = new ComboBox { ItemsSource = new[] { T("Selection", "Selección"), T("Whole board", "Toda la pizarra") }, SelectedIndex = 0, Width = menu.Width - 4, Margin = new(2, 6), Name = "BoardExportScope" };
                scope.SelectionChanged += (_, _) => selection = scope.SelectedIndex == 0;
                menu.Children.Add(scope);
            }
            else menu.Children.Add(new TextBlock { Text = selection ? T("Selection", "Selección") : T("Whole board", "Toda la pizarra"), Margin = new(9, 8), Opacity = .7 });
            if (editable) MenuItem("file", "JSON Canvas…", () => { HideMenus(); copy(selection); });
            else
            {
                MenuItem("Ink", "Excalidraw…", () => { HideMenus(); _ = ExportDrawing(board, view, selection, false); });
                MenuItem("Ink", "tldraw…", () => { HideMenus(); _ = ExportDrawing(board, view, selection, true); });
                MenuItem("image", "PNG…", () => { HideMenus(); _ = Output(view, selection, false); }, "BoardExportPNG");
                MenuItem("lucide-pen-tool", "SVG…", () => { HideMenus(); _ = Output(view, selection, false, true); }, "BoardExportSVG");
            }
        }
        var exitPanel = Row();
        var exit = new Border
        {
            Child = exitPanel, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new(0, 10, 0, 0), CornerRadius = new(10), BorderThickness = new(1), IsVisible = false
        };
        exit.Bind(Border.BackgroundProperty, exit.GetResourceObservable("Panel"));
        exit.Bind(Border.BorderBrushProperty, exit.GetResourceObservable("Line"));
        root.Children.Add(exit);
        var leave = ActionItem(exitPanel, GlyphWith("exitFocus", T("Exit focus", "Salir del enfoque")),
            T("Exit focus", "Salir del enfoque") + " · Esc", FocusMode, "BoardExitFocus");
        leave.Height = 30;
        void FocusMode()
        {
            HideMenus();
            overlay.IsVisible = !overlay.IsVisible;
            exit.IsVisible = !overlay.IsVisible;
            if (header != null)
            {
                // Keep the drawing stationary when the title bar gives up its space.
                view.Margin = new(0, overlay.IsVisible ? header.RowHeight : 0, 0, 0);
                view.Pan(new Vector(0, overlay.IsVisible ? -header.RowHeight : header.RowHeight));
            }
            Insets();
            view.ShowGrid = gridEnabled;
            view.InvalidateVisual();
            view.Focus();
        }
        void Inspect()
        {
            HideMenus();
            inspector.IsVisible = !inspector.IsVisible;
            if (Bounds.Width < 950) HideLeft();
            Insets(); RefreshInspector();
        }
        view.ModelRequested += () => { if (!inspector.IsVisible) Inspect(); else RefreshInspector(); };
        ContextActions(view, Reopen, () => { if (!overlay.IsVisible) FocusMode(); if (!inspector.IsVisible) Inspect(); }, selection => { if (!overlay.IsVisible) FocusMode(); SaveOptions(false, selection); });

        if (header == null) Icon(doc, "inspect", T("Properties", "Propiedades") + " · I", Inspect, "BoardInspector");
        Icon(header?.Actions ?? doc, "focus", T("Focus", "Enfoque") + " · F", FocusMode, "BoardFocus");
        if (header != null) overlay.Children.Add(header.Content);
        var modes = new Dictionary<Tool, Button>();
        void ToolButton(Tool mode, string label, string key)
        {
            modes[mode] = Icon(dock, mode.ToString(), label + " · " + key, () => Mode(mode), "Board" + mode);
        }
        ToolButton(Tool.Select, T("Select", "Seleccionar"), "V");
        ToolButton(Tool.Lasso, T("Lasso · enclose object centers", "Lazo · rodea el centro de los objetos"), "Q");
        ToolButton(Tool.Pan, T("Pan", "Desplazar"), "H");
        ToolButton(Tool.Rectangle, T("Rectangle", "Rectángulo"), "R");
        ToolButton(Tool.Ellipse, T("Ellipse", "Elipse"), "O");
        ToolButton(Tool.Diamond, T("Diamond", "Rombo"), "D");
        Icon(dock, "moreShapes", T("Basic shapes", "Geometría básica"), () => { options.IsVisible = false; geometry.IsVisible = !geometry.IsVisible; }, "BoardShapes");
        var basicShapes = new[]{(Tool.Rectangle,T("Rectangle","Rectángulo")),(Tool.Rounded,T("Rounded","Redondeado")),
            (Tool.Ellipse,T("Ellipse","Elipse")),(Tool.Pill,T("Capsule","Cápsula")),(Tool.Triangle,T("Triangle","Triángulo")),
            (Tool.Diamond,T("Diamond","Rombo")),(Tool.Hexagon,T("Hexagon","Hexágono")),(Tool.Parallelogram,T("Parallelogram","Paralelogramo")),
            (Tool.Pentagon,T("Pentagon","Pentágono")),(Tool.Octagon,T("Octagon","Octágono")),(Tool.Star,T("Star","Estrella")),(Tool.Trapezoid,T("Trapezoid","Trapecio")),
            (Tool.Arrow,T("Arrow","Flecha")),(Tool.Chevron,T("Chevron","Ángulo")),(Tool.Cross,T("Cross","Cruz")),(Tool.Callout,T("Callout","Bocadillo"))};
        view.ChooseDestination += (position, create) =>
            ShowDestinations(root, view, position, basicShapes, create);
        foreach (var (mode, label) in basicShapes)
            Icon(shapes, mode.ToString(), label, () => Mode(mode)).Width = 42;
        ToolButton(Tool.Frame, T("Frame", "Marco"), "G");
        void LinePreset(bool arrow)
        {
            view.LineStart = false;
            view.LineEndArrow = arrow;
            Mode(Tool.Line);
        }
        var lineTool = Icon(dock, "Line", T("Line", "Línea") + " · J", () => LinePreset(false), "BoardLine");
        var arrowTool = Icon(dock, "lineArrow", T("Arrow", "Flecha") + " · C", () => LinePreset(true), "BoardArrowTool");
        ToolButton(Tool.Ink, T("Pen", "Lápiz"), "P");
        ToolButton(Tool.Highlighter, T("Highlighter", "Resaltador"), "Y");
        ToolButton(Tool.Recognize, T("Draw to shape · close the outline", "Dibujar forma · cierra el contorno"), "S");
        ToolButton(Tool.Bucket, T("Fill shape", "Rellenar forma"), "K");
        ToolButton(Tool.Laser, T("Laser pointer", "Puntero láser"), "U");
        ToolButton(Tool.Eraser, T("Eraser", "Borrador"), "E");
        ToolButton(Tool.Text, T("Text", "Texto"), "T");
        ToolButton(Tool.Sticky, T("Note", "Nota"), "N");
        Icon(dock, "image", T("Insert images…", "Insertar imágenes…"), pickImage, "BoardInsertImages");
        var zoom = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
        void Scale(double k) => view.ScaleAt(new(view.Bounds.Width / 2, view.Bounds.Height / 2), k);
        Icon(nav, "minus", T("Zoom out", "Alejar"), () => Scale(.8));
        var actualSize = ActionItem(nav, zoom, T("Actual size", "Tamaño real"), () => Scale(1 / view.Zoom));
        actualSize.Width = 44;
        actualSize.Padding = new(0);
        actualSize.VerticalContentAlignment = VerticalAlignment.Center;
        Icon(nav, "plus", T("Zoom in", "Acercar"), () => Scale(1.25));
        Icon(nav, "lucide-locate", T("Center diagram", "Centrar diagrama"), view.CenterContent, "BoardCenter");
        var fillButton = AppearanceButton(quick, view, false, true, RefreshInspector);
        var strokeButton = AppearanceButton(quick, view, true, true, RefreshInspector);
        var typeButton = ActionItem(quick, Glyph("Text"), T("Text style and color", "Estilo y color de texto"), () => { }, "QuickType");
        var typePopup = new Flyout();
        typeButton.Flyout = typePopup;
        typePopup.Opening += (_, _) =>
        {
            if (view.StyleTarget is not { } card) return;
            var panel = new StackPanel { Width = 224, Spacing = 8 };
            typePopup.Content = panel;
            Typography(panel, view, card, true);
            if (view.Selection != null || view.HasWire) ActionItem(panel, GlyphWith("Ink", T("Edit text", "Editar texto")), "F2", () => { typePopup.Hide(); view.EditSelection(); });
        };
        typePopup.Closed += (_, _) => { typePopup.Content = null; RefreshInspector(); };
        var quickEnds = ActionItem(quick, Glyph("end1"), T("Line ends", "Extremos"), () => { }, "QuickEnds");
        var endPopup = new Flyout();
        quickEnds.Flyout = endPopup;
        endPopup.Opening += (_, _) =>
        {
            var panel = new StackPanel { Width = 218, Spacing = 6 };
            if (view.StyleTarget is { } style) HeadSettings(panel, view, style);
            endPopup.Content = panel;
        };
        endPopup.Closed += (_, _) => RefreshInspector();
        var groupButton = Icon(quick, "groupCards", T("Group", "Agrupar") + " · Ctrl+G", () => view.Group(true), "QuickGroup");
        var ungroupButton = Icon(quick, "ungroupCards", T("Ungroup", "Desagrupar") + " · Ctrl+Shift+G", () => view.Group(false), "QuickUngroup");
        var logoButton = AppearanceButton(quick, view, false, true, RefreshInspector, "symbolColor");

        void Reopen() => _ = EditDiagram(board, view);
        var editDiagram = Icon(quick, "lucide-layout-template", T("Edit diagram","Editar diagrama"), Reopen, "EditDiagram");
        var duplicate = Icon(quick, "duplicate", T("Duplicate", "Duplicar") + " · Ctrl+D", view.Duplicate);
        if (header == null) Icon(quick, "inspect", T("Properties", "Propiedades"), Inspect);
        var remove = ActionItem(quick, Glyph("delete"), T("Delete", "Eliminar"), () =>
        {
            if (view.SelectedPoint >= 0) view.RemovePoint(); else view.Delete();
            view.Focus();
        });
        void RefreshInspector()
        {
            if (!inspector.IsVisible) return;
            props.Children.Clear();
            Header(props, T("Properties", "Propiedades"), () => { propertiesPinned = false; inspector.IsVisible = false; Insets(); });
            if (view.CanEditDiagram) ActionItem(props, GlyphWith("lucide-layout-template", T("Edit diagram","Editar diagrama")), T("Edit diagram","Editar diagrama"), Reopen);
            if (view.Selection is { } card)
            {
                Properties(props, view, card);
            }
            if (view.SelectionCount == 0)
            {
                var count = new TextBlock { Text = T($"{board.Cards.Count} objects", $"{board.Cards.Count} objetos"), Opacity = .68 };
                props.Children.Add(count);
                void Option(string caption, bool value, Action<bool> apply)
                {
                    var toggle = new CheckBox { Content = caption, IsChecked = value };
                    toggle.IsCheckedChanged += (_, _) => apply(toggle.IsChecked == true);
                    props.Children.Add(toggle);
                }
                Option(T("Show grid", "Mostrar cuadrícula"), gridEnabled, SetGrid);
                Option(T("Snap to grid", "Ajustar a la cuadrícula"), view.Snap, v => view.Snap = v);
                props.Children.Add(new TextBlock { Text = T("Move and resize in 20 px steps.", "Mueve y redimensiona en pasos de 20 px."), FontSize = 12, Opacity = .7, TextWrapping = TextWrapping.Wrap });
                props.Children.Add(new TextBlock { Text = T("Shortcuts", "Atajos"), FontWeight = FontWeight.SemiBold, Margin = new(0, 10, 0, 4) });
                foreach (var (key, caption) in new[] { ("L", T("Library", "Biblioteca")), ("I", T("Properties", "Propiedades")), ("F", T("Focus", "Enfoque")), ("0", T("Fit diagram", "Encuadrar")), ("Ctrl+D", T("Duplicate", "Duplicar")), ("Alt + ↔", T("Drag a copy", "Arrastrar copia")) })
                {
                    var shortcut = Row();
                    shortcut.Children.Add(new TextBlock { Text = caption, Width = 146 });
                    shortcut.Children.Add(new TextBlock { Text = key, Opacity = .68 });
                    props.Children.Add(shortcut);
                }
            }
            else if (view.HasWire && view.StyleTarget is { } wire)
            {
                Properties(props, view, wire);
            }
            else
            {
                if (view.SelectionCount > 1 && view.StyleTarget != null)
                {
                    if (view.CanGroup) ActionItem(props, GlyphWith("groupCards", T("Group", "Agrupar")), "Ctrl+G", () => view.Group(true));
                    if (view.CanUngroup) ActionItem(props, GlyphWith("ungroupCards", T("Ungroup", "Desagrupar")), "Ctrl+Shift+G", () => view.Group(false));
                    TransformTools(props, view);
                    if (view.CanGroup) AlignTools(props, view);
                }
                if (view.SelectionCount > 1) Entry(props, "lucide-bring-to-front", T("Bring to front", "Traer al frente"), () => view.Layer(true));
                if (view.SelectionCount > 1) Entry(props, "lucide-send-to-back", T("Send to back", "Enviar al fondo"), () => view.Layer(false));
                if (view.SelectionCount > 1)
                {
                    if (view.StyleTarget is { } target)
                    {
                        if (CanFill(target)) AppearanceButton(props, view, false, false);
                        if (target.Shape != "plain") AppearanceButton(props, view, true, false);
                        if (CanFormat(target)) Typography(props, view, target);
                    }

                    Entry(props, "table", T("Arrange in grid", "Organizar en cuadrícula"), () => view.ArrangeCards(true));
                }
            }
        }
        bool objects = false;
        Action? refreshLayers = null;
        Action? refreshTreeSelection = null;
        void ShowLibrary(bool tree)
        {
            HideMenus();
            if (!tree && header != null)
            {
                _ = LibraryDialog(board, view, pickImage);
                return;
            }
            objects = tree;
            if (Bounds.Width < 950 && !propertiesPinned) inspector.IsVisible = false;
            if (side != null) side.IsVisible = false;
            left.IsVisible = true;
            listing.Children.Clear();
            Header(listing, tree ? T("Layers", "Capas") : T("Library", "Biblioteca"), CloseLeft);
            listing.Width = tree ? (header == null ? 302 : 254) : 282;
            Insets();
            var catalog = tree ? new List<LibraryItem>() : LibraryItems(board, view, pickImage);
            bool symbolsOnly = false;
            Action? firstMatch = null;
            var search = new TextBox { Name = "BoardSearch", PlaceholderText = T("Search…", "Buscar…") };
            listing.Children.Add(search);
            var items = new StackPanel();
            int page = 0;
            var browse = Row();
            var categories = new ComboBox { Width = 196, ItemsSource = SymbolGroups.Select(g => T(g.En, g.Es)).ToArray(), SelectedIndex = 0, Name = "BoardSymbolGroup" };
            var scroll = new ScrollViewer { Content = items };
            Button previous = null!, next = null!;
            previous = ActionItem(browse, Glyph("previous"), T("Previous page", "Página anterior"), () => { page--; Filter(); });
            browse.Children.Add(categories);
            next = ActionItem(browse, Glyph("next"), T("Next page", "Página siguiente"), () => { page++; Filter(); }, "BoardNextSymbols");
            if (!tree)
            {
                var tabs = Row();
                listing.Children.Add(tabs);
                listing.Children.Add(browse);
                categories.SelectionChanged += (_, _) => { page = 0; Filter(); };
                Button diagrams = null!, symbols = null!;
                diagrams = ActionItem(tabs, T("Diagrams", "Diagramas"), T("Diagrams", "Diagramas"), () => Switch(false));
                symbols = ActionItem(tabs, T("Symbols", "Símbolos"), T("Symbols", "Símbolos"), () => Switch(true), "BoardSymbols");
                diagrams.Width = symbols.Width = 139;
                diagrams.Classes.Add("format-active");
                void Switch(bool value)
                {
                    symbolsOnly = value; page = 0;
                    diagrams.Classes.Set("format-active", !value);
                    symbols.Classes.Set("format-active", value);
                    search.Text = "";
                    Filter();
                }
            }
            listing.Children.Add(scroll);
            if (header != null) { layerScroll = scroll; PositionPanels(); }
            string? singleLayer = null;
            string? activeLayer = null;
            WeakReference<IReadOnlyList<Card>>? listedCards = null;
            void RefreshTreeSelection()
            {
                // Changing the selected leaf within one layer leaves the action
                // buttons, paging and row contents unchanged.
                if (!groupTypes && singleLayer != null && view.Selection?.Layer == singleLayer &&
                    view.ActiveLayer == activeLayer && listedCards != null &&
                    listedCards.TryGetTarget(out var cards) && ReferenceEquals(cards, board.Cards))
                {
                    foreach (var (_, row, card) in treeRows)
                        if (card != null) row.Classes.Set("format-active", view.IsSelected(card));
                    return;
                }
                Filter();
            }
            void Filter()
            {
                // Autosave can refresh the layer list between two keyboard gestures.
                var focusedRow = tree ? treeRows.FirstOrDefault(r => r.Row.IsFocused).Key : null;
                items.Children.Clear();
                browse.IsVisible = symbolsOnly;
                if (header == null) scroll.MaxHeight = Math.Max(90, view.Bounds.Height - (tree ? 286 : symbolsOnly ? 416 : 330));
                if (!tree) scroll.Offset = default;
                bool Match(string text) => text.Contains(search.Text ?? "", StringComparison.CurrentCultureIgnoreCase);
                if (tree)
                {
                    LayerTree(items, board, view, search.Text?.Trim() ?? "", Filter);
                    singleLayer = view.Selection?.Layer;
                    activeLayer = view.ActiveLayer;
                    listedCards = new(board.Cards);
                    if (focusedRow != null) RestoreRow(focusedRow);
                }
                else
                {
                    var symbolSection = T("Symbols", "Símbolos");
                    bool searching = !string.IsNullOrWhiteSpace(search.Text);
                    var matches = catalog.Where(entry => searching
                        ? Match(entry.Title + " " + entry.Description + " " + entry.Section + " " + entry.Icon)
                        : (entry.Section == symbolSection) == symbolsOnly).ToList();
                    string? count = null;
                    if (symbolsOnly || searching)
                    {
                        var category = symbolsOnly ? Math.Max(0, categories.SelectedIndex) : 0;
                        var basic = matches.Where(x => x.Section == symbolSection && category == 0).ToArray();
                        matches.RemoveAll(x => x.Section == symbolSection);
                        var query = (search.Text ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        var extra = SymbolIndex.Value.Where(x => (category == 0 || x.Group == category) && query.All(word => x.Search.Contains(word, StringComparison.OrdinalIgnoreCase))).ToArray();
                        const int size = 30;
                        int total = basic.Length + extra.Length;
                        page = Math.Clamp(page, 0, Math.Max(0, (total - 1) / size));
                        previous.IsEnabled = page > 0;
                        next.IsEnabled = (page + 1) * size < total;
                        if (page > 0) matches.Clear();
                        if (total > 0) count = $"  {page * size + 1}–{Math.Min(total, (page + 1) * size)} / {total}";
                        matches.AddRange(basic.Concat(extra.Select(x => new LibraryItem(symbolSection, x.Id, x.Title, "", () => InsertSymbol(view, board, x.Id, x.Title)))).Skip(page * size).Take(size));
                    }
                    string? section = null;
                    WrapPanel? tiles = null;
                    firstMatch = null;
                    foreach (var item in matches)
                    {
                        if (item.Section != section)
                        {
                            section = item.Section;
                            var heading = new TextBlock
                            {
                                Text = section.ToUpperInvariant() + (section == symbolSection ? count : ""),
                                FontSize = 11,
                                FontWeight = FontWeight.Bold,
                                Opacity = .65,
                                Margin = new(8, 12, 0, 4)
                            };
                            items.Children.Add(heading);
                            tiles = null;
                            if (section == T("Symbols", "Símbolos")) items.Children.Add(tiles = new WrapPanel { Width = 252 });
                        }
                        void Insert() { HideLeft(); view.Focus(); item.Insert(); }
                        firstMatch ??= Insert;
                        if (tiles != null)
                        {
                            var tile = ActionItem(tiles, Glyph(item.Icon), item.Title, Insert);
                            if (SymbolCatalog.Path(item.Icon) != null) Draggable(tile, item.Icon, item.Title);
                            tile.Width = 46; tile.Height = 44; tile.Margin = new(2);
                            tile.Bind(Button.BackgroundProperty, tile.GetResourceObservable("Canvas"));
                            continue;
                        }
                        var (fg, bg) = item.Icon switch
                        {
                            "cloud" or "flow" or "server" or "import" => ("#215ABE", "#E6EFFF"),
                            "network" or "data" or "table" => ("#117667", "#DDF5EF"),
                            "cpu" or "state" or "export" => ("#AD550A", "#FFF0DC"),
                            _ => ("#7246AD", "#F0E9FC")
                        };
                        var content = Row();
                        content.Spacing = 12;
                        content.Children.Add(new Border
                        {
                            Background = Brush.Parse(bg),
                            CornerRadius = new(10),
                            Width = 36,
                            Height = 36,
                            Child = Glyph(item.Icon, fg),
                            VerticalAlignment = VerticalAlignment.Center
                        });
                        content.Children.Add(new StackPanel
                        {
                            MaxWidth = item.Customize == null ? 192 : 152,
                            Spacing = 3,
                            VerticalAlignment = VerticalAlignment.Center,
                            Children ={
                            new TextBlock{Text=item.Title,FontWeight=FontWeight.SemiBold,FontSize=14,TextWrapping=TextWrapping.Wrap},
                            new TextBlock{Text=item.Description,Opacity=.72,FontSize=12,MaxWidth=202,TextWrapping=TextWrapping.Wrap}
                        }
                        });
                        var entry = new DockPanel();
                        items.Children.Add(entry);
                        if (item.Customize is { } customize)
                        {
                            var configure = ActionItem(entry, Glyph("lucide-sliders-horizontal"),
                                T("Customize ", "Personalizar ") + item.Title, () => { HideLeft(); customize(); }, "Customize_" + item.Icon);
                            DockPanel.SetDock(configure, Dock.Right);
                        }
                        var button = ActionItem(entry, content, item.Title + " · " + item.Description, Insert, item.Icon == "flow" ? "BoardFlow" : "BoardItem_" + item.Icon);
                        button.Height = double.NaN;
                        button.MinHeight = 56;
                        button.Padding = new(7, 7);
                        button.HorizontalAlignment = HorizontalAlignment.Stretch;
                        button.HorizontalContentAlignment = HorizontalAlignment.Left;
                    }
                    if (matches.Count == 0) items.Children.Add(new TextBlock { Text = T("No matches. Try another name.", "Sin resultados. Prueba otro nombre."), Margin = new(8, 18) });
                }
            }
            search.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { HideLeft(); view.Focus(); e.Handled = true; }
                if (e.Key == Key.Enter && firstMatch != null) { firstMatch(); e.Handled = true; }
            };
            refreshLayers = tree ? Filter : null;
            refreshTreeSelection = tree ? RefreshTreeSelection : null;
            search.TextChanged += (_, _) => { page = 0; Filter(); };
            if (!tree) search.Focus();
            Filter();
        }
        Icon(header?.Document ?? rail, "library", T("Library", "Biblioteca") + " · L", () => ShowLibrary(false), "BoardLibrary");
        Icon(header?.Document ?? rail, "layers", T("Layers", "Capas"), () =>
        {
            if (header != null && left.IsVisible) CloseLeft();
            else ShowLibrary(true);
        }, "BoardObjects");
        if (header != null) HistoryButtons();
        double displayedZoom = double.NaN;
        void UpdateCamera()
        {
            if (displayedZoom != view.Zoom)
            {
                displayedZoom = view.Zoom;
                zoom.Text = view.Zoom.ToString("P0");
            }
            if (!context.IsVisible) return;
            var area = view.LineBounds;
            var point = view.Screen(new Point(area.Center.X, area.Top));
            var width = quick.Children.Count(c => c.IsVisible) * 38 + 14;
            var minX = header != null ? 12 : left.IsVisible ? 340 : 82;
            var maxX = Math.Max(minX, view.Bounds.Width - width - (inspector.IsVisible ? 275 : 16));
            var x = Math.Clamp(point.X - width / 2, minX, maxX);
            double y = point.Y - 100;
            if (y < 78)
            {
                var below = view.Screen(area.BottomLeft).Y + 38;
                if (below < view.Bounds.Height - 136) y = below;
                else x = Math.Clamp(view.Screen(area.TopRight).X + 20, minX, maxX);
            }
            context.HorizontalAlignment = HorizontalAlignment.Left;
            context.Margin = new Thickness(x, view.Margin.Top + Math.Clamp(y, 78, Math.Max(78, view.Bounds.Height - 155)), 0, 0);
        }
        void Update()
        {
            var name = Path.GetFileNameWithoutExtension(files.SourcePath ?? "Untitled.canvas");
            Title = (board.Modified ? "* " : "") + (FormatTitle?.Invoke(name) ?? title);
            status.Text = (board.Modified ? "• " : "") + (header == null ? name : Path.GetFileName(files.SourcePath ?? "Untitled.canvas"));
            bool drawing = view.Tool is Tool.Ink or Tool.Highlighter or Tool.Line or Tool.Recognize;
            bool geometryTool = view.Tool is not (Tool.Select or Tool.Pan or Tool.Text or Tool.Link or Tool.Marker or Tool.Connect or Tool.Eraser or Tool.Lasso or Tool.Laser);
            toolHint.IsVisible = geometryTool || view.Tool is Tool.Marker or Tool.Connect or Tool.Eraser;
            penTools.IsVisible = geometryTool;
            hint.IsVisible = !geometryTool;
            chooseInk.IsVisible = drawing || view.Tool == Tool.Bucket;
            thickness.IsVisible = drawing;
            ends.IsVisible = view.Tool == Tool.Line;
            lineTool.Classes.Set("format-active", ends.IsVisible && !view.LineStart && !view.LineEndArrow);
            arrowTool.Classes.Set("format-active", ends.IsVisible && (view.LineStart || view.LineEndArrow));
            SyncEnds(ends, view.LineStart, view.LineEndArrow);
            styles.IsVisible = view.Tool is not (Tool.Highlighter or Tool.Bucket);
            finger.IsVisible = smooth.IsVisible = view.Tool is Tool.Ink or Tool.Highlighter;
            ToolTip.SetTip(remove, view.SelectedPoint >= 0 ? T("Remove selected point", "Eliminar vértice seleccionado") : T("Delete", "Eliminar"));
            pressure.IsVisible = view.Tool == Tool.Ink;
            if (drawing || view.Tool == Tool.Bucket)
            {
                thickness.Value = view.DrawingWidth;
                penChip.Background = Brush.Parse(view.DrawingColor);
            }
            hint.Text = view.Tool switch
            {
                Tool.Marker => T("Click to number steps", "Haz clic para numerar pasos"),
                Tool.Highlight => T("Drag around a region", "Arrastra alrededor de una zona"),
                Tool.Connect => T("Drag between shapes", "Arrastra entre formas"),
                Tool.Eraser => T("Release to erase · Esc to cancel", "Suelta para borrar · Esc para cancelar"),
                _ => ""
            };
            foreach (var (mode, b) in modes) b.Classes.Set("format-active", mode == view.Tool);
            context.IsVisible = view.SelectionCount > 0 && view.Tool == Tool.Select && !view.IsInteracting && Bounds.Width >= 880;
            if (context.IsVisible)
            {
                var target = view.StyleTarget;
                quickEnds.IsVisible = view.Selection?.IsLine == true || view.HasWire;
                fillButton.IsVisible = target != null && CanFill(target);
                strokeButton.IsVisible = target != null && target.Shape is not ("plain" or "symbol");
                typeButton.IsVisible = target != null && CanFormat(target);
                logoButton.IsVisible = target?.Symbol != null;
                groupButton.IsVisible = view.CanGroup;
                ungroupButton.IsVisible = view.CanUngroup;
                ((Action)logoButton.Tag!)();
                editDiagram.IsVisible = view.CanEditDiagram;
                duplicate.IsVisible = target != null && !view.HasWire;
                ((Action)fillButton.Tag!)();
                ((Action)strokeButton.Tag!)();
            }
            UpdateCamera();
        }
        int lastPoint = -1; Card? lastCard = null; int lastCount = 0; string? lastPaper = null;
        view.ViewChanged += () =>
        {
            if (view.Dragging) { context.IsVisible = false; return; }
            if (view.IsViewportUpdate) { UpdateCamera(); return; }
            Update();
            if (lastPoint == view.SelectedPoint && lastPaper == view.Paper && view.StyleTarget == lastCard && view.SelectionCount == lastCount && !(view.SelectionCount == 1 && view.Selection == null)) return;
            lastPoint = view.SelectedPoint; lastPaper = view.Paper; lastCard = view.StyleTarget; lastCount = view.SelectionCount;
            if (live) return;
            RefreshInspector();
            if (left.IsVisible && objects) refreshTreeSelection?.Invoke();
        };
        board.Changed += () =>
        {

            if (view.Dragging || live) return;
            if (view.SelectionCount == 0) RefreshInspector();
            if (left.IsVisible && objects) refreshLayers?.Invoke();
        };
        SizeChanged += (_, _) =>
        {
            bool stacked = Bounds.Width < 1060;
            bool compact = Bounds.Width < 800 || (!stacked && Bounds.Width < 1152);
            dock.Spacing = compact ? 0 : 2;
            foreach (var item in dock.Children.OfType<Button>())
            {
                item.MinWidth = compact ? 33 : 36;
                item.Padding = new Thickness(compact ? 5 : 7, 3);
            }
            zoomPanel.Margin = stacked ? new(16, 0, 0, 82) : new(16);
            map.Margin = stacked ? new(0, 0, 16, 82) : new(16);
            PositionPanels();
            if (header == null) status.MaxWidth = Bounds.Width < 800 ? 120 : 195;
            Update();
        };
        view.AddHandler(PointerPressedEvent, (_, _) => { if (header != null) DismissPanels(); else HideMenus(); }, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Source is TextBox || view.Editing || e.KeyModifiers != KeyModifiers.None) return;
            switch (e.Key)
            {
                case Key.Escape when !overlay.IsVisible: case Key.F: FocusMode(); break;
                case Key.Escape: HideMenus(); if (!propertiesPinned) inspector.IsVisible = false; HideLeft(); Insets(); return;
                case Key.L: ShowLibrary(false); break;
                case Key.I: Inspect(); break;
                default: return;
            }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        Update();
        return root;
    }
}
