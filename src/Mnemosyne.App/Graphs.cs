using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mnemosyne.Core;

namespace Mnemosyne.App;

/// <summary>The graph in the Levels dialog: how much of the picture is dark, medium and bright.</summary>
public class ToneGraph : FrameworkElement
{
    protected const double Side = 256;
    int[] histogram;
    double black, white = 255;

    public ToneGraph(int[] histogram, double height)
    {
        this.histogram = histogram;
        (Width, Height) = (Side, height);
        SnapsToDevicePixels = true;
        HorizontalAlignment = HorizontalAlignment.Center;
    }

    public void Show(int[] tones)
    {
        histogram = tones;
        InvalidateVisual();
    }

    public void Mark(double blackPoint, double whitePoint)
    {
        (black, white) = (blackPoint, whitePoint);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Ui.Brush("Input"), null, new Rect(0, 0, Side, Height));
        // The tallest bar is ignored when it towers over the rest (a plain white background, say), so the rest stays readable.
        var sorted = histogram.OrderDescending().Take(2).ToArray();
        double top = Math.Max(1, sorted[0] > sorted[1] * 4.0 ? sorted[1] : sorted[0]);
        var bars = new StreamGeometry();
        using (var g = bars.Open())
        {
            g.BeginFigure(new Point(0, Height), true, true);
            for (int v = 0; v < 256; v++)
            {
                double y = Height - Math.Min(Height, histogram[v] / top * Height);
                g.LineTo(new Point(v, y), false, false);
                g.LineTo(new Point(v + 1, y), false, false);
            }
            g.LineTo(new Point(256, Height), false, false);
        }
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(150, 141, 144, 151)), null, bars);
        DrawTop(dc);
    }

    protected virtual void DrawTop(DrawingContext dc)
    {
        var shade = new SolidColorBrush(Color.FromArgb(115, 0, 0, 0));
        dc.DrawRectangle(shade, null, new Rect(0, 0, black, Height));
        dc.DrawRectangle(shade, null, new Rect(Math.Min(255, white + 1), 0, Math.Max(0, Side - white - 1), Height));
        dc.DrawRectangle(Ui.Brush("Link"), null, new Rect(black, 0, 1, Height));
        dc.DrawRectangle(Ui.Brush("Link"), null, new Rect(white, 0, 1, Height));
    }
}

/// <summary>
/// The line in the Curves dialog. Click it to add a point and drag points to bend it. Drag a point out of the
/// box (or double-click it) to remove it. With the keyboard: Tab here, then PageUp/PageDown picks a point,
/// the arrows move it, Insert adds one and Delete removes it.
/// </summary>
public sealed class CurveEditor : ToneGraph
{
    List<(double X, double Y)> points = [(0, 0), (255, 255)];
    int dragging = -1, chosen;

    public event Action? Changed;

