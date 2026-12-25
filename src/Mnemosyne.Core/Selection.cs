using System.Text.Json.Nodes;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>The part of the picture that edits are limited to.</summary>
public sealed class Selection
{
    public Mask Mask { get; }
    public IntRect Bounds { get; }

    Selection(Mask mask, IntRect bounds)
    {
        Mask = mask;
        Bounds = bounds;
    }

    /// <summary>Returns null when nothing is selected.</summary>
    public static Selection? From(Mask mask)
    {
        int w = mask.Width, h = mask.Height;
        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (int y = 0; y < h; y++)
        {
            var row = mask.Data.AsSpan(y * w, w);
            int first = row.IndexOfAnyExcept((byte)0);
            if (first < 0) continue;
            int last = row.LastIndexOfAnyExcept((byte)0);
            minX = Math.Min(minX, first);
            maxX = Math.Max(maxX, last);
            if (minY == h) minY = y;
            maxY = y;
        }
        return maxX < 0 ? null : new Selection(mask, IntRect.FromEdges(minX, minY, maxX + 1, maxY + 1));
    }

    public JsonObject BoundsJson() => new() { ["x"] = Bounds.X, ["y"] = Bounds.Y, ["width"] = Bounds.W, ["height"] = Bounds.H };

    // ---------- building masks ----------

    public static Mask Combine(Selection? current, Mask shape, string mode)
    {
        if (current is null)
            return mode is "subtract" or "intersect" ? new Mask(shape.Width, shape.Height) : shape;
        if (mode is not ("add" or "subtract" or "intersect")) return shape;
        var result = new Mask(shape.Width, shape.Height);
        var a = current.Mask.Data;
        var b = shape.Data;
        Par.Rows(shape.Height, (y0, y1) =>
        {
            for (int i = y0 * shape.Width; i < y1 * shape.Width; i++)
                result.Data[i] = mode switch
                {
                    "add" => (byte)(a[i] + b[i] - PixelBuffer.Mul255(a[i], b[i])),
                    "subtract" => PixelBuffer.Mul255(a[i], 255 - b[i]),
                    _ => PixelBuffer.Mul255(a[i], b[i]),
                };
        });
        return result;
    }

    public static Mask Invert(Mask mask)
    {
        var result = new Mask(mask.Width, mask.Height);
        for (int i = 0; i < mask.Data.Length; i++) result.Data[i] = (byte)(255 - mask.Data[i]);
        return result;
    }

    /// <summary>The same shape, this many pixels bigger on all sides. Everything in it is fully selected.</summary>
    public static Mask Grow(Mask mask, int by)
    {
        var (across, all) = (new Mask(mask.Width, mask.Height), new Mask(mask.Width, mask.Height));
        int w = mask.Width, h = mask.Height;
        for (int y = 0; y < h; y++)
            for (int x = 0, last = int.MinValue / 2; x < w + by; x++)
            {
                if (x < w && mask.Data[y * w + x] != 0) last = x;
                if (x - by >= 0 && x - last <= 2 * by) across.Data[y * w + x - by] = 255;
            }
        for (int x = 0; x < w; x++)
            for (int y = 0, last = int.MinValue / 2; y < h + by; y++)
            {
                if (y < h && across.Data[y * w + x] != 0) last = y;
                if (y - by >= 0 && y - last <= 2 * by) all.Data[(y - by) * w + x] = 255;
            }
        return all;
    }

    public static Mask Feather(Mask mask, double radius) => radius <= 0 ? mask : Filters.BlurMask(mask, radius / 2);

    /// <summary>
    /// Magic wand: picks pixels whose color is within tolerance (0-255) of the pixel at x, y.
    /// Contiguous = only the connected area.
    /// </summary>
    public static Mask ColorRange(PixelBuffer img, int x, int y, double tolerance, bool contiguous)
    {
        int w = img.Width, h = img.Height;
        var mask = new Mask(w, h);
        if (x < 0 || y < 0 || x >= w || y >= h) return mask;
        var data = img.Data;
        int s = (y * w + x) * 4;
        int b0 = data[s], g0 = data[s + 1], r0 = data[s + 2], a0 = data[s + 3];
        int tol = (int)Math.Floor(tolerance);
        bool Match(int p)
        {
            int i = p * 4;
            if (Math.Abs(data[i + 3] - a0) > tol) return false;
            if (a0 == 0 && data[i + 3] == 0) return true;
            return Math.Abs(data[i] - b0) <= tol && Math.Abs(data[i + 1] - g0) <= tol && Math.Abs(data[i + 2] - r0) <= tol;
        }
        var o = mask.Data;
        if (!contiguous)
        {
            Par.Rows(h, (y0, y1) =>
            {
                for (int p = y0 * w; p < y1 * w; p++) if (Match(p)) o[p] = 255;
            });
            return mask;
        }
        // Fills whole runs of a row at a time and remembers where to look in the rows above and below.
        var stack = new Stack<(int X, int Y)>();
        stack.Push((x, y));
        while (stack.Count > 0)
        {
            var (px, py) = stack.Pop();
            int row = py * w;
            if (o[row + px] != 0 || !Match(row + px)) continue;
            int left = px, right = px;
            while (left > 0 && o[row + left - 1] == 0 && Match(row + left - 1)) left--;
            while (right < w - 1 && o[row + right + 1] == 0 && Match(row + right + 1)) right++;
            o.AsSpan(row + left, right - left + 1).Fill(255);
            for (int ny = py - 1; ny <= py + 1; ny += 2)
            {
                if (ny < 0 || ny >= h) continue;
                bool inRun = false;
                for (int nx = left; nx <= right; nx++)
                {
                    int p = ny * w + nx;
                    bool open = o[p] == 0 && Match(p);
                    if (open && !inRun) stack.Push((nx, ny));
                    inRun = open;
                }
            }
        }
        return mask;
    }

