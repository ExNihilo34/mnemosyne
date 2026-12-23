namespace Mnemosyne.Core;

/// <summary>Color and brightness changes. Each one works on a <see cref="PixelBuffer"/> in place.</summary>
public static class Adjust
{
    /// <summary>Changes colors through a table of 256 answers worked out once. Channel: rgb, red, green or blue.</summary>
    public static void ApplyTable(PixelBuffer img, byte[] table, string channel = "rgb")
    {
        Par.Rows(img.Height, (y0, y1) =>
        {
            var d = img.Data.AsSpan(y0 * img.Width * 4, (y1 - y0) * img.Width * 4);
            if (channel is "red" or "green" or "blue")
            {
                for (int i = channel == "red" ? 2 : channel == "green" ? 1 : 0; i < d.Length; i += 4) d[i] = table[d[i]];
                return;
            }
            for (int i = 0; i + 3 < d.Length; i += 4)
            {
                d[i] = table[d[i]];
                d[i + 1] = table[d[i + 1]];
                d[i + 2] = table[d[i + 2]];
            }
        });
    }

    /// <summary>Rounds to the nearest whole number (halves to even), limited to 0-255.</summary>
    internal static byte Clamp(double v) => v <= 0 || double.IsNaN(v) ? (byte)0 : v >= 255 ? (byte)255 : (byte)Math.Round(v, MidpointRounding.ToEven);

    public static void BrightnessContrast(PixelBuffer img, double brightness, double contrast)
    {
        double b = brightness * 1.5;
        double c = contrast * 2.55;
        double f = 259 * (c + 255) / (255 * (259 - c));
        var table = new byte[256];
        for (int v = 0; v < 256; v++) table[v] = Clamp(f * (v + b - 128) + 128);
        ApplyTable(img, table);
    }

