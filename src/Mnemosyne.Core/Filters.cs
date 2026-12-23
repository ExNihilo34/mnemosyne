namespace Mnemosyne.Core;

/// <summary>Blur, sharpen, noise and the other filters. Each one works on a <see cref="PixelBuffer"/> in place.</summary>
public static class Filters
{
    // ---------- blurs ----------

    /// <summary>Three box blurs in a row look almost exactly like a true Gaussian blur.</summary>
    internal static int[] BoxRadii(double sigma)
    {
        const int n = 3;
        double ideal = Math.Sqrt(12 * sigma * sigma / n + 1);
        int wl = (int)Math.Floor(ideal);
        if (wl % 2 == 0) wl--;
        int wu = wl + 2;
        double m = Math.Floor((12 * sigma * sigma - n * wl * wl - 4 * n * wl - 3 * n) / (-4 * wl - 4) + 0.5);
        var r = new int[n];
        for (int i = 0; i < n; i++) r[i] = ((i < m ? wl : wu) - 1) / 2;
        return r;
    }

    /// <summary>Averages a line of values with their neighbours. Lanes values sit side by side for each position.</summary>
    static void BoxLine(float[] src, float[] dst, int length, int lanes, int r, bool clampEdges)
    {
        float div = 1f / (2 * r + 1);
        var sums = new double[lanes];
        for (int c = 0; c < lanes; c++)
        {
            double sum = 0;
            for (int k = -r; k <= r; k++)
            {
                if (!clampEdges && (k < 0 || k >= length)) continue;
                sum += src[Math.Clamp(k, 0, length - 1) * lanes + c];
            }
            sums[c] = sum;
        }
        for (int i = 0; i < length; i++)
        {
            int add = i + r + 1, drop = i - r, o = i * lanes;
            bool useAdd = clampEdges || add < length, useDrop = clampEdges || drop >= 0;
            int ai = Math.Min(length - 1, add) * lanes, di = Math.Max(0, drop) * lanes;
            for (int c = 0; c < lanes; c++)
            {
                dst[o + c] = (float)(sums[c] * div);
                sums[c] += (useAdd ? src[ai + c] : 0) - (useDrop ? src[di + c] : 0);
            }
        }
    }

    static float[] BlurLine(ref float[] a, ref float[] b, int length, int lanes, int[] radii, bool clampEdges)
    {
        foreach (int r in radii)
        {
            if (r < 1) continue;
            BoxLine(a, b, length, lanes, r, clampEdges);
            (a, b) = (b, a);
        }
        return a;
    }

    public static void GaussianBlur(PixelBuffer img, double radius)
    {
        if (!(radius >= 0.3)) return;
        int w = img.Width, h = img.Height;
        var data = img.Data;
        var radii = BoxRadii(radius);
        // Works with colors multiplied by their opacity, so see-through pixels don't leave dark fringes.
        // Rows first, kept with 16-bit precision, then columns in blocks that fit the processor's cache.
        var mid = GC.AllocateUninitializedArray<ushort>(checked(w * h * 4));
        Par.Rows(h, (y0, y1) =>
        {
            var a = new float[w * 4];
            var b = new float[w * 4];
            for (int y = y0; y < y1; y++)
            {
                int row = y * w * 4;
                for (int x = 0; x < w; x++)
                {
                    int i = row + x * 4;
                    float al = data[i + 3];
                    float k = al * (256f / 255f);
                    a[x * 4] = data[i] * k;
                    a[x * 4 + 1] = data[i + 1] * k;
                    a[x * 4 + 2] = data[i + 2] * k;
                    a[x * 4 + 3] = al * 256f;
                }
                BlurLine(ref a, ref b, w, 4, radii, true);
                for (int j = 0; j < w * 4; j++) mid[row + j] = (ushort)(a[j] + 0.5f);
            }
        });
        const int block = 16;
        int blocks = (w + block - 1) / block;
        Parallel.For(0, blocks, bl =>
        {
            int x0 = bl * block, bw = Math.Min(block, w - x0), lanes = bw * 4;
            var a = new float[h * lanes];
            var b = new float[h * lanes];
            for (int y = 0; y < h; y++)
            {
                int from = (y * w + x0) * 4;
                for (int j = 0; j < lanes; j++) a[y * lanes + j] = mid[from + j];
            }
            BlurLine(ref a, ref b, h, lanes, radii, true);
            for (int y = 0; y < h; y++)
            {
                int to = (y * w + x0) * 4;
                for (int j = 0; j < lanes; j += 4) WriteBack(a, y * lanes + j, data, to + j, 1f / 256f);
            }
        });
    }

    static void WriteBack(float[] f, int from, byte[] data, int to, float scale)
    {
        float a = f[from + 3] * scale;
        data[to + 3] = Adjust.Clamp(a);
        if (a <= 0) return;
        float k = 255f / a * scale;
        data[to] = Adjust.Clamp(f[from] * k);
        data[to + 1] = Adjust.Clamp(f[from + 1] * k);
        data[to + 2] = Adjust.Clamp(f[from + 2] * k);
    }