    /// <summary>
    /// Finds the background by spreading in from the edges: a pixel joins if it's close in color to its
    /// neighbour and to the edge color it spread from. Works well for plain or softly graded backgrounds.
    /// </summary>
    public static (Mask Mask, double Fraction) Background(PixelBuffer img, double tolerance)
    {
        int w = img.Width, h = img.Height;
        var data = img.Data;
        var seedOf = GC.AllocateUninitializedArray<int>(w * h);
        Array.Fill(seedOf, -1);
        var stack = new Stack<int>();
        bool Near(int a, int b, double tol)
        {
            int i = a * 4, j = b * 4;
            if (data[i + 3] < 16 && data[j + 3] < 16) return true;
            return Math.Abs(data[i] - data[j]) <= tol && Math.Abs(data[i + 1] - data[j + 1]) <= tol
                && Math.Abs(data[i + 2] - data[j + 2]) <= tol && Math.Abs(data[i + 3] - data[j + 3]) <= tol;
        }
        void Seed(int p)
        {
            if (seedOf[p] >= 0) return;
            seedOf[p] = p;
            stack.Push(p);
        }
        for (int x = 0; x < w; x++)
        {
            Seed(x);
            Seed((h - 1) * w + x);
        }
        for (int y = 0; y < h; y++)
        {
            Seed(y * w);
            Seed(y * w + w - 1);
        }
        double step = Math.Max(4, tolerance / 3), far = tolerance * 2;
        void Visit(int q, int p, int s)
        {
            if (seedOf[q] >= 0) return;
            if (Near(q, p, step) && Near(q, s, far))
            {
                seedOf[q] = s;
                stack.Push(q);
            }
        }
        while (stack.Count > 0)
        {
            int p = stack.Pop(), s = seedOf[p], x = p % w;
            if (x > 0) Visit(p - 1, p, s);
            if (x < w - 1) Visit(p + 1, p, s);
            if (p >= w) Visit(p - w, p, s);
            if (p < w * (h - 1)) Visit(p + w, p, s);
        }
        var mask = new Mask(w, h);
        long count = 0;
        for (int p = 0; p < seedOf.Length; p++)
        {
            if (seedOf[p] < 0) continue;
            mask.Data[p] = 255;
            count++;
        }
        return (mask, count / (double)seedOf.Length);
    }

    /// <summary>Keeps a change only inside the selection: result = before * (1 - mask) + after * mask.</summary>
    public void Limit(Raster layer, byte[] before, IntRect area)
    {
        if (Mask.Width != layer.Width || Mask.Height != layer.Height) return;
        Par.Rows(area.H, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                var m = Mask.Data.AsSpan((area.Y + y) * Mask.Width + area.X, area.W);
                var now = layer.Data.AsSpan((area.Y + y) * layer.Stride + area.X * 4, area.W * 4);
                var old = before.AsSpan(y * area.W * 4, area.W * 4);
                for (int x = 0; x < m.Length; x++)
                {
                    int k = m[x];
                    if (k == 255) continue;
                    int i = x * 4;
                    if (k == 0)
                    {
                        old.Slice(i, 4).CopyTo(now.Slice(i, 4));
                        continue;
                    }
                    for (int c = i; c < i + 4; c++) now[c] = (byte)((old[c] * (255 - k) + now[c] * k + 127) / 255);
                }
            }
        });
    }

    /// <summary>A copy of the picture with everything outside the selection see-through.</summary>
    public static Raster Cut(Raster source, Selection? sel)
    {
        var copy = source.Clone();
        if (sel is null) return copy;
        Par.Rows(copy.Height, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                var m = sel.Mask.Data.AsSpan(y * copy.Width, copy.Width);
                var d = copy.Data.AsSpan(y * copy.Stride, copy.Stride);
                for (int x = 0; x < m.Length; x++)
                {
                    int k = m[x];
                    if (k == 255) continue;
                    for (int c = x * 4; c < x * 4 + 4; c++) d[c] = PixelBuffer.Mul255(d[c], k);
                }
            }
        });
        return copy;
    }
}
