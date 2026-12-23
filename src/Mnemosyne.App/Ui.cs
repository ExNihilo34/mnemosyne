using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;

namespace Mnemosyne.App;

/// <summary>Small helpers for building windows in code.</summary>
public static class Ui
{
    /// <summary>A double-click on the slider puts it back.</summary>
    public static void BackOnDoubleClick(this Slider slider, Action back)
    {
        bool twice = false;
        slider.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, e) => twice = e.ClickCount >= 2), true);
        // Not before the button is up again: until then the slider still follows the mouse.
        slider.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, _) =>
        {
            if (twice) slider.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, back);
            twice = false;
        }), true);
    }

    public static Brush Brush(string name) => (Brush)Application.Current.FindResource(name);
    public static Style Style(string name) => (Style)Application.Current.FindResource(name);

    /// <summary>Small light squares, the usual sign for "nothing here, you see through it".</summary>
    public static readonly Brush Checker = MakeChecker();

    static DrawingBrush MakeChecker()
    {
        var squares = new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 4, 4)), new RectangleGeometry(new Rect(4, 4, 4, 4)) } };
        var drawing = new DrawingGroup { Children = { new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 8, 8))), new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0)), null, squares) } };
        var b = new DrawingBrush(drawing) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 8, 8) };
        b.Freeze();
        return b;
    }

    public static T At<T>(this T e, int row = 0, int column = 0, int span = 1) where T : UIElement
    {
        Grid.SetRow(e, row);
        Grid.SetColumn(e, column);
        Grid.SetColumnSpan(e, span);
        return e;
    }

    public static T Margin<T>(this T e, double left, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement
    {
        e.Margin = new Thickness(left, top, right, bottom);
        return e;
    }

    /// <summary>Gives a control a name for screen readers and tests, and a tip for the mouse.</summary>
    public static T Named<T>(this T e, string id, string? name = null, string? tip = null) where T : FrameworkElement
    {
        AutomationProperties.SetAutomationId(e, id);
        if (name is not null) AutomationProperties.SetName(e, name);
        if (tip is not null) e.ToolTip = tip;
        return e;
    }

    public static T On<T>(this T b, Action click) where T : System.Windows.Controls.Primitives.ButtonBase
    {
        b.Click += (_, _) => click();
        return b;
    }

    public static TextBlock Words(string text, string? style = null, double size = 0, bool bold = false, string? color = null)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (style is not null) t.Style = Style(style);
        if (size > 0) t.FontSize = size;
        if (bold) t.FontWeight = FontWeights.SemiBold;
        if (color is not null) t.Foreground = Brush(color);
        return t;
    }

    public static StackPanel Column(params UIElement[] children) => Fill(new StackPanel(), children);
    public static StackPanel Line(params UIElement[] children) => Fill(new StackPanel { Orientation = Orientation.Horizontal }, children);

    static StackPanel Fill(StackPanel p, UIElement[] children)
    {
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static Grid Table(string columns, string rows, params UIElement[] children)
    {
        var g = new Grid();
        var convert = new GridLengthConverter();
        foreach (var c in columns.Split(' ', StringSplitOptions.RemoveEmptyEntries)) g.ColumnDefinitions.Add(new ColumnDefinition { Width = (GridLength)convert.ConvertFromInvariantString(c)! });
        foreach (var r in rows.Split(' ', StringSplitOptions.RemoveEmptyEntries)) g.RowDefinitions.Add(new RowDefinition { Height = (GridLength)convert.ConvertFromInvariantString(r)! });
        foreach (var c in children) g.Children.Add(c);
        return g;
    }

    public static Button IconButton(string id, string name, string tip, Geometry icon, Action click, double size = 14) =>
        new Button { Style = Style("IconBtn"), Content = Icons.Draw(icon, size) }.Named(id, name, tip).On(click);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    /// <summary>Gives a window the dark title bar that matches the rest of the program.</summary>
    public static void DarkTitleBar(Window window)
    {
        void Apply()
        {
            nint h = new WindowInteropHelper(window).Handle;
            int on = 1, color = 0x2C2826; // #26282C, as blue-green-red
            _ = DwmSetWindowAttribute(h, 20, ref on, 4);
            _ = DwmSetWindowAttribute(h, 35, ref color, 4);
        }
        if (new WindowInteropHelper(window).Handle != 0) Apply();
        else window.SourceInitialized += (_, _) => Apply();
    }
}

/// <summary>The icons, drawn as shapes in a 24 x 24 square.</summary>
public static class Icons
{
    static Geometry Solid(string path)
    {
        var g = Geometry.Parse("F1 " + path);
        g.Freeze();
        return g;
    }

