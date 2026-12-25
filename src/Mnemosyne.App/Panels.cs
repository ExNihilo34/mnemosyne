using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mnemosyne.Core;
using Mnemosyne.Core.Services;
using SkiaSharp;

namespace Mnemosyne.App;

/// <summary>The two color squares, at the foot of the tool bar.</summary>
public sealed class ColorPanel : Border
{
    readonly Button front, back;

    public ColorPanel(Window owner, Palette palette)
    {
        Button Swatch(string id, string name, Action click) => new Button
        {
            Width = 26, Height = 26, Template = SwatchLook(), FocusVisualStyle = Ui.Style("FocusRing"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        }.Named(id, name, name + " (click to change)").On(click);

        front = Swatch("swatch-fg", "Foreground color", () =>
        {
            if (ColorDialog.Pick(owner, "Foreground color", palette.Foreground) is { } c) palette.Set(foreground: c);
        });
        back = Swatch("swatch-bg", "Background color", () =>
        {
            if (ColorDialog.Pick(owner, "Background color", palette.Background) is { } c) palette.Set(background: c);
        }).Margin(12, 12);
        var squares = new Grid { Width = 40, Height = 40, Children = { back, front } };
        var swap = Ui.IconButton("swap-colors", "Swap the two colors", "Swap the two colors (X)", Icons.Swap, palette.Swap, 13);
        (swap.Height, swap.Focusable) = (20, true);
        Child = Ui.Column(swap, squares.Margin(0, 3));
        HorizontalAlignment = HorizontalAlignment.Center;
        Padding = new Thickness(0, 4, 0, 8);
        this.Named("color-panel", "Color");
        palette.Changed += () => Show(palette);
        Show(palette);
    }

    static ControlTemplate SwatchLook()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(BorderBrushProperty, Ui.Brush("Rim"));
        border.SetValue(BorderThicknessProperty, new Thickness(1.5));
        border.SetValue(CornerRadiusProperty, new CornerRadius(8));
        border.SetValue(BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        var edge = new FrameworkElementFactory(typeof(Border));
        edge.SetValue(BorderBrushProperty, Ui.Brush("Panel")); // keeps the two squares apart
        edge.SetValue(BorderThicknessProperty, new Thickness(2));
        edge.SetValue(CornerRadiusProperty, new CornerRadius(10));
        edge.AppendChild(border);
        return new ControlTemplate(typeof(Button)) { VisualTree = edge };
    }

    void Show(Palette p)
    {
        static Brush Of(string c)
        {
            var k = CssColor.Parse(c);
            return new SolidColorBrush(Color.FromRgb(k.Red, k.Green, k.Blue));
        }
        (front.Background, back.Background) = (Of(p.Foreground), Of(p.Background));
        front.ToolTip = $"Foreground color: {p.Foreground}. Click to change it. X swaps the two, D makes them black and white.";
        back.ToolTip = $"Background color: {p.Background}. Click to change it.";
        AutomationProperties.SetHelpText(front, p.Foreground);
        AutomationProperties.SetHelpText(back, p.Background);
    }
}

/// <summary>The layer list, with the top layer first.</summary>
public sealed class LayersPanel : DockPanel
{
    readonly IShell shell;
    readonly Action<string> act;
    readonly ListBox list = new ListBox().Named("layer-list", "Layers");
    readonly TextBlock none = Ui.Words("No image open.", "Help").Margin(14, 4);
    readonly ComboBox blend;
    readonly Slider opacity;
    readonly TextBox percent;
    readonly List<Button> actions;
    readonly DispatcherTimer timer;
    bool filling;

    sealed class Row : ListBoxItem
    {
        public required string LayerId { get; init; }
        public required Button Eye { get; init; }
        public required Image Thumb { get; init; }
        public required Border ThumbBox { get; init; }
        public required Button Mask { get; init; }
        public required Border MaskBox { get; init; }
        public required Image MaskThumb { get; init; }
        public required FrameworkElement MaskOff { get; init; }
        public int MaskVersion = -1;
        public required TextBlock Words { get; init; }
        public required Border Badge { get; init; }
        public required Border Dressed { get; init; }
        public required System.Windows.Shapes.Path Hook { get; init; }
        public required Grid Holder { get; init; }
        public int Version = -1;
        public bool Shown = true;
    }

