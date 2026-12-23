namespace Mnemosyne.Core;

/// <summary>
/// A working copy of part of a layer with normal (not premultiplied) colors, for filters and adjustments.
/// Bytes are blue, green, red, alpha.
/// </summary>
public sealed class PixelBuffer
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }

    /// <summary>Where this copy's corner sits on the layer (in this buffer's own scale).</summary>
    public double OriginX { get; init; }
    public double OriginY { get; init; }

    /// <summary>1 = full size. Smaller for a quick preview made on a shrunken copy.</summary>
    public double Scale { get; init; } = 1;

    public PixelBuffer(int width, int height, byte[]? data = null)
    {
        Width = width;
        Height = height;
        Data = data ?? GC.AllocateUninitializedArray<byte>(checked(width * height * 4));
    }

    public PixelBuffer Clone() => new(Width, Height, (byte[])Data.Clone()) { OriginX = OriginX, OriginY = OriginY, Scale = Scale };

    public static PixelBuffer Read(Raster from, IntRect r)
    {
        var buf = new PixelBuffer(r.W, r.H) { OriginX = r.X, OriginY = r.Y };
        Par.Rows(r.H, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                var src = from.Data.AsSpan((r.Y + y) * from.Stride + r.X * 4, r.W * 4);
                var dst = buf.Data.AsSpan(y * r.W * 4, r.W * 4);
                for (int i = 0; i < src.Length; i += 4)
                {
                    byte a = src[i + 3];
                    if (a == 255)
                    {
                        src.Slice(i, 4).CopyTo(dst.Slice(i, 4));
                        continue;
                    }
                    if (a == 0)
                    {
                        dst[i] = dst[i + 1] = dst[i + 2] = dst[i + 3] = 0;
                        continue;
                    }
                    int half = a / 2;
                    dst[i] = (byte)Math.Min(255, (src[i] * 255 + half) / a);
                    dst[i + 1] = (byte)Math.Min(255, (src[i + 1] * 255 + half) / a);
                    dst[i + 2] = (byte)Math.Min(255, (src[i + 2] * 255 + half) / a);
                    dst[i + 3] = a;
                }
            }
        });
        return buf;
    }

    /// <summary>Writes the part of this buffer that starts at (sx, sy) back to the layer at r.</summary>
    public void Write(Raster to, IntRect r, int sx = 0, int sy = 0)
    {
        Par.Rows(r.H, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                var src = Data.AsSpan(((sy + y) * Width + sx) * 4, r.W * 4);
                var dst = to.Data.AsSpan((r.Y + y) * to.Stride + r.X * 4, r.W * 4);
                for (int i = 0; i < src.Length; i += 4)
                {
                    byte a = src[i + 3];
                    if (a == 255)
                    {
                        src.Slice(i, 4).CopyTo(dst.Slice(i, 4));
                        continue;
                    }
                    dst[i] = Mul255(src[i], a);
                    dst[i + 1] = Mul255(src[i + 1], a);
                    dst[i + 2] = Mul255(src[i + 2], a);
                    dst[i + 3] = a;
                }
            }
        });
    }

    public Raster ToRaster()
    {
        var r = new Raster(Width, Height, clear: false);
        Write(r, new IntRect(0, 0, Width, Height));
        return r;
    }

    /// <summary>a * b / 255, rounded.</summary>
    public static byte Mul255(int a, int b)
    {
        int t = a * b + 128;
        return (byte)((t + (t >> 8)) >> 8);
    }
}
