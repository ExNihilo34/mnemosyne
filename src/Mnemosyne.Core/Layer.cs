using System.Text.Json.Serialization;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>The words and style of an editable text layer. The names match the project file format.</summary>
public sealed record TextSettings
{
    [JsonPropertyName("text")] public string Text { get; init; } = "";
    [JsonPropertyName("x")] public double X { get; init; }
    [JsonPropertyName("y")] public double Y { get; init; }
    [JsonPropertyName("size")] public double Size { get; init; } = 48;
    [JsonPropertyName("font")] public string Font { get; init; } = "Segoe UI";
    [JsonPropertyName("color")] public string Color { get; init; } = "#000000";
    [JsonPropertyName("bold")] public bool Bold { get; init; }
    [JsonPropertyName("italic")] public bool Italic { get; init; }
    [JsonPropertyName("align")] public string Align { get; init; } = "left";
    [JsonPropertyName("line_height")] public double LineHeight { get; init; } = 1.2;
    [JsonPropertyName("outline")] public string? Outline { get; init; }
    [JsonPropertyName("outline_width")] public double OutlineWidth { get; init; } = 2;
}

/// <summary>One see-through sheet in the stack that makes up the picture.</summary>
public sealed class Layer
{
    static int nextId;

    public string Id { get; } = $"layer-{Interlocked.Increment(ref nextId)}";
    public string Name { get; set; }
    public bool Visible { get; set; } = true;
    public double Opacity { get; set; } = 1;
    public string BlendMode { get; set; } = "normal";
    public TextSettings? Text { get; set; }
    public Raster Pixels { get; private set; }

    readonly object mipLock = new();
    readonly List<Raster> mips = []; // half size, quarter size, ... for smooth and quick zoomed-out views
    IntRect mipDirty;

    /// <summary>Goes up with every change to the pixels, so thumbnails know when to redraw.</summary>
    public int Version { get; private set; }

    public Layer(string name, int width, int height) : this(name, new Raster(width, height)) { }

    public Layer(string name, Raster pixels)
    {
        Name = name;
        Pixels = pixels;
    }

    public void SetPixels(Raster pixels)
    {
        lock (mipLock)
        {
            Pixels = pixels;
            mips.Clear();
            mipDirty = default;
            Version++;
        }
    }

    public void MarkDirty(IntRect r)
    {
        lock (mipLock)
        {
            mipDirty = mipDirty.Union(r.Intersect(new IntRect(0, 0, Pixels.Width, Pixels.Height)));
            Version++;
        }
    }

    /// <summary>The layer at 1/2^level of its size (level 0 is the layer itself).</summary>
    public Raster Mip(int level)
    {
        if (level <= 0) return Pixels;
        lock (mipLock)
        {
            if (!mipDirty.IsEmpty)
            {
                var src = Pixels;
                var dirty = mipDirty;
                foreach (var m in mips)
                {
                    dirty = IntRect.FromEdges(dirty.X / 2, dirty.Y / 2, (dirty.Right + 1) / 2, (dirty.Bottom + 1) / 2)
                        .Intersect(new IntRect(0, 0, m.Width, m.Height));
                    Halve(src, m, dirty);
                    src = m;
                }
                mipDirty = default;
            }
            while (mips.Count < level)
            {
                var src = mips.Count == 0 ? Pixels : mips[^1];
                var m = new Raster((src.Width + 1) / 2, (src.Height + 1) / 2, clear: false);
                Halve(src, m, new IntRect(0, 0, m.Width, m.Height));
                mips.Add(m);
            }
            return mips[level - 1];
        }
    }

    static void Halve(Raster src, Raster dst, IntRect r)
    {
        Par.Rows(r.H, (y0, y1) =>
        {
            for (int y = r.Y + y0; y < r.Y + y1; y++)
            {
                var a = src.Data.AsSpan(y * 2 * src.Stride, src.Stride);
                var b = src.Data.AsSpan(Math.Min(src.Height - 1, y * 2 + 1) * src.Stride, src.Stride);
                var d = dst.Data.AsSpan(y * dst.Stride, dst.Stride);
                for (int x = r.X; x < r.Right; x++)
                {
                    int i = x * 8;
                    int j = Math.Min(src.Width - 1, x * 2 + 1) * 4;
                    int o = x * 4;
                    d[o] = (byte)((a[i] + a[j] + b[i] + b[j] + 2) >> 2);
                    d[o + 1] = (byte)((a[i + 1] + a[j + 1] + b[i + 1] + b[j + 1] + 2) >> 2);
                    d[o + 2] = (byte)((a[i + 2] + a[j + 2] + b[i + 2] + b[j + 2] + 2) >> 2);
                    d[o + 3] = (byte)((a[i + 3] + a[j + 3] + b[i + 3] + b[j + 3] + 2) >> 2);
                }
            }
        });
    }
}

/// <summary>How a layer mixes with the layers below, by the names people know from other editors.</summary>
public static class BlendModes
{
    public static readonly IReadOnlyList<(string Id, string Name, SKBlendMode Mode)> All =
    [
        ("normal", "Normal", SKBlendMode.SrcOver),
        ("multiply", "Multiply", SKBlendMode.Multiply),
        ("screen", "Screen", SKBlendMode.Screen),
        ("overlay", "Overlay", SKBlendMode.Overlay),
        ("darken", "Darken", SKBlendMode.Darken),
        ("lighten", "Lighten", SKBlendMode.Lighten),
        ("color-dodge", "Color Dodge", SKBlendMode.ColorDodge),
        ("color-burn", "Color Burn", SKBlendMode.ColorBurn),
        ("hard-light", "Hard Light", SKBlendMode.HardLight),
        ("soft-light", "Soft Light", SKBlendMode.SoftLight),
        ("difference", "Difference", SKBlendMode.Difference),
        ("exclusion", "Exclusion", SKBlendMode.Exclusion),
        ("hue", "Hue", SKBlendMode.Hue),
        ("saturation", "Saturation", SKBlendMode.Saturation),
        ("color", "Color", SKBlendMode.Color),
        ("luminosity", "Luminosity", SKBlendMode.Luminosity),
    ];

    public static SKBlendMode For(string id)
    {
        foreach (var m in All) if (m.Id == id) return m.Mode;
        return SKBlendMode.SrcOver;
    }
}