    public LayersPanel(IShell shell, Action<string> act)
    {
        (this.shell, this.act) = (shell, act);
        actions =
        [
            Ui.IconButton("layer-add", "New layer", "New layer (Ctrl+Shift+N)", Icons.Plus, () => act("layer.new")),
            Ui.IconButton("layer-duplicate", "Duplicate layer", "Duplicate layer", Icons.Copy, () => act("layer.duplicate")),
            Ui.IconButton("layer-mask", "Mask", "Layer mask: hide parts of the layer without erasing them. With a selection, the rest gets hidden.", Icons.Mask, () => act("mask.add")),
            Ui.IconButton("layer-up", "Bring forward", "Bring forward (Ctrl+])", Icons.Up, () => act("layer.up")),
            Ui.IconButton("layer-down", "Send backward", "Send backward (Ctrl+[)", Icons.Down, () => act("layer.down")),
            Ui.IconButton("layer-delete", "Delete layer", "Delete layer", Icons.Trash, () => act("layer.delete")),
        ];
        var head = Ui.Table("* Auto", "Auto", Ui.Words("Layers", "PanelTitle").At(), Ui.Line([.. actions]).At(0, 1)).Margin(14, 8, 8, 6);

        blend = Form.Choice(BlendModes.All.Select(m => (m.Id, m.Name)), "normal", v =>
        {
            if (!filling && Active is { } l && v != l.BlendMode) _ = shell.Run("set_layer_blend_mode", new JsonObject { ["layer_id"] = l.Id, ["blend_mode"] = v });
        }).Named("layer-blend", "Blend mode", "Blend mode: how the active layer mixes with the layers below");
        opacity = new Slider { Maximum = 100, SmallChange = 1, LargeChange = 10, MinWidth = 60 }.Named("layer-opacity-slider", "Opacity", "Opacity of the active layer");
        percent = new TextBox { Width = 46, Padding = new Thickness(6, 5, 7, 5), TextAlignment = TextAlignment.Right }.Named("layer-opacity", "Opacity in percent", "Opacity of the active layer, in percent");
        // The picture follows the slider at once; the step in Undo is made when you let go.
        opacity.ValueChanged += (_, _) =>
        {
            if (filling || Active is not { } l) return;
            percent.Text = $"{opacity.Value:0}";
            if (Mouse.LeftButton == MouseButtonState.Pressed && opacity.IsMouseCaptureWithin)
            {
                before ??= (l, l.Opacity);
                if (shell.Editor.Busy) return;
                l.Opacity = opacity.Value / 100;
                shell.View.Redraw();
            }
            else SetOpacity(opacity.Value);
        };
        opacity.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent, new System.Windows.Controls.Primitives.DragCompletedEventHandler((_, _) => EndDrag()));
        opacity.PreviewMouseLeftButtonUp += (_, _) => opacity.Dispatcher.BeginInvoke(EndDrag);
        VirtualizingPanel.SetIsVirtualizing(list, false); // every row has a place, also those out of view: dragging and scrolling need it
        opacity.BackOnDoubleClick(() => opacity.Value = 100);
        percent.LostKeyboardFocus += (_, _) => TypedOpacity();
        percent.GotKeyboardFocus += (_, _) => percent.SelectAll();
        percent.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            TypedOpacity();
            shell.View.Focus();
            e.Handled = true;
        };
        var props = Ui.Column(blend, Ui.Table("Auto * Auto Auto", "Auto", Ui.Words("Opacity").At(), opacity.Margin(8, 0, 8).At(0, 1), percent.At(0, 2), Ui.Words("%", color: "Dim").Margin(5).At(0, 3)).Margin(0, 8)).Margin(14, 0, 14, 8);

