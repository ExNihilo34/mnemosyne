using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>
/// Free Transform: how far a piece of a layer is stretched, turned (in degrees, clockwise) and moved.
/// Stretching and turning happen around the middle of the piece. A negative scale mirrors it.
/// </summary>
public readonly record struct Placement(double ScaleX, double ScaleY, double Angle, double Dx, double Dy)
{
    public static readonly Placement None = new(1, 1, 0, 0, 0);

    /// <summary>The sides stay level: no turn, or a quarter turn.</summary>
    public bool Level => Angle % 90 == 0;

    /// <summary>Only moved, by whole pixels, so every pixel can be copied as it is.</summary>
    public bool OnlyMoved => ScaleX == 1 && ScaleY == 1 && Angle % 360 == 0 && Dx == Math.Round(Dx) && Dy == Math.Round(Dy);

    /// <summary>Where every pixel goes. "box" is the piece before the change.</summary>
    public SKMatrix Matrix(IntRect box)
    {
        double cx = box.X + box.W / 2.0, cy = box.Y + box.H / 2.0, x = cx + Dx, y = cy + Dy, sx = ScaleX, sy = ScaleY;
        double turn = (Angle % 360 + 360) % 360;
        var (sin, cos) = turn switch { 0 => (0.0, 1.0), 90 => (1.0, 0.0), 180 => (0.0, -1.0), 270 => (-1.0, 0.0), _ => Math.SinCos(turn * Math.PI / 180) };
        if (Level)
        {
            // Level sides end on whole pixels, which keeps them sharp.
            bool side = turn is 90 or 270;
            double w = box.W * Math.Abs(sx), h = box.H * Math.Abs(sy);
            if (side) (w, h) = (h, w);
            double left = Snap(x - w / 2), top = Snap(y - h / 2), right = Math.Max(left + 1, Snap(x + w / 2)), bottom = Math.Max(top + 1, Snap(y + h / 2));
            (x, y, w, h) = ((left + right) / 2, (top + bottom) / 2, right - left, bottom - top);
            if (side) (w, h) = (h, w);
            (sx, sy) = (w / box.W * (sx < 0 ? -1 : 1), h / box.H * (sy < 0 ? -1 : 1));
        }
        double a = cos * sx, b = -sin * sy, c = sin * sx, d = cos * sy;
        return new SKMatrix((float)a, (float)b, (float)(x - a * cx - b * cy), (float)c, (float)d, (float)(y - c * cx - d * cy), 0, 0, 1);
    }

    static double Snap(double v) => Math.Floor(v + 0.5);

    /// <summary>The corners of the piece after the change: top left, top right, bottom right, bottom left.</summary>
    public SKPoint[] Corners(IntRect box) => Matrix(box).MapPoints([new(box.X, box.Y), new(box.Right, box.Y), new(box.Right, box.Bottom), new(box.X, box.Bottom)]);

    /// <summary>All pixels the piece may touch after the change.</summary>
    public IntRect Bounds(IntRect box)
    {
        var p = Corners(box);
        // Far outside the picture nothing is drawn, so huge numbers may be cut short.
        static int Whole(double v) => (int)Math.Clamp(v, -1_000_000, 1_000_000);
        return IntRect.FromEdges(Whole(Math.Floor(p.Min(q => q.X) + 0.01)), Whole(Math.Floor(p.Min(q => q.Y) + 0.01)), Whole(Math.Ceiling(p.Max(q => q.X) - 0.01)), Whole(Math.Ceiling(p.Max(q => q.Y) - 0.01)));
    }

    /// <summary>Draws the piece (which was cut out at "box") in its new place.</summary>
    public void Draw(Raster piece, IntRect box, Raster onto, IntRect area)
    {
        if (OnlyMoved)
        {
            Paint(piece, SKMatrix.CreateTranslation((float)(box.X + Dx), (float)(box.Y + Dy)), onto, area, SKSamplingOptions.Default);
            return;
        }
        var m = Matrix(box);
        // Shrinking a lot in one go looks rough, so make it smaller step by step first, each direction by itself.
        double w = Math.Max(1, box.W * Math.Sqrt(m.ScaleX * m.ScaleX + m.SkewY * m.SkewY)), h = Math.Max(1, box.H * Math.Sqrt(m.SkewX * m.SkewX + m.ScaleY * m.ScaleY));
        while (piece.Width / 2.0 >= w || piece.Height / 2.0 >= h)
        {
            var half = new Raster(piece.Width / 2.0 >= w ? (piece.Width + 1) / 2 : piece.Width, piece.Height / 2.0 >= h ? (piece.Height + 1) / 2 : piece.Height);
            Resample.Stretch(piece, half, new SKRect(0, 0, half.Width, half.Height), new SKSamplingOptions(SKFilterMode.Linear));
            piece = half;
        }
        var into = SKMatrix.Concat(m, SKMatrix.Concat(SKMatrix.CreateTranslation(box.X, box.Y), SKMatrix.CreateScale(box.W / (float)piece.Width, box.H / (float)piece.Height)));
        Paint(piece, into, onto, area, Resample.Smooth);
    }

    internal static void Paint(Raster piece, SKMatrix into, Raster onto, IntRect area, SKSamplingOptions sampling)
    {
        area = area.Intersect(onto.Bounds());
        if (area.IsEmpty) return;
        using var image = piece.AsImage();
        Par.Rows(area.H, (y0, y1) =>
        {
            int top = area.Y + y0;
            var info = new SKImageInfo(onto.Width, y1 - y0, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, onto.Pointer + (nint)top * onto.Stride, onto.Stride);
            using var paint = new SKPaint { IsAntialias = true }; // smooth edges when it is turned
            var c = surface.Canvas;
            c.Translate(0, -top);
            c.Concat(into);
            c.DrawImage(image, 0, 0, sampling, paint);
            c.Flush();
        }, minPerPart: 64);
        GC.KeepAlive(piece);
    }

    /// <summary>The selection after the same change. "part" is where something was selected.</summary>
    public Mask Apply(Mask mask, IntRect box, IntRect part)
    {
        var moved = new Mask(mask.Width, mask.Height);
        var m = Matrix(box);
        var info = new SKImageInfo(mask.Width, mask.Height, SKColorType.Alpha8, SKAlphaType.Premul);
        using var image = SKImage.FromPixels(info, System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(mask.Data, 0), mask.Width);
        bool same = OnlyMoved;
        moved.Draw((c, paint) =>
        {
            c.Concat(m);
            c.ClipRect(new SKRect(part.X, part.Y, part.Right, part.Bottom), SKClipOperation.Intersect, true);
            c.DrawImage(image, 0, 0, new SKSamplingOptions(same ? SKFilterMode.Nearest : SKFilterMode.Linear), paint);
        });
        GC.KeepAlive(mask);
        return moved;
    }
}