    /// <summary>Softens a selection. Outside the picture counts as not selected.</summary>
    public static Mask BlurMask(Mask mask, double sigma)
    {
        if (sigma <= 0) return mask.Clone();
        if (sigma < 2) return SmallBlur(mask, sigma);
        int w = mask.Width, h = mask.Height;
        var radii = BoxRadii(sigma);
        var mid = GC.AllocateUninitializedArray<ushort>(w * h);
        Par.Rows(h, (y0, y1) =>
        {
            var a = new float[w];
            var b = new float[w];
            for (int y = y0; y < y1; y++)
            {
                for (int x = 0; x < w; x++) a[x] = mask.Data[y * w + x] * 256f;
                BlurLine(ref a, ref b, w, 1, radii, false);
                for (int x = 0; x < w; x++) mid[y * w + x] = (ushort)(a[x] + 0.5f);
            }
        });
        var result = new Mask(w, h);
        const int block = 32;
        Parallel.For(0, (w + block - 1) / block, bl =>
        {
            int x0 = bl * block, lanes = Math.Min(block, w - x0);
            var a = new float[h * lanes];
            var b = new float[h * lanes];
            for (int y = 0; y < h; y++)
                for (int j = 0; j < lanes; j++) a[y * lanes + j] = mid[y * w + x0 + j];
            BlurLine(ref a, ref b, h, lanes, radii, false);
            for (int y = 0; y < h; y++)
                for (int j = 0; j < lanes; j++) result.Data[y * w + x0 + j] = Adjust.Clamp(a[y * lanes + j] / 256f);
        });
        return result;
    }