        SetDock(head, Dock.Top);
        SetDock(props, Dock.Top);
        Children.Add(head);
        Children.Add(props);
        area = new Grid { Children = { list.Margin(6, 0, 6, 6), none, marker } };
        Children.Add(area);
        area.AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(OnRowDown), handledEventsToo: true);
        area.MouseMove += OnRowMove;
        area.MouseLeftButtonUp += (_, _) => EndRowDrag(keep: true);
        area.LostMouseCapture += (_, _) => EndRowDrag(keep: false);
        area.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !dragging) return;
            e.Handled = true;
            EndRowDrag(keep: false);
        };
        none.VerticalAlignment = VerticalAlignment.Top;

        list.SelectionChanged += (_, _) =>
        {
            if (!filling && list.SelectedItem is Row r && r.LayerId != shell.Editor.Doc?.ActiveLayerId) _ = shell.Run("select_layer", new JsonObject { ["layer_id"] = r.LayerId });
        };
        list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.F2 && list.SelectedItem is Row r) Rename(r);
        };
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        timer.Tick += (_, _) => Refresh();
        shell.Editor.Changed += (c, _) =>
        {
            if ((c & (Change.Layers | Change.Document)) != 0) Refresh();
            else if ((c & Change.Pixels) != 0) timer.Start();
        };
        Refresh();
    }

    public ListBox Rows => list;

    // ---------- dragging a layer up or down ----------

    readonly Grid area;
    readonly Border marker = new() { Height = 3, CornerRadius = new CornerRadius(1.5), Background = Ui.Brush("Accent"), VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    (Row Row, Point Start)? pressed;
    bool dragging;
    int gap; // the layer goes above the row with this number

    static T? Above<T>(DependencyObject? e) where T : DependencyObject
    {
        while (e is not null and not T) e = e is Visual ? VisualTreeHelper.GetParent(e) : LogicalTreeHelper.GetParent(e);
        return e as T;
    }

    void OnRowDown(object sender, MouseButtonEventArgs e)
    {
        var from = e.OriginalSource as DependencyObject;
        if (e.ClickCount != 1 || Above<Row>(from) is not { } row || Above<System.Windows.Controls.Primitives.ButtonBase>(from) is not null || Above<TextBox>(from) is not null) return;
        area.CaptureMouse(); // takes over from the list, which would select every row the mouse passes
        pressed = (row, e.GetPosition(area));
    }

    void OnRowMove(object sender, MouseEventArgs e)
    {
        if (pressed is not { } p) return;
        var at = e.GetPosition(area);
        if (!dragging)
        {
            if (Math.Abs(at.Y - p.Start.Y) < 5 || list.Items.Count < 2 || !shell.Ready()) return;
            dragging = true;
            p.Row.Opacity = 0.45;
            area.Cursor = Cursors.SizeNS;
            marker.Visibility = Visibility.Visible;
        }
        if (at.Y < 12) Scroll(-1);
        else if (at.Y > area.ActualHeight - 18) Scroll(1);
        var rows = list.Items.Cast<Row>().ToList();
        double Top(Row r) => r.TranslatePoint(new Point(), area).Y;
        gap = rows.TakeWhile(r => Top(r) + r.ActualHeight / 2 < at.Y).Count();
        double y = gap < rows.Count ? Top(rows[gap]) : Top(rows[^1]) + rows[^1].ActualHeight;
        marker.Margin = new Thickness(8, Math.Clamp(y - 1.5, 0, Math.Max(0, area.ActualHeight - 3)), 8, 0);
    }

    void Scroll(int lines)
    {
        if (VisualTreeHelper.GetChildrenCount(list) == 0 || FindScroller(list) is not { } s) return;
        s.ScrollToVerticalOffset(s.VerticalOffset + lines * (s.CanContentScroll ? 1 : 12));
    }

    static ScrollViewer? FindScroller(DependencyObject e)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(e); i++)
        {
            var c = VisualTreeHelper.GetChild(e, i);
            if ((c as ScrollViewer ?? FindScroller(c)) is { } s) return s;
        }
        return null;
    }

    void EndRowDrag(bool keep)
    {
        if (pressed is not { } p) return;
        bool moved = dragging;
        (pressed, dragging) = (null, false);
        if (area.IsMouseCaptured) area.ReleaseMouseCapture();
        marker.Visibility = Visibility.Collapsed;
        area.Cursor = null;
        p.Row.Opacity = 1;
        if (!moved || !keep || shell.Editor.Doc?.FindLayer(p.Row.LayerId) is not { } layer || !shell.Ready()) return;
        int from = list.Items.IndexOf(p.Row), to = gap > from ? gap - 1 : gap;
        shell.Editor.MoveInStack(layer, list.Items.Count - 1 - to); // the list shows the top layer first
    }

    (Layer Layer, double Opacity)? before;

    Layer? Active => shell.Editor.Doc?.ActiveLayer;

    void EndDrag()
    {
        if (before is not { } b) return;
        before = null;
        double wanted = b.Layer.Opacity * 100;
        b.Layer.Opacity = b.Opacity; // the command records the change from here
        SetOpacity(wanted);
    }

    void SetOpacity(double value)
    {
        if (Active is { } l && Math.Abs(l.Opacity * 100 - value) > 0.01) _ = shell.Run("set_layer_opacity", new JsonObject { ["layer_id"] = l.Id, ["opacity"] = Math.Round(value) / 100 });
    }

    void TypedOpacity()
    {
        if (Active is not { } l) return;
        if (double.TryParse(percent.Text.Trim().TrimEnd('%'), out double v)) SetOpacity(Math.Clamp(v, 0, 100));
        percent.Text = $"{l.Opacity * 100:0}";
    }

    void Refresh()
    {
        if (shell.Editor.Busy)
        {
            timer.Start(); // the layers are half changed; look again in a moment
            return;
        }
        timer.Stop();
        filling = true;
        var d = shell.Editor.Doc;
        none.Visibility = d is null ? Visibility.Visible : Visibility.Collapsed;
        blend.IsEnabled = opacity.IsEnabled = percent.IsEnabled = d is not null;
        foreach (var b in actions) b.IsEnabled = d is not null;
        if (d is null)
        {
            list.Items.Clear();
            (opacity.Value, percent.Text) = (100, "100");
        }
        else
        {
            var active = d.ActiveLayer;
            blend.SelectedValue = active.BlendMode;
            if (before is null)
            {
                opacity.Value = active.Opacity * 100;
                if (!percent.IsKeyboardFocused) percent.Text = $"{active.Opacity * 100:0}";
            }
            bool one = d.Layers.Count == 1;
            actions[3].IsEnabled = active != d.Layers[^1];
            actions[4].IsEnabled = active != d.Layers[0];
            actions[5].IsEnabled = !one;
            var rows = list.Items.Cast<Row>().ToDictionary(r => r.LayerId);
            bool same = list.Items.Count == d.Layers.Count && !list.Items.Cast<Row>().Where((r, i) => r.LayerId != d.Layers[d.Layers.Count - 1 - i].Id).Any();
            if (!same)
            {
                list.Items.Clear();
                foreach (var l in Enumerable.Reverse(d.Layers)) list.Items.Add(rows.TryGetValue(l.Id, out var r) ? r : MakeRow(l));
            }
            foreach (Row r in list.Items) Update(r, d, d.FindLayer(r.LayerId)!);
            if (list.SelectedItem is not Row s || s.LayerId != active.Id)
            {
                list.SelectedItem = list.Items.Cast<Row>().First(r => r.LayerId == active.Id);
                // Later, because new rows have no size or place yet.
                list.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => (list.SelectedItem as Row)?.BringIntoView());
            }
        }
        filling = false;
    }

    Row MakeRow(Layer layer)
    {
        string id = layer.Id;
        var eye = new Button { Style = Ui.Style("IconBtn"), Focusable = false }.Named("eye-" + id);
        eye.On(() =>
        {
            if (shell.Editor.Doc?.FindLayer(id) is { } l) _ = shell.Run("set_layer_visibility", new JsonObject { ["layer_id"] = id, ["visible"] = !l.Visible });
        });
        var thumb = new Image { Stretch = Stretch.Uniform, Width = 40, Height = 30 };
        RenderOptions.SetBitmapScalingMode(thumb, BitmapScalingMode.HighQuality);
        var words = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var badge = new Border { Background = Ui.Brush("Accent"), CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 1, 5, 1), Child = new TextBlock { Text = "T", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 11 }, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Text layer: click its words with the Type tool to edit" };
        var dressed = new Border { Background = Ui.Brush("Input"), BorderBrush = Ui.Brush("InputLine"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(6, 0, 0, 0), Child = new TextBlock { Text = "fx", FontStyle = FontStyles.Italic, FontSize = 11 }, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "Has an outline or a shadow. Click to change it." }.Named("effects-" + id, "Outline and shadow");
        dressed.MouseLeftButtonUp += async (_, e) =>
        {
            e.Handled = true;
            if (!shell.Ready()) return;
            if (shell.Editor.Doc!.ActiveLayerId != id) await shell.Run("select_layer", new JsonObject { ["layer_id"] = id });
            act("layer.effects");
        };
        var thumbBox = new Border { Child = thumb, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1), Background = Ui.Checker };
        thumb.Named("thumb-" + id, "Picture of the layer");
        thumbBox.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
            e.Handled = true; // Ctrl+click selects what is on the layer; Shift adds it, Alt takes it away
            if (shell.Ready()) _ = shell.Run("select_layer_pixels", new JsonObject { ["layer_id"] = id, ["mode"] = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? "add" : Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) ? "subtract" : "replace" });
        };
        thumbBox.MouseLeftButtonDown += (_, _) =>
        {
            if (shell.Editor.Doc?.ActiveLayerId == id && !shell.Editor.Busy) shell.Editor.WorkOnMask(false);
        };
        // The mask, when there is one: a click paints on it, Shift+click turns it on or off.
        var maskThumb = new Image { Stretch = Stretch.Uniform, Width = 40, Height = 30 };
        RenderOptions.SetBitmapScalingMode(maskThumb, BitmapScalingMode.HighQuality);
        var maskOff = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L10,10 M10,0 L0,10"), Stretch = Stretch.Fill, Stroke = Ui.Brush("Danger"), StrokeThickness = 2, Margin = new Thickness(3), IsHitTestVisible = false };
        var maskBox = new Border { Child = new Grid { Children = { maskThumb, maskOff } }, BorderThickness = new Thickness(1) };
        var mask = new Button { Style = Ui.Style("IconBtn"), Width = double.NaN, Height = double.NaN, Margin = new Thickness(-2, 0, 6, 0), Padding = new Thickness(0), Focusable = false, VerticalAlignment = VerticalAlignment.Center, Content = maskBox }.Named("mask-" + id, "Mask", "The mask: black parts are hidden. Click to paint on it, Shift+click to turn it off or on.");
        mask.On(async () =>
        {
            if (!shell.Ready()) return;
            if (shell.Editor.Doc!.ActiveLayerId != id) await shell.Run("select_layer", new JsonObject { ["layer_id"] = id });
            act(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? "mask.onOff" : "mask.add");
        });
        // Clipped layers stand a little to the right, with an arrow to the layer they show on.
        var hook = new System.Windows.Shapes.Path { Data = Geometry.Parse("M8,0 H4 A3,3 0 0 0 1,3 V13 M-2,10 L1,13 L4,10"), Stroke = Ui.Brush("Link"), StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(5, 2, 0, 0), IsHitTestVisible = false };
        var holder = Ui.Table("32 52 Auto * Auto Auto", "34", eye.At(), hook.At(0, 1), thumbBox.At(0, 1), mask.At(0, 2), words.At(0, 3), badge.At(0, 4), dressed.At(0, 5));
        var row = new Row { LayerId = id, Eye = eye, Thumb = thumb, ThumbBox = thumbBox, Mask = mask, MaskBox = maskBox, MaskThumb = maskThumb, MaskOff = maskOff, Words = words, Badge = badge, Dressed = dressed, Hook = hook, Holder = holder, Content = holder, ToolTip = "Drag to move the layer up or down. Double-click the name to rename it (F2)." };
        row.SetResourceReference(StyleProperty, typeof(ListBoxItem));
        ToolTipService.SetInitialShowDelay(row, 900);
        words.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2) return;
            e.Handled = true;
            Rename(row);
        };
        return row;
    }

    void Update(Row r, ImageDocument d, Layer l)
    {
        r.Words.Text = l.Name;
        r.Words.Foreground = Ui.Brush(l.Visible ? "Text" : "Off");
        r.Badge.Visibility = l.Text is null ? Visibility.Collapsed : Visibility.Visible;
        r.Dressed.Visibility = l.Effects is null ? Visibility.Collapsed : Visibility.Visible;
        bool clipped = Compositor.BaseOf(d.Layers, l) is not null;
        r.Hook.Visibility = clipped ? Visibility.Visible : Visibility.Collapsed;
        r.Holder.ColumnDefinitions[1].Width = new GridLength(clipped ? 70 : 52);
        r.ThumbBox.Margin = new Thickness(clipped ? 18 : 0, 0, 0, 0);
        AutomationProperties.SetName(r, l.Name + (l.Visible ? "" : " (hidden)") + (clipped ? " (clipped)" : ""));
        if (r.Eye.Content is null || r.Shown != l.Visible)
        {
            r.Eye.Content = Icons.Draw(l.Visible ? Icons.Eye : Icons.EyeOff, 17);
            r.Eye.Opacity = l.Visible ? 1 : 0.6;
            r.Eye.Named("eye-" + l.Id, (l.Visible ? "Hide " : "Show ") + l.Name, l.Visible ? "Hide layer" : "Show layer");
            r.Shown = l.Visible;
        }
        // A thicker line shows whether you paint on the layer or on its mask.
        bool active = d.ActiveLayerId == l.Id;
        Mark(r.ThumbBox, l.Mask is not null && active && !d.MaskActive);
        Mark(r.MaskBox, active && d.MaskActive);
        r.Mask.Visibility = l.Mask is null ? Visibility.Collapsed : Visibility.Visible;
        r.MaskOff.Visibility = l.MaskOn ? Visibility.Collapsed : Visibility.Visible;
        if (l.Mask is { } m && r.MaskVersion != m.Version)
        {
            r.MaskVersion = m.Version;
            Picture(r.MaskThumb, d, m);
        }
        if (r.Version == l.Version) return;
        r.Version = l.Version;
        if (l.Adjustment is { } change)
        {
            // It has no picture of its own, so it shows what kind of change it is.
            r.ThumbBox.Background = Ui.Brush("Raised");
            r.ThumbBox.Child = new Border { Width = 40, Height = 27, Child = Icons.Paint(AdjustPanel.Kind(change.Command).Icon, "Link", 17) };
            AutomationProperties.SetHelpText(r, "Adjustment layer: " + change.Label);
            return;
        }
        Picture(r.Thumb, d, l);
    }

    static void Mark(Border box, bool on)
    {
        box.BorderBrush = Ui.Brush(on ? "Link" : "InputLine");
        box.BorderThickness = new Thickness(on ? 2 : 1);
    }

    static void Picture(Image at, ImageDocument d, Layer l)
    {
        double s = Math.Min(80.0 / d.Width, 60.0 / d.Height);
        int w = Math.Max(1, (int)Math.Round(d.Width * s)), h = Math.Max(1, (int)Math.Round(d.Height * s));
        int level = s >= 1 ? 0 : Math.Max(0, (int)Math.Floor(Math.Log2(1 / s)));
        var from = l.Mip(level);
        var small = new Raster(w, h);
        using (var image = from.AsImage())
        using (var surface = small.OpenSurface())
            surface.Canvas.DrawImage(image, new SKRect(0, 0, from.Width, from.Height), new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear), null);
        GC.KeepAlive(from);
        at.Source = PictureClipboard.ToBitmap(small);
        (at.Width, at.Height) = (Math.Max(4, w / 2.0), Math.Max(4, h / 2.0));
    }

    public void RenameActive()
    {
        if (list.SelectedItem is Row r) Rename(r);
    }

    void Rename(Row row)
    {
        if (shell.Editor.Doc?.FindLayer(row.LayerId) is not { } layer) return;
        var box = new TextBox { Text = layer.Name, MaxLength = 80, Padding = new Thickness(5, 3, 5, 3) }.Named("layer-rename", "Layer name").At(0, 3);
        row.Words.Visibility = Visibility.Collapsed;
        row.Holder.Children.Add(box);
        bool done = false;
        void Finish(bool keep)
        {
            if (done) return;
            done = true;
            row.Holder.Children.Remove(box);
            row.Words.Visibility = Visibility.Visible;
            string name = box.Text.Trim();
            if (keep && name.Length > 0 && name != layer.Name) _ = shell.Run("rename_layer", new JsonObject { ["layer_id"] = layer.Id, ["name"] = name });
        }
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            Finish(e.Key == Key.Enter);
            row.Focus();
        };
        box.LostKeyboardFocus += (_, _) => Finish(true);
        box.Dispatcher.BeginInvoke(() =>
        {
            box.Focus();
            box.SelectAll();
        }, DispatcherPriority.Input);
    }
}

