using System.Runtime.InteropServices;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>
/// A picture in memory: 4 bytes per pixel (blue, green, red, alpha), colors premultiplied by alpha.
/// The bytes live in a normal .NET array (pinned, so the drawing engine can write to it directly),
/// which lets the garbage collector see how much memory pictures really use.
/// </summary>
public sealed class Raster
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }
    public int Stride => Width * 4;
    public long ByteCount => Data.LongLength;
    public SKImageInfo Info => new(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul, Srgb);

    static readonly SKColorSpace? Srgb = null; // plain sRGB numbers, exactly as stored

    public Raster(int width, int height, bool clear = true)
    {
        Width = width;
        Height = height;
        int bytes = checked(width * height * 4);
        Data = clear ? GC.AllocateArray<byte>(bytes, pinned: true) : GC.AllocateUninitializedArray<byte>(bytes, pinned: true);
    }

    public IntPtr Pointer => Marshal.UnsafeAddrOfPinnedArrayElement(Data, 0);

    public Span<uint> Row(int y) => MemoryMarshal.Cast<byte, uint>(Data.AsSpan(y * Stride, Stride));

    /// <summary>Opens a drawing surface that writes straight into this picture.</summary>
    public SKSurface OpenSurface() => SKSurface.Create(Info, Pointer, Stride)
        ?? throw new InvalidOperationException("the picture could not be opened for drawing");

    public void Draw(Action<SKCanvas> draw)
    {
        using var surface = OpenSurface();
        draw(surface.Canvas);
        surface.Canvas.Flush();
        GC.KeepAlive(Data);
    }

    /// <summary>A view of these pixels the drawing engine can read, without copying them.</summary>
    public SKImage AsImage() => SKImage.FromPixels(Info, Pointer, Stride);

    public Raster Clone()
    {
        var copy = new Raster(Width, Height, clear: false);
        Buffer.BlockCopy(Data, 0, copy.Data, 0, Data.Length);
        return copy;
    }

    public bool IsEmpty() => Data.AsSpan().IndexOfAnyExcept((byte)0) < 0;

    /// <summary>The smallest box around everything that is not see-through.</summary>
    public IntRect Used()
    {
        var gate = new Lock();
        int minX = Width, minY = Height, maxX = -1, maxY = -1;
        Par.Rows(Height, (y0, y1) =>
        {
            int x1 = Width, y1st = Height, x2 = -1, y2 = -1;
            for (int y = y0; y < y1; y++)
            {
                var row = Row(y);
                int first = row.IndexOfAnyExcept(0u);
                if (first < 0) continue;
                (x1, x2, y1st, y2) = (Math.Min(x1, first), Math.Max(x2, row.LastIndexOfAnyExcept(0u)), Math.Min(y1st, y), y);
            }
            lock (gate) (minX, minY, maxX, maxY) = (Math.Min(minX, x1), Math.Min(minY, y1st), Math.Max(maxX, x2), Math.Max(maxY, y2));
        }, minPerPart: 128);
        return maxX < 0 ? default : IntRect.FromEdges(minX, minY, maxX + 1, maxY + 1);
    }

    /// <summary>A copy of one part.</summary>
    public Raster Part(IntRect r)
    {
        var part = new Raster(r.W, r.H, clear: false);
        for (int y = 0; y < r.H; y++) Buffer.BlockCopy(Data, (r.Y + y) * Stride + r.X * 4, part.Data, y * part.Stride, part.Stride);
        return part;
    }

    public byte[] CopyRegion(IntRect r)
    {
        var bytes = GC.AllocateUninitializedArray<byte>(checked(r.W * r.H * 4));
        for (int y = 0; y < r.H; y++)
            Buffer.BlockCopy(Data, (r.Y + y) * Stride + r.X * 4, bytes, y * r.W * 4, r.W * 4);
        return bytes;
    }

    public void WriteRegion(IntRect r, byte[] bytes)
    {
        for (int y = 0; y < r.H; y++)
            Buffer.BlockCopy(bytes, y * r.W * 4, Data, (r.Y + y) * Stride + r.X * 4, r.W * 4);
    }

    /// <summary>Reads one pixel with normal (not premultiplied) color values.</summary>
    public (byte R, byte G, byte B, byte A) Pixel(int x, int y)
    {
        int i = y * Stride + x * 4;
        byte a = Data[i + 3];
        if (a == 0) return (0, 0, 0, 0);
        return (Unpremul(Data[i + 2], a), Unpremul(Data[i + 1], a), Unpremul(Data[i], a), a);
    }

    internal static byte Unpremul(byte c, byte a) => a == 255 ? c : (byte)Math.Min(255, (c * 255 + a / 2) / a);
}

/// <summary>One byte per pixel: how much of each pixel is selected (0 = not at all, 255 = fully).</summary>
public sealed class Mask
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }

    public Mask(int width, int height)
    {
        Width = width;
        Height = height;
        Data = GC.AllocateArray<byte>(checked(width * height), pinned: true);
    }

    public Mask Clone()
    {
        var m = new Mask(Width, Height);
        Buffer.BlockCopy(Data, 0, m.Data, 0, Data.Length);
        return m;
    }

    public void Draw(Action<SKCanvas, SKPaint> draw)
    {
        var info = new SKImageInfo(Width, Height, SKColorType.Alpha8, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info, Marshal.UnsafeAddrOfPinnedArrayElement(Data, 0), Width)
            ?? throw new InvalidOperationException("the selection could not be drawn");
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        draw(surface.Canvas, paint);
        surface.Canvas.Flush();
        GC.KeepAlive(Data);
    }
}

/// <summary>A rectangle of whole pixels.</summary>
public readonly record struct IntRect(int X, int Y, int W, int H)
{
    public int Right => X + W;
    public int Bottom => Y + H;
    public bool IsEmpty => W <= 0 || H <= 0;
    public long Area => IsEmpty ? 0 : (long)W * H;

    public static IntRect FromEdges(int x1, int y1, int x2, int y2) => new(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));

    public IntRect Intersect(IntRect o) => FromEdges(Math.Max(X, o.X), Math.Max(Y, o.Y), Math.Min(Right, o.Right), Math.Min(Bottom, o.Bottom));

    public IntRect Union(IntRect o) => IsEmpty ? o : o.IsEmpty ? this
        : FromEdges(Math.Min(X, o.X), Math.Min(Y, o.Y), Math.Max(Right, o.Right), Math.Max(Bottom, o.Bottom));

    public IntRect Grow(int by) => FromEdges(X - by, Y - by, Right + by, Bottom + by);

    public bool Contains(double x, double y) => x >= X && y >= Y && x < Right && y < Bottom;
}

/// <summary>Splits work over the processor's cores, by rows.</summary>
public static class Par
{
    public static void Rows(int count, Action<int, int> body, int minPerPart = 16)
    {
        if (count <= 0) return;
        int parts = Math.Min(Environment.ProcessorCount, Math.Max(1, count / Math.Max(1, minPerPart)));
        if (parts <= 1)
        {
            body(0, count);
            return;
        }
        Parallel.For(0, parts, i => body((int)((long)count * i / parts), (int)((long)count * (i + 1) / parts)));
    }
}