    static Geometry Lines(string path, double width = 2, double[]? dashes = null)
    {
        var pen = new Pen(Brushes.Black, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        if (dashes is not null) (pen.DashStyle, pen.DashCap) = (new DashStyle(dashes, 0), PenLineCap.Flat);
        var g = Geometry.Parse(path).GetWidenedPathGeometry(pen, 0.02, ToleranceType.Absolute);
        g.Freeze();
        return g;
    }

    static Geometry Both(params Geometry[] parts)
    {
        var g = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var p in parts) g.Children.Add(p);
        g.Freeze();
        return g;
    }

    public static readonly IReadOnlyDictionary<string, Geometry> Tools = new Dictionary<string, Geometry>
    {
        ["move"] = Both(Lines("M12,3 V21 M3,12 H21", 1.8), Lines("M9,5.5 L12,2.5 L15,5.5 M9,18.5 L12,21.5 L15,18.5 M5.5,9 L2.5,12 L5.5,15 M18.5,9 L21.5,12 L18.5,15", 1.8)),
        ["marquee"] = Lines("M4,5 H20 V19 H4 Z", 2, [1.8, 1.2]),
        ["lasso"] = Lines("M12,4 C17,4 20.5,6.4 20.5,9.5 C20.5,12.6 17,15 12,15 C7,15 3.5,12.6 3.5,9.5 C3.5,6.4 7,4 12,4 M8,14.5 C6.6,17 8.5,20.5 12,20.5", 1.9),
        ["wand"] = Both(Lines("M4,20 L14,10", 2.6), Solid("M17.5,1.5 L18.7,5.3 L22.5,6.5 L18.7,7.7 L17.5,11.5 L16.3,7.7 L12.5,6.5 L16.3,5.3 Z"), Solid("M8,3 L8.6,5 L10.6,5.6 L8.6,6.2 L8,8.2 L7.4,6.2 L5.4,5.6 L7.4,5 Z")),
        ["crop"] = Lines("M6.5,2 V17.5 H22 M2,6.5 H17.5 V22"),
        ["eyedropper"] = Both(Solid("M20.7,3.3 C22,4.6 22,6.6 20.7,7.9 L18,10.6 L19,11.6 L17.2,13.4 L10.6,6.8 L12.4,5 L13.4,6 L16.1,3.3 C17.4,2 19.4,2 20.7,3.3 Z"), Lines("M12,9.8 L4.6,17.2 L3.8,20.2 L6.8,19.4 L14.2,12", 1.8)),
        ["brush"] = Solid("M21,3 C18,4.6 12.6,9.6 10,12.8 L12.4,15.2 C15.6,12.6 19.8,6.6 21,3 Z M8.6,14 C6.2,13.8 4.6,15.4 4.4,17.6 C4.3,19 3.6,20 2.4,20.4 C5.6,21.8 10.6,21 11.2,16.6 Z"),
        ["clone"] = Solid("M5,18.5 H19 V21 H5 Z M5,16.5 V14.5 C5,13.6 5.7,13 6.6,13 H9.6 C10.4,11.8 10.2,10.4 9.5,9.2 C8,6.6 9.4,3 12,3 C14.6,3 16,6.6 14.5,9.2 C13.8,10.4 13.6,11.8 14.4,13 H17.4 C18.3,13 19,13.6 19,14.5 V16.5 Z"),
        ["heal"] = Both(Lines("M14.2,3.9 A4.2,4.2 0 0 1 20.1,9.8 L9.8,20.1 A4.2,4.2 0 0 1 3.9,14.2 Z M8.6,9.5 L14.5,15.4", 1.8), Solid("M12,8.8 A1.1,1.1 0 1 1 11.99,8.8 Z M14.6,11.4 A1.1,1.1 0 1 1 14.59,11.4 Z M12,11.6 A1.1,1.1 0 1 1 11.99,11.6 Z")),
        ["eraser"] = Both(Lines("M14,4 L20.5,10.5 L12,19 H7.5 L3.5,15 Z M11,20 H21", 1.9), Solid("M14,4 L20.5,10.5 L15.5,15.5 L9,9 Z")),
        ["gradient"] = Both(Lines("M3.5,5.5 H20.5 V18.5 H3.5 Z", 1.4), Solid("M4,6 H8 V18 H4 Z M9,6 H11.2 V18 H9 Z M12.4,6 H13.9 V18 H12.4 Z M15.4,6 H16.3 V18 H15.4 Z M18,6 H18.5 V18 H18 Z")),
        ["bucket"] = Both(Lines("M4.5,11 L11.5,4 L18.5,11 L11.5,18 Z M8.5,3 L11.5,6", 1.8), Solid("M4.5,11 H18.5 L11.5,18 Z M20.5,14 C21.6,15.8 22.4,17 22.4,18.2 A1.9,1.9 0 0 1 18.6,18.2 C18.6,17 19.4,15.8 20.5,14 Z")),
        ["text"] = Solid("M4,4 H20 V8.5 H18 V6.2 H13.2 V18 H15.4 V20 H8.6 V18 H10.8 V6.2 H6 V8.5 H4 Z"),
        ["shape"] = Both(Lines("M3.5,9 H15 V20.5 H3.5 Z", 1.8), Solid("M15.5,2.5 A6,6 0 1 1 15.49,2.5 Z")),
        ["hand"] = Solid("M8,11 V5 A1.5,1.5 0 0 1 11,5 V10 H11.4 V3.5 A1.5,1.5 0 0 1 14.4,3.5 V10 H14.8 V5 A1.5,1.5 0 0 1 17.8,5 V11 H18.2 V8 A1.4,1.4 0 0 1 21,8 V14 C21,18.6 18.2,21.5 14,21.5 C10.6,21.5 8.8,20.2 7.4,17.6 L4,11.6 A1.5,1.5 0 0 1 6.5,10 L8,12 Z"),
        ["zoom"] = Lines("M10,4 A6,6 0 1 1 9.99,4 Z M14.6,14.6 L20.5,20.5 M10,7.4 V12.6 M7.4,10 H12.6"),
    };