/// <summary>The chat with the AI.</summary>
public sealed class AiPanel : DockPanel
{
    readonly IShell shell;
    readonly SettingsStore store;
    readonly Assistant assistant;
    readonly Action openSettings;
    readonly StackPanel log = new();
    readonly ScrollViewer scroll;
    readonly TextBox input;
    readonly TextBlock state = Ui.Words("", "Help");
    readonly Button send, stop;
    readonly ComboBox provider;
    bool startOver;

    /// <summary>The place at the top left: for its own title, or for the tabs when it shares its place.</summary>
    public Border Lead { get; } = new();
    public UIElement Title { get; }

    public AiPanel(IShell shell, SettingsStore store, Assistant assistant, Action openSettings)
    {
        (this.shell, this.store, this.assistant, this.openSettings) = (shell, store, assistant, openSettings);
        provider = Form.Choice([("claude", "Claude"), ("local", "Local AI")], store.Current.AiProvider, v =>
        {
            store.Update(s => s with { AiProvider = v });
            ShowReadiness();
        }).Named("ai-provider", "Which AI to use", "Which AI to use");
        Title = Ui.Line(Icons.Paint(Icons.Spark, "Ember", 18), Ui.Words("AI Assistant", "PanelTitle").Margin(8));
        Lead.VerticalAlignment = VerticalAlignment.Center;
        var head = Ui.Table("* Auto", "Auto", Lead.At(),
            Ui.Line(provider, Ui.IconButton("ai-new-chat", "New chat", "New chat (forget this conversation)", Icons.Refresh, NewChat, 15).Margin(4), Ui.IconButton("ai-settings", "AI Settings", "AI Settings (Ctrl+K)", Icons.Gear, openSettings, 16)).At(0, 1)).Margin(10, 9, 6, 7);
        scroll = new ScrollViewer { Content = log, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(14, 0, 10, 0), Focusable = false }.Named("ai-log", "Conversation");
        AutomationProperties.SetLiveSetting(log, AutomationLiveSetting.Polite);
        input = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 46, BorderThickness = default, Background = Brushes.Transparent, Padding = new Thickness(10, 8, 6, 0), VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxLength = 20000, Tag = "Ask me to draw or change something" }.Named("ai-input", "Ask the AI");
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
            e.Handled = true;
            Send();
        };
        send = new Button { Content = "Send", Style = Ui.Style("PrimaryAi"), MinHeight = 28, Padding = new Thickness(16, 3, 16, 4) }.Named("ai-send", tip: "Send (Enter). Shift+Enter starts a new line.").On(Send);
        stop = new Button { Content = "Stop", MinHeight = 28, Padding = new Thickness(16, 3, 16, 4), Visibility = Visibility.Collapsed }.Named("ai-stop").On(assistant.Stop);
        // One box for the words and the button, which lights up as a whole while you type.
        var form = new Border
        {
            Background = Ui.Brush("Input"), BorderBrush = Ui.Brush("InputLine"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Margin = new Thickness(10, 8, 10, 10), Cursor = Cursors.IBeam,
            Child = Ui.Column(state.Margin(11, 7, 8, 0), Ui.Table("* Auto", "Auto", input.At(), Ui.Line(stop, send).At(0, 1)).Margin(0, 0, 6, 6)),
        };
        send.Cursor = stop.Cursor = Cursors.Arrow;
        send.VerticalAlignment = stop.VerticalAlignment = VerticalAlignment.Bottom;
        state.Visibility = Visibility.Collapsed;
        form.MouseLeftButtonDown += (_, _) => input.Focus();
        input.IsKeyboardFocusedChanged += (_, _) => form.BorderBrush = Ui.Brush(input.IsKeyboardFocused ? "Link" : "InputLine");
        SetDock(head, Dock.Top);
        SetDock(form, Dock.Bottom);
        Children.Add(head);
        Children.Add(form);
        Children.Add(scroll);
        shell.Editor.Changed += (c, _) =>
        {
            if ((c & Change.Document) != 0) ShowReadiness();
        };
        ShowReadiness();
    }

    public void FocusInput() => input.Focus();

    /// <summary>Puts words in the box without sending them. What was already there stays.</summary>
    public void Suggest(string words)
    {
        input.Text = input.Text.Trim().Length == 0 ? words : input.Text.TrimEnd() + "\n" + words;
        input.CaretIndex = input.Text.Length;
    }

    public void NewChat()
    {
        if (assistant.Running)
        {
            startOver = true; // as soon as it has stopped
            assistant.Stop();
            return;
        }
        assistant.NewChat();
        log.Children.Clear();
        ShowReadiness();
    }

    /// <summary>A friendly note at the top of an empty chat about what's needed.</summary>
    public void ShowReadiness()
    {
        if (log.Children.OfType<Message>().Any(m => m.Kind != "note")) return;
        log.Children.Clear();
        var s = store.Current;
        string name = s.AiProvider == "local" ? "Local AI" + (s.LocalModel.Length > 0 ? $" ({s.LocalModel})" : "") : "Claude";
        if (s.AiProvider == "claude" && !store.HasApiKey) Add("note", "To use Claude, add your API key.", settings: true);
        else if (s.AiProvider == "local" && s.LocalModel.Length == 0) Add("note", "To use a local model, start Ollama or LM Studio, then choose a model in AI Settings.", settings: true);
        else if (shell.Editor.Doc is null) Add("note", $"{name} is ready. Create or open an image, then ask for something to be drawn.");
        else
        {
            Add("note", $"{name} is ready. For example:");
            var ideas = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            foreach (string idea in new[] { "Draw a sunset", "Make it warmer", "Add a title", "Remove the background" })
                ideas.Children.Add(new Button { Content = idea, Style = Ui.Style("ChipBtn") }.Named("idea-" + ideas.Children.Count, idea, "Puts these words in the box below, so you can change them before you send them").On(() =>
                {
                    input.Text = idea;
                    input.CaretIndex = idea.Length;
                    input.Dispatcher.BeginInvoke(DispatcherPriority.Background, FocusInput); // after the click has given the keyboard back to the picture
                }));
            log.Children.Add(new Message { Kind = "note", Child = ideas });
        }
    }

    sealed class Message : Border
    {
        public required string Kind { get; init; }
    }

    void Add(string kind, string text, bool settings = false)
    {
        // The words can be selected and copied.
        var words = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = default, Background = Brushes.Transparent, Padding = default, IsTabStop = false,
            Foreground = Ui.Brush(kind switch { "error" or "failed" => "Danger", "step" => "Good", "note" => "Dim", "user" => "Text", _ => "Text" }),
        };
        AutomationProperties.SetName(words, kind switch { "user" => "You", "assistant" => "AI", _ => kind });
        words.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate TargetType='TextBox' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'><ScrollViewer x:Name='PART_ContentHost' HorizontalScrollBarVisibility='Disabled' VerticalScrollBarVisibility='Disabled' /></ControlTemplate>");
        words.PreviewMouseWheel += (_, e) =>
        {
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta);
            e.Handled = true;
        };
        var body = Ui.Column(words);
        if (settings) body.Children.Add(new Button { Content = "Open AI Settings", MinHeight = 28, Padding = new Thickness(12, 3, 12, 4), HorizontalAlignment = HorizontalAlignment.Left }.Named("open-ai-settings").On(openSettings).Margin(0, 8));
        bool small = kind is "step" or "failed";
        if (small) words.Text = (kind == "step" ? "✓ " : "✕ ") + text;
        log.Children.Add(new Message
        {
            Kind = kind, Child = body, CornerRadius = kind == "user" ? new CornerRadius(12, 12, 4, 12) : new CornerRadius(12, 12, 12, 4), Margin = new Thickness(kind == "user" ? 28 : 0, 0, 0, small ? 2 : 8), Padding = small ? new Thickness(4, 1, 4, 1) : new Thickness(12, 8, 12, 9),
            Background = kind switch { "user" => Ui.Brush("Chosen"), "assistant" => Ui.Brush("Hover"), "note" => Ui.Brush("Bar"), _ => Brushes.Transparent },
        });
        if (kind == "note") scroll.ScrollToTop();
        else scroll.ScrollToEnd();
    }

    async void Send()
    {
        string text = input.Text.Trim();
        if (text.Length == 0 || assistant.Running) return;
        if (shell.Editor.Doc is null)
        {
            Add("error", "Create or open an image first (File > New or File > Open).");
            return;
        }
        if (store.Current.AiProvider == "claude" && !store.HasApiKey)
        {
            Add("note", "Add your Claude API key first.", settings: true);
            return;
        }
        if (!shell.Ready()) return;
        foreach (var n in log.Children.OfType<Message>().Where(m => m.Kind == "note").ToList()) log.Children.Remove(n);
        Add("user", text);
        input.Clear();
        SetBusy(true);
        int steps = 0;
        try
        {
            await assistant.Ask(text, store.Current, e =>
            {
                switch (e.Kind)
                {
                    case AssistantEventKind.Text: Add("assistant", e.Text); break;
                    case AssistantEventKind.Error: Add("error", e.Text); break;
                    case AssistantEventKind.Tool:
                        steps++;
                        state.Text = $"Working... ({steps} step{(steps == 1 ? "" : "s")})";
                        if (e.Tool is "view_canvas" or "get_document_info") return; // looking, not changing
                        Add(e.Problem is null ? "step" : "failed", e.Problem is null ? e.Text : $"{e.Text}: {e.Problem}");
                        break;
                }
            });
        }
        finally
        {
            SetBusy(false);
            if (startOver) NewChat();
            startOver = false;
            if (IsKeyboardFocusWithin || Keyboard.FocusedElement is null or Window) input.Focus();
        }
    }

    void SetBusy(bool busy)
    {
        send.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        stop.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        input.IsReadOnly = busy;
        input.Opacity = busy ? 0.6 : 1;
        provider.IsEnabled = !busy;
        state.Text = busy ? "Working..." : "";
        state.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }
}
