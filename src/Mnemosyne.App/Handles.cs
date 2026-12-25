using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Mnemosyne.App;

/// <summary>What a drag on a box does: a side or corner (-1, 0 or 1 in each direction), turning, or (all zero) moving.</summary>
public readonly record struct Grip(int X, int Y, bool Turn = false)
{
    public bool Resize => X != 0 || Y != 0;
}

/// <summary>
/// A box on the picture with handles to resize and turn it, for Free Transform and the Crop tool.
/// Works with the four corners on screen: top left, top right, bottom right, bottom left.
/// </summary>
public static class Handles
{
    static readonly Grip[] grips = [new(-1, -1), new(1, -1), new(1, 1), new(-1, 1), new(0, -1), new(1, 0), new(0, 1), new(-1, 0)];
    static readonly Pen dark = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 3)), light = Frozen(new Pen(Brushes.White, 1)), rim = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x2F, 0x4F, 0xB8)), 1.5));

    static Pen Frozen(Pen p)
    {
        p.Freeze();
        return p;
    }

    public static Point Middle(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    static Point Between(Point a, Point b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    static Point Spot(Point[] c, Grip g) => Between(Between(c[0], c[1], (g.X + 1) / 2.0), Between(c[3], c[2], (g.X + 1) / 2.0), (g.Y + 1) / 2.0);

    static bool OnScreen(Point p, CanvasView view, double edge) => p.X >= edge && p.Y >= edge && p.X <= view.ActualWidth * view.Dpi - edge && p.Y <= view.ActualHeight * view.Dpi - edge;

    /// <summary>Everything can be grabbed without moving the picture.</summary>
    public static bool AllOnScreen(Point[] c, CanvasView view) => c.All(p => OnScreen(p, view, 14 * view.Dpi));

    /// <summary>The round handle for turning: above the box, or inside it when there is no room above.</summary>
    static (Point From, Point At) Knob(Point[] c, CanvasView view)
    {
        Point top = Middle(c[0], c[1]), center = Middle(c[0], c[2]);
        var up = top - center;
        if (up.Length < 1) up = new Vector(0, -1);
        up.Normalize();
        up *= 26 * view.Dpi;
        return (top, OnScreen(top + up, view, 10 * view.Dpi) ? top + up : top - up);
    }

    /// <summary>What is under the mouse; null outside the box.</summary>
    public static Grip? Find(Point[] c, Point m, CanvasView view)
    {
        double reach = 9 * view.Dpi;
        if ((Knob(c, view).At - m).Length <= reach + 2) return new(0, 0, Turn: true);
        foreach (var g in grips)
        {
            var p = Spot(c, g);
            if (Math.Abs(p.X - m.X) <= reach && Math.Abs(p.Y - m.Y) <= reach) return g;
        }
        // Inside when the mouse is on the same side of all four edges.
        int sides = 0;
        for (int i = 0; i < 4; i++) sides += Math.Sign(Vector.CrossProduct(c[(i + 1) % 4] - c[i], m - c[i]));
        return Math.Abs(sides) == 4 ? default(Grip) : null;
    }

    public static Cursor CursorFor(Point[] c, Grip g)
    {
        if (g.Turn) return Cursors.Hand;
        if (!g.Resize) return Cursors.SizeAll;
        var way = Spot(c, g) - Middle(c[0], c[2]);
        int eighth = ((int)Math.Round(Math.Atan2(way.Y, way.X) * 4 / Math.PI) + 8) % 4;
        return eighth switch { 0 => Cursors.SizeWE, 1 => Cursors.SizeNWSE, 2 => Cursors.SizeNS, _ => Cursors.SizeNESW };
    }

    public static StreamGeometry Outline(Point[] c)
    {
        var outline = new StreamGeometry();
        using (var s = outline.Open())
        {
            s.BeginFigure(c[0], true, true);
            s.PolyLineTo(c[1..], true, true);
        }
        outline.Freeze();
        return outline;
    }

    public static void Draw(DrawingContext dc, Point[] c, CanvasView view)
    {
        var outline = Outline(c);
        var (from, knob) = Knob(c, view);
        foreach (var pen in new[] { dark, light })
        {
            dc.DrawGeometry(null, pen, outline);
            dc.DrawLine(pen, from, knob);
        }
        double r = Math.Round(4.5 * view.Dpi);
        foreach (var g in grips)
        {
            var p = Spot(c, g);
            dc.DrawRectangle(Brushes.White, rim, new Rect(Math.Round(p.X) - r + 0.5, Math.Round(p.Y) - r + 0.5, 2 * r, 2 * r));
        }
        dc.DrawEllipse(Brushes.White, rim, knob, r + 1.5, r + 1.5);
    }

    static readonly Brush guideShade = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), guide = new SolidColorBrush(Color.FromRgb(0xFF, 0x3D, 0x8B));

    /// <summary>Lines that show what something is in line with: pink, with a dark edge so they can be seen on any picture.</summary>
    public static void DrawGuides(DrawingContext dc, IReadOnlyList<Mnemosyne.Core.Guide> guides, CanvasView view)
    {
        double thick = Math.Max(1, Math.Round(view.Dpi));
        foreach (var (brush, more) in new[] { (guideShade, thick), (guide, 0.0) })
            foreach (var g in guides)
            {
                Point a = g.Upright ? view.ToScreen(g.At, g.From) : view.ToScreen(g.From, g.At), b = g.Upright ? view.ToScreen(g.At, g.To) : view.ToScreen(g.To, g.At);
                double at = Math.Round(g.Upright ? a.X : a.Y) - more, wide = thick + 2 * more;
                dc.DrawRectangle(brush, null, g.Upright ? new Rect(at, a.Y, wide, Math.Max(0, b.Y - a.Y)) : new Rect(a.X, at, Math.Max(0, b.X - a.X), wide));
            }
    }

    /// <summary>Pulls something that is being moved into line, in whole pixels, when it comes close (7 pixels on screen).</summary>
    /// <param name="straight">Shift is down: it only moves one way, and that stays so.</param>
    public static (double Dx, double Dy, IReadOnlyList<Mnemosyne.Core.Guide> Guides) Snap(Mnemosyne.Core.Snapping to, Mnemosyne.Core.IntRect box, double dx, double dy, bool straight, CanvasView view)
    {
        if (box.IsEmpty || (dx == 0 && dy == 0)) return (dx, dy, []);
        var (x, y, lines) = to.Find(box.X, box.Y, box.W, box.H, 7 * view.Dpi / view.Zoom);
        bool across = !straight || dy == 0, down = !straight || dx == 0;
        return (dx + (across ? Math.Round(x) : 0), dy + (down ? Math.Round(y) : 0), [.. lines.Where(g => g.Upright ? across : down)]);
    }

    /// <summary>The angle of the mouse around a point, in degrees.</summary>
    public static double Angle(double cx, double cy, Pointer p) => Math.Atan2(p.Y - cy, p.X - cx) * 180 / Math.PI;

    /// <summary>The same angle between -180 and 180.</summary>
    public static double Half(double angle) => ((angle + 180) % 360 + 360) % 360 - 180;
}
