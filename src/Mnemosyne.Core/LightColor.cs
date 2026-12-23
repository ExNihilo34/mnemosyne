using System.Runtime.InteropServices;

namespace Mnemosyne.Core;

/// <summary>
/// "Light and Color": the changes a photo needs most, in one step. Every setting goes from -100 to 100, 0 = no change.
/// Black stays black, and making a photo brighter doesn't burn out the bright parts.
/// </summary>
public readonly record struct LightColor(double Exposure, double Contrast, double Highlights, double Shadows, double Warmth, double Tint, double Vibrance)
{
    /// <summary>Ready-made looks: a name, and the settings it starts with.</summary>
    public static readonly IReadOnlyList<(string Id, string Name, LightColor How)> Looks =
    [
        ("none", "Your own", default),
        ("brighter", "Brighter", new(28, 5, -10, 25, 0, 0, 10)),
        ("vivid", "Vivid", new(4, 22, -10, 12, 0, 0, 55)),
        ("warm", "Warm evening", new(4, 8, -12, 10, 48, 6, 18)),
        ("cool", "Cool morning", new(6, 5, 0, 8, -42, 0, 5)),
        ("soft", "Soft and faded", new(8, -30, -15, 30, 8, 0, -22)),
        ("moody", "Dark and moody", new(-22, 24, -28, -12, -10, 0, -25)),
        ("grey", "Black and white", new(0, 15, 0, 5, 0, 0, -100)),
    ];

    static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    static double Screen(double v) => v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;

    /// <summary>What a brightness from 0 to 1 becomes. Always rising, so no two tones ever swap places.</summary>
    double Tone(double x)
    {
        double stops = Exposure / 50;
        if (stops > 0)
        {
            // Middle grey gets as bright as in a camera, but white is only approached.
            double middle = Math.Min(0.97, Screen(Linear(0.5) * Math.Pow(2, stops)));
            x = 1 - Math.Pow(1 - x, Math.Log(1 - middle) / Math.Log(0.5));
        }
        else if (stops < 0) x = Screen(Linear(x) * Math.Pow(2, stops));
        double s = Shadows / 100, h = Highlights / 100, c = Contrast / 100;
        x += s * (s > 0 ? 1.6 : 0.9) * x * Math.Pow(1 - x, 3);
        x += h * (h > 0 ? 0.9 : 1.6) * (1 - x) * Math.Pow(x, 3);
        double curve = x * x * (3 - 2 * x); // an S
        return c > 0 ? x + (curve - x) * c : x + (0.25 + x / 2 - x) * -c * 0.8;
    }

    /// <summary>One table for each color (blue, green, red), from 0-255 to 0-1.</summary>
    float[][] Tables()
    {
        double t = Warmth / 100, m = Tint / 100;
        double r = Math.Pow(2, 0.32 * t + 0.12 * m), g = Math.Pow(2, 0.03 * t - 0.24 * m), b = Math.Pow(2, -0.42 * t + 0.12 * m);
        double keep = 0.299 * r + 0.587 * g + 0.114 * b; // a grey keeps its brightness
        var tables = new float[3][];
        double[] gain = [b / keep, g / keep, r / keep];
        for (int k = 0; k < 3; k++)
        {
            tables[k] = new float[256];
            for (int v = 0; v < 256; v++) tables[k][v] = (float)Math.Clamp(Tone(v / 255.0) * gain[k], 0, 1);
        }
        return tables;
    }

    public void Run(PixelBuffer img)
    {
        var tables = Tables();
        float[] blue = tables[0], green = tables[1], red = tables[2];
        float vib = (float)(Vibrance / 100);
        Par.Rows(img.Height, (y0, y1) =>
        {
            var words = MemoryMarshal.Cast<byte, uint>(img.Data.AsSpan(y0 * img.Width * 4, (y1 - y0) * img.Width * 4));
            for (int n = 0; n < words.Length; n++)
            {
                uint word = words[n];
                if (word >> 24 == 0) continue;
                float b = blue[word & 255], g = green[(word >> 8) & 255], r = red[(word >> 16) & 255];
                if (vib != 0)
                {
                    float max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                    float strong = max > 0 ? (max - min) / max : 0;
                    // Pale colors get more than strong ones, so faces and skies don't turn garish.
                    float f = vib > 0 ? 1 + vib * (1 - strong) * 1.2f : 1 + vib;
                    float grey = 0.299f * r + 0.587f * g + 0.114f * b;
                    (r, g, b) = (grey + (r - grey) * f, grey + (g - grey) * f, grey + (b - grey) * f);
                }
                words[n] = (word & 0xFF000000) | (Whole(r) << 16) | (Whole(g) << 8) | Whole(b);
            }
        });

        static uint Whole(float v) => (uint)(Math.Clamp(v, 0f, 1f) * 255 + 0.5f);
    }
}
