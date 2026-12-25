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
    public static FontFamily Font(string name) => (FontFamily)Application.Current.FindResource(name);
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

    /// <summary>Tells Windows whether this is a dark or a light window, with round corners and a thin edge.</summary>
    public static void Frame(Window window)
    {
        static int Bgr(string name) => ((SolidColorBrush)Brush(name)).Color is var c ? c.B << 16 | c.G << 8 | c.R : 0;
        void Apply()
        {
            nint h = new WindowInteropHelper(window).Handle;
            int on = Look.Day ? 0 : 1, round = 2, back = Bgr("App"), edge = Bgr(Look.Day ? "Line" : "InputLine");
            _ = DwmSetWindowAttribute(h, 20, ref on, 4);
            _ = DwmSetWindowAttribute(h, 33, ref round, 4);
            _ = DwmSetWindowAttribute(h, 34, ref edge, 4);
            _ = DwmSetWindowAttribute(h, 35, ref back, 4);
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

    static Geometry Aligned(string path) => Lines(path, 1.5);

    static Geometry Both(params Geometry[] parts)
    {
        var g = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var p in parts) g.Children.Add(p);
        g.Freeze();
        return g;
    }

    // All tools are drawn with the same thin, round line, so they look like one family.
    const double Thin = 1.65;

    public static readonly IReadOnlyDictionary<string, Geometry> Tools = new Dictionary<string, Geometry>
    {
        ["move"] = Lines("M12,3 V21 M3,12 H21 M9,5.8 L12,2.8 L15,5.8 M9,18.2 L12,21.2 L15,18.2 M5.8,9 L2.8,12 L5.8,15 M18.2,9 L21.2,12 L18.2,15", Thin),
        ["marquee"] = Lines("M6.5,4 H17.5 A2.5,2.5 0 0 1 20,6.5 V17.5 A2.5,2.5 0 0 1 17.5,20 H6.5 A2.5,2.5 0 0 1 4,17.5 V6.5 A2.5,2.5 0 0 1 6.5,4 Z", Thin, [2, 1.75]),
        ["lasso"] = Lines("M12,4 C17,4 20.5,6.4 20.5,9.5 C20.5,12.6 17,15 12,15 C7,15 3.5,12.6 3.5,9.5 C3.5,6.4 7,4 12,4 M8,14.5 C6.6,17 8.5,20.5 12,20.5", Thin),
        ["wand"] = Both(Lines("M3.8,20.2 L13.2,10.8", Thin + 0.35), Solid("M17,2.2 L18.3,6 L22.1,7.3 L18.3,8.6 L17,12.4 L15.7,8.6 L11.9,7.3 L15.7,6 Z"), Solid("M7.5,3 L8.2,5.1 L10.3,5.8 L8.2,6.5 L7.5,8.6 L6.8,6.5 L4.7,5.8 L6.8,5.1 Z"), Solid("M18.5,15 L19.1,16.9 L21,17.5 L19.1,18.1 L18.5,20 L17.9,18.1 L16,17.5 L17.9,16.9 Z")),
        ["crop"] = Lines("M6.5,2.5 V15.5 A2,2 0 0 0 8.5,17.5 H21.5 M2.5,6.5 H15.5 A2,2 0 0 1 17.5,8.5 V21.5", Thin),
        ["eyedropper"] = Lines("M10.8,6.8 L17.2,13.2 M12.8,8.8 L16.6,5 A1.7,1.7 0 0 1 19,7.4 L15.2,11.2 M12.2,8.2 L4.8,15.6 L3.6,20.4 L8.4,19.2 L15.8,11.8", Thin),
        ["brush"] = Lines("M20.6,3.4 C16.6,5 11.6,9.6 9.6,12.8 L11.4,14.6 C14.6,12.4 19.2,7.4 20.6,3.4 Z M8.8,13.4 C6.4,13.2 5,15 4.9,17 C4.8,18.6 4.2,19.6 3,20.2 C6.4,21.6 10.8,20.4 10.8,15.4", Thin),
        ["clone"] = Lines("M5,20.6 H19 M5.4,17.2 V15.6 A1.8,1.8 0 0 1 7.2,13.8 H9 C10.2,12.2 10,10.6 9.3,9.3 A3.6,3.6 0 1 1 14.7,9.3 C14,10.6 13.8,12.2 15,13.8 H16.8 A1.8,1.8 0 0 1 18.6,15.6 V17.2 Z", Thin),
        ["heal"] = Both(Lines("M14.2,3.9 A4.2,4.2 0 0 1 20.1,9.8 L9.8,20.1 A4.2,4.2 0 0 1 3.9,14.2 Z M8.6,9.5 L14.5,15.4", Thin), Solid("M12,8.8 A0.95,0.95 0 1 1 11.99,8.8 Z M14.6,11.4 A0.95,0.95 0 1 1 14.59,11.4 Z M12,11.6 A0.95,0.95 0 1 1 11.99,11.6 Z")),
        ["retouch"] = Both(Lines("M9.5,13.2 V20.6 M9.5,3.6 A4.8,4.8 0 1 1 9.49,3.6 Z", Thin), Solid("M9.5,3.6 A4.8,4.8 0 0 0 9.5,13.2 Z"), Lines("M17.4,14.6 V20.6 M14.4,17.6 H20.4", Thin)),
        ["eraser"] = Lines("M12.9,4.9 A1.8,1.8 0 0 1 15.4,4.9 L19.6,9.1 A1.8,1.8 0 0 1 19.6,11.6 L12.2,19 H8 L4.4,15.4 A1.8,1.8 0 0 1 4.4,12.9 Z M8.6,9.2 L15.3,15.9 M12.2,20.4 H20", Thin),
        ["gradient"] = Both(Lines("M6,5 H18 A2.5,2.5 0 0 1 20.5,7.5 V16.5 A2.5,2.5 0 0 1 18,19 H6 A2.5,2.5 0 0 1 3.5,16.5 V7.5 A2.5,2.5 0 0 1 6,5 Z", Thin), Solid("M5,6.5 H8.2 V17.5 H5 Z M9.8,6.5 H12 V17.5 H9.8 Z M13.8,6.5 H15.1 V17.5 H13.8 Z M17,6.5 H17.6 V17.5 H17 Z")),
        ["bucket"] = Both(Lines("M10.6,4.9 A1.3,1.3 0 0 1 12.4,4.9 L18.5,11 L11.5,18 L4.9,11.6 A1.3,1.3 0 0 1 4.9,9.8 Z M4.6,11 H18.4 M8.4,2.8 L11.5,5.9", Thin), Solid("M20.4,14 C21.5,15.8 22.2,17 22.2,18.2 A1.8,1.8 0 0 1 18.6,18.2 C18.6,17 19.3,15.8 20.4,14 Z")),
        ["text"] = Lines("M5,7.8 V5 H19 V7.8 M12,5 V19.4 M9.2,19.4 H14.8", Thin + 0.15),
        ["shape"] = Lines("M8.7,9.6 H5.4 A1.8,1.8 0 0 0 3.6,11.4 V18.6 A1.8,1.8 0 0 0 5.4,20.4 H12.6 A1.8,1.8 0 0 0 14.4,18.6 V15.2 M14.9,3.6 A5.6,5.6 0 1 1 14.89,3.6 Z", Thin),
        ["hand"] = Lines("M8,12.6 V6 A1.5,1.5 0 0 1 11,6 V11 M11,10.6 V4.5 A1.5,1.5 0 0 1 14,4.5 V11 M14,10.6 V5.6 A1.5,1.5 0 0 1 17,5.6 V12 M17,9 A1.5,1.5 0 0 1 20,9 V14.4 C20,18.4 17.6,21 14,21 C10.8,21 9.2,19.8 7.8,17.4 L4.7,12.6 A1.5,1.5 0 0 1 7.1,10.8 L8,12.2", Thin),
        ["zoom"] = Lines("M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.4,15.4 L20.4,20.4 M10.5,7.8 V13.2 M7.8,10.5 H13.2", Thin),
    };

    /// <summary>The sign for everything that is AI. It is the star in the icon of the program.</summary>
    public static readonly Geometry Spark = Both(Solid("M10.5,3 L12.6,9.4 L19,11.5 L12.6,13.6 L10.5,20 L8.4,13.6 L2,11.5 L8.4,9.4 Z"), Solid("M18.6,2.6 L19.5,5.1 L22,6 L19.5,6.9 L18.6,9.4 L17.7,6.9 L15.2,6 L17.7,5.1 Z"));

    public static readonly Geometry Picture = Lines("M6,4.5 H18 A2.5,2.5 0 0 1 20.5,7 V17 A2.5,2.5 0 0 1 18,19.5 H6 A2.5,2.5 0 0 1 3.5,17 V7 A2.5,2.5 0 0 1 6,4.5 Z M4,16.5 L8.8,11.7 L15.6,18.6 M13.4,16.2 L16.2,13.4 L20,17.2 M15.6,8.2 A0.9,0.9 0 1 1 15.59,8.2 Z", 1.5),
        Folder = Lines("M3.5,17.5 V6.5 A1.8,1.8 0 0 1 5.3,4.7 H9.4 L11.8,7.3 H18.7 A1.8,1.8 0 0 1 20.5,9.1 V17.5 A1.8,1.8 0 0 1 18.7,19.3 H5.3 A1.8,1.8 0 0 1 3.5,17.5 Z", 1.7);

    public static readonly Geometry Sliders = Lines("M4,7 H11 M17,7 H20 M4,17 H7 M13,17 H20 M14,4.5 A2.5,2.5 0 1 1 13.99,4.5 M10,14.5 A2.5,2.5 0 1 1 9.99,14.5");
    public static readonly Geometry Fit = Lines("M4,9 V4 H9 M15,4 H20 V9 M20,15 V20 H15 M9,20 H4 V15"), Plus = Lines("M12,5 V19 M5,12 H19", 1.9), Minus = Lines("M5,12 H19", 1.9), Trash = Lines("M4,6.5 H20 M9,6.5 V4 H15 V6.5 M6,6.5 L7,20.5 H17 L18,6.5 M10,10.5 V16.5 M14,10.5 V16.5", 1.9),
        Copy = Lines("M9,9 H20 V20 H9 Z M15,9 V4 H4 V15 H9", 1.9), Up = Lines("M12,19 V5 M6,11 L12,5 L18,11", 2.2), Down = Lines("M12,5 V19 M6,13 L12,19 L18,13", 2.2),
        Mask = Both(Lines("M3.5,5 H20.5 V19 H3.5 Z", 1.9), Solid("M12,8.2 A3.8,3.8 0 1 1 11.99,8.2 Z")),
        Eye = Both(Lines("M2.5,12 C6,6 18,6 21.5,12 C18,18 6,18 2.5,12 Z", 1.8), Solid("M12,9 A3,3 0 1 1 11.99,9 Z")), EyeOff = Lines("M2.5,12 C6,6 18,6 21.5,12 C18,18 6,18 2.5,12 Z M4,20 L20,4", 1.5),
        Refresh = Lines("M19.5,12 A7.5,7.5 0 1 1 16.8,6.2 M17.4,2.6 V7 H13", 2),
        Gear = Both(Lines("M12,8.6 A3.4,3.4 0 1 1 11.99,8.6 Z", 1.9), Lines("M12,2.8 V5.4 M12,18.6 V21.2 M2.8,12 H5.4 M18.6,12 H21.2 M5.5,5.5 L7.3,7.3 M16.7,16.7 L18.5,18.5 M5.5,18.5 L7.3,16.7 M16.7,7.3 L18.5,5.5", 2.4), Lines("M12,5.6 A6.4,6.4 0 1 1 11.99,5.6 Z", 1.7)),
        Light = Lines("M12,8 A4,4 0 1 1 11.99,8 Z M12,2.8 V4.6 M12,19.4 V21.2 M2.8,12 H4.6 M19.4,12 H21.2 M5.5,5.5 L6.8,6.8 M17.2,17.2 L18.5,18.5 M5.5,18.5 L6.8,17.2 M17.2,6.8 L18.5,5.5", 1.7),
        Levels = Lines("M3.5,20 H20.5 M6,16.6 V13 M9,16.6 V8 M12,16.6 V4.5 M15,16.6 V9.5 M18,16.6 V13.5", 1.7), Curves = Lines("M4,3.5 V20 H20.5 M7,17 C13,17 11,6.5 19.5,6", 1.7),
        Contrast = Both(Lines("M12,4 A8,8 0 1 1 11.99,4 Z", 1.7), Solid("M12,4 A8,8 0 0 1 12,20 Z")), Drop = Lines("M12,3.5 C15.5,8 18,11 18,14.3 A6,6 0 0 1 6,14.3 C6,11 8.5,8 12,3.5 Z", 1.7),
        DropOff = Lines("M12,3.5 C15.5,8 18,11 18,14.3 A6,6 0 0 1 6,14.3 C6,11 8.5,8 12,3.5 Z M4,20 L20,4", 1.5), Invert = Both(Lines("M4.5,4.5 H19.5 V19.5 H4.5 Z", 1.7), Solid("M4.5,19.5 L19.5,4.5 V19.5 Z")),
        Steps = Lines("M3.5,19.5 V15 H9 V10.5 H14.5 V6 H20.5", 1.7), Half = Both(Lines("M4.5,4.5 H19.5 V19.5 H4.5 Z", 1.7), Solid("M4.5,4.5 H12 V19.5 H4.5 Z")),
        Close = Lines("M6,6 L18,18 M18,6 L6,18", 1.9), Done = Lines("M5,12.5 L10,17.5 L19,7", 2.3),
        Search = Lines("M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.4,15.4 L20.4,20.4", 2),
        Compare = Both(Lines("M4,5 H20 V19 H4 Z M12,2.5 V21.5", 1.6), Solid("M4,5 H12 V19 H4 Z")),
        FlipAcross = Aligned("M12,3.5 V20.5 M8.6,6.5 L3.2,17.5 H8.6 Z M15.4,6.5 L20.8,17.5 H15.4 Z"), FlipDown = Aligned("M3.5,12 H20.5 M6.5,8.6 L17.5,3.2 V8.6 Z M6.5,15.4 L17.5,20.8 V15.4 Z"),
        AlignLeft = Aligned("M4,3.5 V20.5 M8,6.5 H20 V10 H8 Z M8,14 H15 V17.5 H8 Z"), AlignCenter = Aligned("M12,3.5 V6.5 M12,10 V14 M12,17.5 V20.5 M5,6.5 H19 V10 H5 Z M8,14 H16 V17.5 H8 Z"), AlignRight = Aligned("M20,3.5 V20.5 M4,6.5 H16 V10 H4 Z M9,14 H16 V17.5 H9 Z"),
        AlignTop = Aligned("M3.5,4 H20.5 M6.5,8 V20 H10 V8 Z M14,8 V15 H17.5 V8 Z"), AlignMiddle = Aligned("M3.5,12 H6.5 M10,12 H14 M17.5,12 H20.5 M6.5,5 V19 H10 V5 Z M14,8 V16 H17.5 V8 Z"), AlignBottom = Aligned("M3.5,20 H20.5 M6.5,4 V16 H10 V4 Z M14,9 V16 H17.5 V9 Z"),
        Swap = Lines("M4,8.5 H19 M15,4.5 L19,8.5 L15,12.5 M20,16.5 H5 M9,12.5 L5,16.5 L9,20.5", 1.9);

    /// <summary>An icon in one of the colors of the theme.</summary>
    public static FrameworkElement Paint(Geometry g, string brush, double size = 18) =>
        new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { new System.Windows.Shapes.Path { Data = g, Fill = Ui.Brush(brush) } } } };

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