    public CurveEditor(int[] histogram) : base(histogram, Side)
    {
        Focusable = true;
        Cursor = Cursors.Cross;
        FocusVisualStyle = Ui.Style("FocusRing");
        AutomationProperties.SetName(this, "Curve. PageUp and PageDown pick a point, arrow keys move it, Insert adds, Delete removes.");
        AutomationProperties.SetAutomationId(this, "curve");
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    public JsonArray Points => [.. points.Select(p => new JsonArray(p.X, p.Y))];

    public void SetPoints(JsonArray to)
    {
        if (dragging >= 0) return;
        points = [.. to.Select(p => (p![0]!.GetValue<double>(), p[1]!.GetValue<double>()))];
        chosen = Math.Min(chosen, points.Count - 1);
        InvalidateVisual();
    }

    public void Reset()
    {
        points = [(0, 0), (255, 255)];
        chosen = 0;
        InvalidateVisual();
    }

    protected override void DrawTop(DrawingContext dc)
    {
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(77, 141, 144, 151)), 1);
        foreach (double f in new[] { 64.5, 128.5, 192.5 })
        {
            dc.DrawLine(grid, new Point(f, 0), new Point(f, Side));
            dc.DrawLine(grid, new Point(0, f), new Point(Side, f));
        }
        dc.DrawLine(grid, new Point(0, Side), new Point(Side, 0));
        var table = Adjust.CurveTable(points);
        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(new Point(0.5, 255.5 - table[0]), false, false);
            g.PolyLineTo([.. Enumerable.Range(1, 255).Select(v => new Point(v + 0.5, 255.5 - table[v]))], true, true);
        }
        dc.DrawGeometry(null, new Pen(Ui.Brush("Text"), 1.5), line);
        for (int i = 0; i < points.Count; i++)
            dc.DrawRectangle(Ui.Brush(i == dragging || (i == chosen && IsKeyboardFocused) ? "Link" : "Text"), null, new Rect(points[i].X - 3, 252 - points[i].Y, 7, 7));
    }

    (double X, double Y) At(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        return (p.X / Side * 255, 255 - p.Y / Side * 255);
    }

    int Nearest((double X, double Y) at)
    {
        int best = -1;
        double distance = 12;
        for (int i = 0; i < points.Count; i++)
        {
            double d = Math.Sqrt(Math.Pow(points[i].X - at.X, 2) + Math.Pow(points[i].Y - at.Y, 2));
            if (d < distance) (best, distance) = (i, d);
        }
        return best;
    }

    /// <summary>The first and last points stay on the edges; the others stay between their neighbours.</summary>
    void Place(int i, double x, double y)
    {
        double lo = i == 0 ? 0 : points[i - 1].X + 2, hi = i == points.Count - 1 ? 255 : points[i + 1].X - 2;
        if (i == 0) x = 0;
        if (i == points.Count - 1) x = 255;
        points[i] = (Math.Round(Math.Min(hi, Math.Max(lo, x))), Math.Round(Math.Clamp(y, 0, 255)));
        Tell();
    }

    bool Remove(int i)
    {
        if (i <= 0 || i >= points.Count - 1) return false;
        points.RemoveAt(i);
        chosen = Math.Min(chosen, points.Count - 1);
        Tell();
        return true;
    }

    int Add(double x, double y)
    {
        int i = points.FindIndex(p => p.X > x);
        if (points.Count >= 12 || i <= 0 || x - points[i - 1].X < 3 || points[i].X - x < 3) return -1;
        points.Insert(i, (x, y));
        Place(i, x, y);
        return i;
    }

    void Tell()
    {
        InvalidateVisual();
        Changed?.Invoke();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var at = At(e);
        int i = Nearest(at);
        if (e.ClickCount == 2)
        {
            Remove(i);
            return;
        }
        if (i < 0) i = Add(at.X, at.Y);
        if (i < 0) return;
        (dragging, chosen) = (i, i);
        CaptureMouse();
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging < 0) return;
        var (x, y) = At(e);
        if ((x < -40 || x > 295 || y < -40 || y > 295) && Remove(dragging)) dragging = -1;
        else Place(dragging, x, y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        dragging = -1;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int n = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        var (x, y) = points[chosen];
        switch (e.Key)
        {
            case Key.PageUp: chosen = Math.Min(points.Count - 1, chosen + 1); break;
            case Key.PageDown: chosen = Math.Max(0, chosen - 1); break;
            case Key.Left: Place(chosen, x - n, y); break;
            case Key.Right: Place(chosen, x + n, y); break;
            case Key.Up: Place(chosen, x, y + n); break;
            case Key.Down: Place(chosen, x, y - n); break;
            case Key.Delete: Remove(chosen); break;
            case Key.Insert:
            {
                // Halfway to the next point, on the line.
                int next = Math.Min(points.Count - 1, chosen + 1), from = next == chosen ? chosen - 1 : chosen;
                double mid = Math.Round((points[from].X + points[next].X) / 2);
                int i = Add(mid, Adjust.CurveTable(points)[(int)mid]);
                if (i >= 0) chosen = i;
                break;
            }
            default: return;
        }
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
}

/// <summary>Picks a color from a square and a rainbow strip, or by typing its code.</summary>
public sealed class ColorDialog : Dialog
{
    const int Side = 240;
    readonly WriteableBitmap square = new(Side, Side, 96, 96, PixelFormats.Bgr32, null);
    readonly Canvas field, strip;
    readonly System.Windows.Shapes.Ellipse dot = new() { Width = 13, Height = 13, StrokeThickness = 2, Stroke = Brushes.White, IsHitTestVisible = false };
    readonly System.Windows.Shapes.Rectangle bar = new() { Width = 26, Height = 6, StrokeThickness = 2, Stroke = Brushes.White, RadiusX = 2, RadiusY = 2, IsHitTestVisible = false };
    readonly Border now = new() { Height = 34, CornerRadius = new CornerRadius(4, 4, 0, 0) };
    readonly TextBox hex, red, green, blue;
    double hue, saturation, value;
    bool busy, ok;

