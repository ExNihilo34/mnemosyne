namespace Mnemosyne.Core;

/// <summary>Changes the edge of a selection: smoother, further out or further in, softer.</summary>
public static class SelectionEdge
{
    /// <summary>First smooths, then moves the edge, then softens it, whatever is asked for.</summary>
    /// <param name="smooth">Corners and dents up to about this size go away.</param>
    /// <param name="grow">How many pixels the edge moves out, or in when negative.</param>
    /// <param name="soften">How wide the edge fades.</param>
    public static Mask Change(Mask mask, double smooth, double grow, double soften)
    {
        if (smooth > 0)
        {
            var soft = Selection.Feather(mask, smooth);
            mask = Each(soft, v => (byte)Math.Clamp((v - 127.5) * 4 + 127.5, 0, 255));
        }
        if (grow > 0) mask = Out(mask, grow);
        else if (grow < 0) mask = Selection.Invert(Out(Selection.Invert(mask), -grow)); // the edge of the picture is no edge, so it stays selected there
        return soften > 0 ? Selection.Feather(mask, soften) : mask;
    }

    static Mask Each(Mask from, Func<byte, byte> change)
    {
        var table = new byte[256];
        for (int i = 0; i < 256; i++) table[i] = change((byte)i);
        var result = new Mask(from.Width, from.Height);
        Par.Rows(from.Height, (y0, y1) =>
        {
            for (int i = y0 * from.Width; i < y1 * from.Width; i++) result.Data[i] = table[from.Data[i]];
        });
        return result;
    }

    /// <summary>
    /// Everything within this distance of the selection, with round corners and a fine edge.
    /// It measures the real distance in two steps, up and down first and then across (Felzenszwalb and Huttenlocher, 2012),
    /// so a big distance takes no longer than a small one.
    /// </summary>
    static Mask Out(Mask mask, double by)
    {
        int w = mask.Width, h = mask.Height;
        var result = new Mask(w, h);
        if (Selection.From(mask) is not { } sel) return result;
        var b = sel.Bounds.Grow((int)Math.Ceiling(by) + 1).Intersect(new IntRect(0, 0, w, h));
        const int far = 40000; // further than any picture is wide
        var down = new int[b.W * b.H];
        Par.Rows(b.W, (x0, x1) =>
        {
            for (int x = x0; x < x1; x++)
            {
                int away = far;
                for (int y = 0; y < b.H; y++) down[y * b.W + x] = away = mask.Data[(y + b.Y) * w + x + b.X] >= 128 ? 0 : Math.Min(far, away + 1);
                away = far;
                for (int y = b.H - 1; y >= 0; y--)
                {
                    ref int d = ref down[y * b.W + x];
                    d = away = Math.Min(d, away + 1);
                }
            }
        });
        Par.Rows(b.H, (y0, y1) =>
        {
            // For each row the nearest place is the lowest of many curves; at[] are the curves that count, and from[] where each begins.
            var at = new int[b.W];
            var from = new double[b.W + 1];
            for (int y = y0; y < y1; y++)
            {
                var row = down.AsSpan(y * b.W, b.W);
                int n = -1;
                for (int x = 0; x < b.W; x++)
                {
                    if (row[x] >= far) continue;
                    double start = double.NegativeInfinity;
                    while (n >= 0)
                    {
                        int p = at[n];
                        start = ((double)row[x] * row[x] + (double)x * x - (double)row[p] * row[p] - (double)p * p) / (2.0 * (x - p));
                        if (start > from[n]) break;
                        n--;
                        start = double.NegativeInfinity;
                    }
                    at[++n] = x;
                    from[n] = start;
                }
                if (n < 0) continue;
                for (int x = 0, k = 0; x < b.W; x++)
                {
                    while (k < n && from[k + 1] < x) k++;
                    double dx = x - at[k], dy = row[at[k]];
                    int i = (y + b.Y) * w + x + b.X;
                    result.Data[i] = Math.Max(mask.Data[i], (byte)Math.Clamp((by + 1 - Math.Sqrt(dx * dx + dy * dy)) * 255, 0, 255));
                }
            }
        });
        return result;
    }
}