    /// <summary>A true Gaussian for very small amounts, where box blurs are too coarse.</summary>
    static Mask SmallBlur(Mask mask, double sigma)
    {
        int w = mask.Width, h = mask.Height, reach = (int)Math.Ceiling(sigma * 3);
        var kernel = new float[reach * 2 + 1];
        float sum = 0;
        for (int i = -reach; i <= reach; i++) sum += kernel[i + reach] = (float)Math.Exp(-i * i / (2 * sigma * sigma));
        for (int i = 0; i < kernel.Length; i++) kernel[i] /= sum;
        var mid = new float[w * h];
        Par.Rows(h, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
                for (int x = 0; x < w; x++)
                {
                    float v = 0;
                    for (int k = Math.Max(-reach, -x); k <= Math.Min(reach, w - 1 - x); k++) v += mask.Data[y * w + x + k] * kernel[k + reach];
                    mid[y * w + x] = v;
                }
        });
        var result = new Mask(w, h);
        Par.Rows(h, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
                for (int x = 0; x < w; x++)
                {
                    float v = 0;
                    for (int k = Math.Max(-reach, -y); k <= Math.Min(reach, h - 1 - y); k++) v += mid[(y + k) * w + x] * kernel[k + reach];
                    result.Data[y * w + x] = Adjust.Clamp(v);
                }
        });
        return result;
    }

    public static void MotionBlur(PixelBuffer img, double angle, double distance)
    {
        int n = Math.Max(1, (int)Math.Floor(distance + 0.5));
        if (n < 2) return;
        int w = img.Width, h = img.Height;
        var data = img.Data;
        var src = (byte[])data.Clone();
        double rad = angle * Math.PI / 180, dx = Math.Cos(rad), dy = -Math.Sin(rad);
        var ox = new int[n];
        var oy = new int[n];
        for (int k = 0; k < n; k++)
        {
            double t = k - (n - 1) / 2.0;
            ox[k] = (int)Math.Floor(dx * t + 0.5);
            oy[k] = (int)Math.Floor(dy * t + 0.5);
        }
        Par.Rows(h, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    long r = 0, g = 0, b = 0, a = 0;
                    for (int k = 0; k < n; k++)
                    {
                        int i = (Math.Clamp(y + oy[k], 0, h - 1) * w + Math.Clamp(x + ox[k], 0, w - 1)) * 4;
                        int al = src[i + 3];
                        b += src[i] * al;
                        g += src[i + 1] * al;
                        r += src[i + 2] * al;
                        a += al;
                    }
                    int o = (y * w + x) * 4;
                    data[o + 3] = Adjust.Clamp(a / (double)n);
                    if (a == 0) continue;
                    data[o] = Adjust.Clamp(b / (double)a);
                    data[o + 1] = Adjust.Clamp(g / (double)a);
                    data[o + 2] = Adjust.Clamp(r / (double)a);
                }
            }
        }, 1);
    }

    // ---------- sharpen, noise, mosaic ----------

    public static void UnsharpMask(PixelBuffer img, double amount, double radius, double threshold)
    {
        var blurred = img.Clone();
        GaussianBlur(blurred, radius);
        double k = amount / 100;
        Par.Rows(img.Height, (y0, y1) =>
        {
            var d = img.Data.AsSpan(y0 * img.Width * 4, (y1 - y0) * img.Width * 4);
            var b = blurred.Data.AsSpan(y0 * img.Width * 4, (y1 - y0) * img.Width * 4);
            for (int i = 0; i + 3 < d.Length; i += 4)
                for (int c = i; c < i + 3; c++)
                {
                    int diff = d[c] - b[c];
                    if (Math.Abs(diff) * 2 >= threshold) d[c] = Adjust.Clamp(d[c] + diff * k);
                }
        });
    }

    public static void AddNoise(PixelBuffer img, double amount, bool monochrome, int? seed = null)
    {
        double spread = amount / 100 * 255;
        int start = seed ?? Random.Shared.Next();
        Par.Rows(img.Height, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                var rnd = new Random(unchecked(start + y * 7919));
                var d = img.Data.AsSpan(y * img.Width * 4, img.Width * 4);
                for (int i = 0; i < d.Length; i += 4)
                {
                    if (d[i + 3] == 0) continue;
                    double n = (rnd.NextDouble() * 2 - 1) * spread;
                    d[i + 2] = Adjust.Clamp(d[i + 2] + n);
                    if (!monochrome) n = (rnd.NextDouble() * 2 - 1) * spread;
                    d[i + 1] = Adjust.Clamp(d[i + 1] + n);
                    if (!monochrome) n = (rnd.NextDouble() * 2 - 1) * spread;
                    d[i] = Adjust.Clamp(d[i] + n);
                }
            }
        });
    }

    public static void Pixelate(PixelBuffer img, double cellSize)
    {
        double size = Math.Max(2, Math.Round(cellSize, MidpointRounding.AwayFromZero)) * img.Scale;
        int w = img.Width, h = img.Height;
        var data = img.Data;
        // Squares are counted from the layer's corner, also when only part of the layer is here.
        List<int> Edges(double origin, int length)
        {
            var edges = new List<int> { 0 };
            for (double c = Math.Floor(origin / size) + 1; ; c++)
            {
                int e = (int)Math.Round(c * size - origin);
                if (e >= length) break;
                if (e > edges[^1]) edges.Add(e);
            }
            edges.Add(length);
            return edges;
        }
        var xs = Edges(img.OriginX, w);
        var ys = Edges(img.OriginY, h);
        Parallel.For(0, ys.Count - 1, by =>
        {
            for (int bx = 0; bx < xs.Count - 1; bx++)
            {
                double r = 0, g = 0, b = 0, a = 0;
                int n = 0;
                for (int y = ys[by]; y < ys[by + 1]; y++)
                    for (int x = xs[bx]; x < xs[bx + 1]; x++)
                    {
                        int i = (y * w + x) * 4;
                        double al = data[i + 3];
                        b += data[i] * al;
                        g += data[i + 1] * al;
                        r += data[i + 2] * al;
                        a += al;
                        n++;
                    }
                byte ob = a > 0 ? Adjust.Clamp(b / a) : (byte)0, og = a > 0 ? Adjust.Clamp(g / a) : (byte)0, or = a > 0 ? Adjust.Clamp(r / a) : (byte)0;
                byte oa = n > 0 ? Adjust.Clamp(a / n) : (byte)0;
                for (int y = ys[by]; y < ys[by + 1]; y++)
                    for (int x = xs[bx]; x < xs[bx + 1]; x++)
                    {
                        int i = (y * w + x) * 4;
                        data[i] = ob;
                        data[i + 1] = og;
                        data[i + 2] = or;
                        data[i + 3] = oa;
                    }
            }
        });
    }

    // ---------- edges ----------

    delegate double Kernel(int a, int b, int c, int d, int e, int f, int g, int h, int i);

    /// <summary>Works out each color from its 3 x 3 neighbourhood (a b c / d e f / g h i).</summary>
    static void Convolve(PixelBuffer img, Kernel fn)
    {
        int w = img.Width, h = img.Height;
        var data = img.Data;
        var src = (byte[])data.Clone();
        Par.Rows(h, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                int r0 = Math.Max(0, y - 1) * w * 4, r1 = y * w * 4, r2 = Math.Min(h - 1, y + 1) * w * 4;
                for (int x = 0; x < w; x++)
                {
                    int xl = Math.Max(0, x - 1) * 4, xc = x * 4, xr = Math.Min(w - 1, x + 1) * 4;
                    for (int c = 0; c < 3; c++)
                        data[r1 + xc + c] = Adjust.Clamp(fn(src[r0 + xl + c], src[r0 + xc + c], src[r0 + xr + c], src[r1 + xl + c], src[r1 + xc + c],
                            src[r1 + xr + c], src[r2 + xl + c], src[r2 + xc + c], src[r2 + xr + c]));
                }
            }
        });
    }

    /// <summary>White paper with dark lines where colors change sharply.</summary>
    public static void FindEdges(PixelBuffer img) => Convolve(img, (a, b, c, d, _, f, g, h, i) =>
    {
        double gx = -a - 2 * d - g + c + 2 * f + i, gy = -a - 2 * b - c + g + 2 * h + i;
        return 255 - Math.Min(255, Math.Sqrt(gx * gx + gy * gy));
    });

    /// <summary>Grey relief, as if pressed into metal.</summary>
    public static void Emboss(PixelBuffer img)
    {
        Convolve(img, (a, b, _, d, _, f, _, h, i) => 128 - a - b - d + f + h + i);
        Adjust.Desaturate(img);
    }
}