    ColorDialog(Window owner, string title, string start) : base(owner, title, 476)
    {
        var from = CssColor.Parse(start);
        field = new Canvas { Width = Side, Height = Side, ClipToBounds = true, Cursor = Cursors.Cross, Children = { new Image { Source = square }, dot } }.Named("color-square", "Shade");
        strip = new Canvas { Width = 22, Height = Side, Cursor = Cursors.SizeNS, Background = Rainbow(), Children = { bar } }.Named("color-strip", "Hue");
        Drag(field, p => SetHsv(hue, Math.Clamp(p.X / (Side - 1), 0, 1), 1 - Math.Clamp(p.Y / (Side - 1), 0, 1)));
        Drag(strip, p => SetHsv(Math.Clamp(p.Y / (Side - 1), 0, 1) * 360, saturation, value));

        TextBox Box(string id, string name) => new TextBox { Width = 74 }.Named(id, name);
        (hex, red, green, blue) = (Box("color-hex", "Color code"), Box("color-red", "Red"), Box("color-green", "Green"), Box("color-blue", "Blue"));
        hex.TextChanged += (_, _) =>
        {
            string t = hex.Text.Trim();
            if (!busy && (CssColor.TryParse(t, out var c) || CssColor.TryParse("#" + t, out c))) SetRgb(c.Red, c.Green, c.Blue, hex);
        };
        foreach (var b in new[] { red, green, blue })
            b.TextChanged += (_, _) =>
            {
                if (!busy && byte.TryParse(red.Text, out byte r) && byte.TryParse(green.Text, out byte g) && byte.TryParse(blue.Text, out byte l)) SetRgb(r, g, l, b);
            };
        FrameworkElement Row(string name, TextBox box) => Ui.Table("* Auto", "Auto", Ui.Words(name).At(), box.At(0, 1)).Margin(0, 8);
        var before = new Border { Height = 34, CornerRadius = new CornerRadius(0, 0, 4, 4), Background = new SolidColorBrush(Color.FromRgb(from.Red, from.Green, from.Blue)), ToolTip = "The color you started with (click to go back to it)", Cursor = Cursors.Hand };
        before.MouseLeftButtonDown += (_, _) => SetRgb(from.Red, from.Green, from.Blue);
        var side = Ui.Column(Ui.Words("New", "Help").Margin(0, 0, 0, 3), now, before, Ui.Words("Before", "Help").Margin(0, 3), Row("Code", hex), Row("Red", red), Row("Green", green), Row("Blue", blue));
        side.Width = 128;
        Body.Child = Ui.Line(field, strip.Margin(12), side.Margin(18));
        AddButton("Cancel", Close);
        AddButton("OK", () =>
        {
            ok = true;
            Close();
        }, main: true);
        SetRgb(from.Red, from.Green, from.Blue);
        Loaded += (_, _) =>
        {
            hex.Focus();
            hex.SelectAll();
        };
    }

    /// <summary>The chosen color as #rrggbb, or null when cancelled.</summary>
    public static string? Pick(Window owner, string title, string start)
    {
        var d = new ColorDialog(owner, title, start);
        d.ShowDialog();
        return d.ok ? d.Hex : null;
    }

    string Hex
    {
        get
        {
            var (r, g, b) = ToRgb(hue, saturation, value);
            return CssColor.ToHex(r, g, b);
        }
    }

    static void Drag(Canvas c, Action<Point> moved)
    {
        c.MouseLeftButtonDown += (_, e) =>
        {
            c.CaptureMouse();
            moved(e.GetPosition(c));
        };
        c.MouseMove += (_, e) =>
        {
            if (c.IsMouseCaptured) moved(e.GetPosition(c));
        };
        c.MouseLeftButtonUp += (_, _) => c.ReleaseMouseCapture();
    }

    static LinearGradientBrush Rainbow()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        for (int i = 0; i <= 6; i++)
        {
            var (r, g, l) = ToRgb(i * 60, 1, 1);
            b.GradientStops.Add(new GradientStop(Color.FromRgb(r, g, l), i / 6.0));
        }
        return b;
    }

    public static (byte R, byte G, byte B) ToRgb(double h, double s, double v)
    {
        double F(double n)
        {
            double k = (n + h / 60) % 6;
            return v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1));
        }
        return ((byte)Math.Round(F(5) * 255), (byte)Math.Round(F(3) * 255), (byte)Math.Round(F(1) * 255));
    }

    void SetRgb(byte r, byte g, byte b, TextBox? typing = null)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? hue : max == r ? (g - b) / d % 6 * 60 : max == g ? ((b - r) / d + 2) * 60 : ((r - g) / d + 4) * 60;
        SetHsv(h < 0 ? h + 360 : h, max == 0 ? saturation : d / max, max / 255, typing);
    }

    void SetHsv(double h, double s, double v, TextBox? typing = null)
    {
        (hue, saturation, value) = (h, s, v);
        PaintSquare();
        Canvas.SetLeft(dot, s * (Side - 1) - 6.5);
        Canvas.SetTop(dot, (1 - v) * (Side - 1) - 6.5);
        dot.Stroke = v > 0.6 && s < 0.5 ? Brushes.Black : Brushes.White;
        Canvas.SetLeft(bar, -2);
        Canvas.SetTop(bar, h / 360 * (Side - 1) - 3);
        var (r, g, b) = ToRgb(h, s, v);
        now.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
        busy = true;
        foreach (var (box, text) in new[] { (hex, CssColor.ToHex(r, g, b)), (red, r.ToString()), (green, g.ToString()), (blue, b.ToString()) })
            if (box != typing) box.Text = text;
        busy = false;
    }

    unsafe void PaintSquare()
    {
        var (r, g, b) = ToRgb(hue, 1, 1);
        square.Lock();
        for (int y = 0; y < Side; y++)
        {
            uint* p = (uint*)(square.BackBuffer + y * square.BackBufferStride);
            double v = 1 - y / (Side - 1.0);
            for (int x = 0; x < Side; x++)
            {
                double s = x / (Side - 1.0);
                uint C(byte c) => (uint)((255 - (255 - c) * s) * v + 0.5);
                p[x] = C(r) << 16 | C(g) << 8 | C(b);
            }
        }
        square.AddDirtyRect(new Int32Rect(0, 0, Side, Side));
        square.Unlock();
    }
}