    public static readonly Geometry Fit = Lines("M4,9 V4 H9 M15,4 H20 V9 M20,15 V20 H15 M9,20 H4 V15"), Plus = Lines("M12,5 V19 M5,12 H19", 2.4), Minus = Lines("M5,12 H19", 2.4), Trash = Lines("M4,6.5 H20 M9,6.5 V4 H15 V6.5 M6,6.5 L7,20.5 H17 L18,6.5 M10,10.5 V16.5 M14,10.5 V16.5", 1.9),
        Copy = Lines("M9,9 H20 V20 H9 Z M15,9 V4 H4 V15 H9", 1.9), Up = Lines("M12,19 V5 M6,11 L12,5 L18,11", 2.2), Down = Lines("M12,5 V19 M6,13 L12,19 L18,13", 2.2),
        Mask = Both(Lines("M3.5,5 H20.5 V19 H3.5 Z", 1.9), Solid("M12,8.2 A3.8,3.8 0 1 1 11.99,8.2 Z")),
        Eye = Both(Lines("M2.5,12 C6,6 18,6 21.5,12 C18,18 6,18 2.5,12 Z", 1.8), Solid("M12,9 A3,3 0 1 1 11.99,9 Z")), EyeOff = Lines("M2.5,12 C6,6 18,6 21.5,12 C18,18 6,18 2.5,12 Z M4,20 L20,4", 1.5),
        Refresh = Lines("M19.5,12 A7.5,7.5 0 1 1 16.8,6.2 M17.4,2.6 V7 H13", 2),
        Gear = Both(Lines("M12,8.6 A3.4,3.4 0 1 1 11.99,8.6 Z", 1.9), Lines("M12,2.8 V5.4 M12,18.6 V21.2 M2.8,12 H5.4 M18.6,12 H21.2 M5.5,5.5 L7.3,7.3 M16.7,16.7 L18.5,18.5 M5.5,18.5 L7.3,16.7 M16.7,7.3 L18.5,5.5", 2.4), Lines("M12,5.6 A6.4,6.4 0 1 1 11.99,5.6 Z", 1.7)),
        Swap = Lines("M4,8.5 H19 M15,4.5 L19,8.5 L15,12.5 M20,16.5 H5 M9,12.5 L5,16.5 L9,20.5", 1.9);

    /// <summary>An icon that takes the text color of the button around it.</summary>
    public static FrameworkElement Draw(Geometry g, double size = 18)
    {
        var p = new System.Windows.Shapes.Path { Data = g };
        p.SetBinding(System.Windows.Shapes.Shape.FillProperty, new System.Windows.Data.Binding { Path = new PropertyPath(Control.ForegroundProperty), RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Control), 1) });
        return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { p } } };
    }
}

/// <summary>
/// The colored part of a slider. It starts at the left, or at 0 when the slider goes both ways, so "no change" looks like no change.
/// </summary>
public sealed class SliderFill : FrameworkElement
{
    const double Thumb = 14, Bar = 4;

    public Brush? Fill { get; set; }
    public Brush? Mark { get; set; }

    Slider? slider;

    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);
        if (slider is not null || TemplatedParent is not Slider s) return;
        slider = s;
        s.ValueChanged += (_, _) => InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (slider is not { } s || s.Maximum <= s.Minimum) return;
        double room = Math.Max(0, ActualWidth - Thumb), middle = ActualHeight / 2;
        double At(double v) => Thumb / 2 + room * (v - s.Minimum) / (s.Maximum - s.Minimum);
        bool bothWays = s.Minimum < 0 && s.Maximum > 0;
        double from = bothWays ? At(0) : 0, to = At(s.Value);
        dc.DrawRoundedRectangle(Fill, null, new Rect(new Point(Math.Min(from, to), middle - Bar / 2), new Point(Math.Max(from, to), middle + Bar / 2)), Bar / 2, Bar / 2);
        if (bothWays) dc.DrawRectangle(Mark, null, new Rect(Math.Round(from) - 1, middle - 5, 2, 10));
    }
}