    internal static double Hue(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6) return p + (q - p) * 6 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
        return p;
    }

    public static void HueSaturation(PixelBuffer img, double hue, double saturation, double lightness)
    {
        double hs = hue / 360, sf = 1 + saturation / 100, lf = lightness / 100;
        Par.Rows(img.Height, (y0, y1) =>
        {
            var px = img.Data.AsSpan(y0 * img.Width * 4, (y1 - y0) * img.Width * 4);
            uint lastIn = 0, lastOut = 0; // neighbouring pixels are often the same color
            bool haveLast = false;
            var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(px);
            for (int n = 0; n < words.Length; n++)
            {
                uint word = words[n];
                if (word >> 24 == 0) continue;
                uint rgb = word & 0xFFFFFF;
                if (haveLast && rgb == lastIn)
                {
                    words[n] = (word & 0xFF000000) | lastOut;
                    continue;
                }
                double r = ((rgb >> 16) & 255) / 255.0, g = ((rgb >> 8) & 255) / 255.0, b = (rgb & 255) / 255.0;
                double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                double l = (max + min) / 2, h = 0, s = 0;
                if (max != min)
                {
                    double d = max - min;
                    s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
                    if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
                    else if (max == g) h = (b - r) / d + 2;
                    else h = (r - g) / d + 4;
                    h /= 6;
                }
                h = (h + hs + 1) % 1;
                s = Math.Clamp(s * sf, 0, 1);
                l = lf >= 0 ? l + (1 - l) * lf : l * (1 + lf);
                uint outR, outG, outB;
                if (s == 0) outR = outG = outB = (uint)Math.Floor(l * 255 + 0.5);
                else
                {
                    double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
                    outR = (uint)Math.Floor(Hue(p, q, h + 1.0 / 3) * 255 + 0.5);
                    outG = (uint)Math.Floor(Hue(p, q, h) * 255 + 0.5);
                    outB = (uint)Math.Floor(Hue(p, q, h - 1.0 / 3) * 255 + 0.5);
                }
                lastIn = rgb;
                lastOut = (Math.Min(255, outR) << 16) | (Math.Min(255, outG) << 8) | Math.Min(255, outB);
                haveLast = true;
                words[n] = (word & 0xFF000000) | lastOut;
            }
        });
    }

    public static void Invert(PixelBuffer img)
    {
        var table = new byte[256];
        for (int v = 0; v < 256; v++) table[v] = (byte)(255 - v);
        ApplyTable(img, table);
    }

    static void Grey(PixelBuffer img, Func<double, byte> fn)
    {
        Par.Rows(img.Height, (y0, y1) =>
        {
            var d = img.Data.AsSpan(y0 * img.Width * 4, (y1 - y0) * img.Width * 4);
            for (int i = 0; i + 3 < d.Length; i += 4)
                d[i] = d[i + 1] = d[i + 2] = fn(0.299 * d[i + 2] + 0.587 * d[i + 1] + 0.114 * d[i]);
        });
    }

    public static void Desaturate(PixelBuffer img) => Grey(img, y => (byte)Math.Min(255, Math.Floor(y + 0.5)));

    public static void Threshold(PixelBuffer img, double level) => Grey(img, y => y >= level ? (byte)255 : (byte)0);

    public static void Posterize(PixelBuffer img, double levels)
    {
        double n = Math.Max(2, Math.Round(levels)) - 1;
        var table = new byte[256];
        for (int v = 0; v < 256; v++) table[v] = Clamp(Math.Floor(v / 255.0 * n + 0.5) * (255 / n));
        ApplyTable(img, table);
    }

    // ---------- Levels and Curves ----------

    public static byte[] LevelsTable(double black = 0, double white = 255, double gamma = 1, double outBlack = 0, double outWhite = 255)
    {
        var table = new byte[256];
        double span = Math.Max(1, white - black), power = 1 / Math.Max(0.01, gamma);
        for (int v = 0; v < 256; v++)
        {
            double t = (v - black) / span;
            t = t <= 0 ? 0 : t >= 1 ? 1 : Math.Pow(t, power);
            table[v] = Clamp(outBlack + t * (outWhite - outBlack));
        }
        return table;
    }

    /// <summary>
    /// A smooth line through the given (input, output) points. It never overshoots between points,
    /// so a gentle S-curve can't produce strange bright or dark bands.
    /// </summary>
    public static byte[] CurveTable(IEnumerable<(double X, double Y)> points)
    {
        var pts = new List<(double X, double Y)>();
        foreach (var p in points.Select(p => (X: Math.Clamp(p.X, 0, 255), Y: Math.Clamp(p.Y, 0, 255))).OrderBy(p => p.X))
            if (pts.Count == 0 || p.X > pts[^1].X) pts.Add(p);
        var table = new byte[256];
        int n = pts.Count;
        if (n == 0)
        {
            for (int v = 0; v < 256; v++) table[v] = (byte)v;
            return table;
        }
        if (n == 1)
        {
            Array.Fill(table, Clamp(pts[0].Y));
            return table;
        }
        var d = new double[n - 1];
        for (int i = 0; i < n - 1; i++) d[i] = (pts[i + 1].Y - pts[i].Y) / (pts[i + 1].X - pts[i].X);
        var m = new double[n];
        m[0] = d[0];
        for (int i = 1; i < n - 1; i++) m[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) / 2;
        m[n - 1] = d[n - 2];
        for (int i = 0; i < n - 1; i++)
        {
            if (d[i] == 0)
            {
                m[i] = m[i + 1] = 0;
                continue;
            }
            double a = m[i] / d[i], b = m[i + 1] / d[i], s = a * a + b * b;
            if (s > 9)
            {
                double k = 3 / Math.Sqrt(s);
                m[i] = k * a * d[i];
                m[i + 1] = k * b * d[i];
            }
        }
        int seg = 0;
        for (int v = 0; v < 256; v++)
        {
            if (v <= pts[0].X) table[v] = Clamp(pts[0].Y);
            else if (v >= pts[n - 1].X) table[v] = Clamp(pts[n - 1].Y);
            else
            {
                while (v > pts[seg + 1].X) seg++;
                double h = pts[seg + 1].X - pts[seg].X, t = (v - pts[seg].X) / h, t2 = t * t, t3 = t2 * t;
                table[v] = Clamp((2 * t3 - 3 * t2 + 1) * pts[seg].Y + (t3 - 2 * t2 + t) * h * m[seg] + (-2 * t3 + 3 * t2) * pts[seg + 1].Y + (t3 - t2) * h * m[seg + 1]);
            }
        }
        return table;
    }

    /// <summary>How many pixels have each brightness, for the graph in Levels and Curves. Big pictures are sampled.</summary>
    public static int[] Histogram(Raster img, string channel = "rgb")
    {
        var hist = new int[256];
        int step = Math.Max(1, (int)Math.Sqrt((double)img.Width * img.Height / 400000));
        for (int y = 0; y < img.Height; y += step)
        {
            for (int x = 0; x < img.Width; x += step)
            {
                var (r, g, b, a) = img.Pixel(x, y);
                if (a == 0) continue;
                hist[channel switch { "red" => r, "green" => g, "blue" => b, _ => (int)Math.Round(0.299 * r + 0.587 * g + 0.114 * b) }]++;
            }
        }
        return hist;
    }

    /// <summary>
    /// Stretches each color so the darkest 0.5% becomes black and the brightest 0.5% white:
    /// fixes dull, hazy or tinted photos in one step.
    /// </summary>
    public static void AutoTone(PixelBuffer img)
    {
        var data = img.Data;
        for (int c = 0; c < 3; c++)
        {
            var hist = new int[256];
            int counted = 0;
            for (int i = 0; i < data.Length; i += 4)
            {
                if (data[i + 3] < 8) continue;
                hist[data[i + c]]++;
                counted++;
            }
            double clip = Math.Max(1, Math.Floor((counted == 0 ? data.Length / 4 : counted) * 0.005));
            int lo = 0;
            for (long sum = 0; lo < 255 && (sum += hist[lo]) <= clip; lo++) { }
            int hi = 255;
            for (long sum = 0; hi > 0 && (sum += hist[hi]) <= clip; hi--) { }
            // A channel with only one value (a plain white layer, say) is left alone.
            if (hi <= lo) continue;
            var table = new byte[256];
            for (int v = 0; v < 256; v++) table[v] = Clamp((v - lo) * 255.0 / (hi - lo));
            ApplyTable(img, table, c == 2 ? "red" : c == 1 ? "green" : "blue");
        }
    }
}
