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
    /// <summary>Shows only where the layer below it is. Several clipped layers in a row all belong to the first layer under them that is not clipped.</summary>
    public bool Clipped { get; set; }
    public Raster Pixels { get; private set; }

    /// <summary>
    /// A grey picture as big as the layer: black hides the layer there, white shows it. Null = nothing is hidden.
    /// It is a layer itself, so every way of painting works on it too.
    /// </summary>
    public Layer? Mask { get; private set; }
    /// <summary>False = the mask is kept, but hides nothing for now.</summary>
    public bool MaskOn { get; private set; } = true;
    /// <summary>This is the mask of another layer.</summary>
    public bool IsMask => owner is not null;

    Layer? owner; // for a mask: the layer it hides parts of
    Raster? shown; // the pixels with the hidden parts taken out
    IntRect shownDirty;

    /// <summary>An outline and a shadow around what the layer shows. Null = none.</summary>
    public LayerEffects? Effects { get; private set; }
    Raster? dressed; // what is shown, with its outline and shadow
    IntRect dressedDirty;

    /// <summary>Not null = an adjustment layer: it changes the colors of everything below it, and its own pixels stay empty.</summary>
    public Adjustment? Adjustment { get; private set; }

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
            shown = dressed = null;
            bare = null;
            Version++;
        }
        owner?.MarkDirty(owner.Pixels.Bounds());
    }

    public void SetMask(Layer? mask, bool on = true)
    {
        lock (mipLock)
        {
            (Mask, MaskOn) = (mask, on);
            if (mask is not null) mask.owner = this;
            mips.Clear();
            mipDirty = default;
            shown = dressed = null;
            bare = null;
            Version++;
        }
    }

    public void SetEffects(LayerEffects? effects)
    {
        lock (mipLock)
        {
            Effects = effects;
            mips.Clear();
            mipDirty = default;
            dressed = null;
            bare = null;
            Version++;
        }
    }

    public void SetAdjustment(Adjustment? adjustment)
    {
        lock (mipLock)
        {
            Adjustment = adjustment;
            Version++;
        }
    }

    /// <summary>The layer as it looks: its pixels without what the mask hides, with their outline and shadow.</summary>
    public Raster Shown
    {
        get
        {
            lock (mipLock) return ShownNow();
        }
    }

    /// <summary>The pixels without what the mask hides, and without outline and shadow.</summary>
    public Raster Unhidden
    {
        get
        {
            lock (mipLock) return UnhiddenNow();
        }
    }

    Layer? bare;

    /// <summary>This layer without its outline and shadow. Layers clipped to it show on the layer itself, not on its shadow.</summary>
    public Layer Bare
    {
        get
        {
            lock (mipLock)
            {
                if (Effects is null) return this;
                var pixels = UnhiddenNow(); // also brings it up to date
                return bare ??= new Layer(Name, pixels);
            }
        }
    }

    Raster ShownNow()
    {
        var plain = UnhiddenNow();
        if (Effects is not { } effects) return plain;
        if (dressed is null)
        {
            dressed = new Raster(plain.Width, plain.Height);
            dressedDirty = dressed.Bounds();
        }
        if (!dressedDirty.IsEmpty) effects.Draw(plain, dressed, dressedDirty);
        dressedDirty = default;
        return dressed;
    }

    Raster UnhiddenNow()
    {
        if (!MaskOn || Mask?.Pixels is not { } mask || mask.Width != Pixels.Width || mask.Height != Pixels.Height) return Pixels;
        if (shown is null)
        {
            shown = new Raster(Pixels.Width, Pixels.Height, clear: false);
            shownDirty = shown.Bounds();
        }
        if (!shownDirty.IsEmpty) Hide(Pixels, mask, shown, shownDirty);
        shownDirty = default;
        return shown;
    }

    static void Hide(Raster from, Raster mask, Raster to, IntRect r) => Par.Rows(r.H, (y0, y1) =>
    {
        for (int y = r.Y + y0; y < r.Y + y1; y++)
        {
            var s = from.Data.AsSpan(y * from.Stride + r.X * 4, r.W * 4);
            var m = mask.Data.AsSpan(y * mask.Stride + r.X * 4, r.W * 4);
            var d = to.Data.AsSpan(y * to.Stride + r.X * 4, r.W * 4);
            for (int i = 0; i < d.Length; i += 4)
            {
                int v = (m[i] * 29 + m[i + 1] * 150 + m[i + 2] * 77 + 128) >> 8; // how bright the mask is there
                d[i] = (byte)((s[i] * v + 127) / 255);
                d[i + 1] = (byte)((s[i + 1] * v + 127) / 255);
                d[i + 2] = (byte)((s[i + 2] * v + 127) / 255);
                d[i + 3] = (byte)((s[i + 3] * v + 127) / 255);
            }
        }
    });

    /// <summary>A layer with the same content, sharing nothing with this one.</summary>
    public Layer Copy(string? name = null)
    {
        var copy = new Layer(name ?? Name, Adjustment is null ? Pixels.Clone() : new Raster(Pixels.Width, Pixels.Height)) { Visible = Visible, Opacity = Opacity, BlendMode = BlendMode, Text = Text, Clipped = Clipped };
        if (Mask is { } m) copy.SetMask(new Layer(m.Name, m.Pixels.Clone()), MaskOn);
        copy.SetEffects(Effects);
        copy.SetAdjustment(Adjustment);
        return copy;
    }

    public void MarkDirty(IntRect r)
    {
        lock (mipLock)
        {
            r = r.Intersect(Pixels.Bounds());
            shownDirty = shownDirty.Union(r);
            var seen = Effects is null || r.IsEmpty ? r : r.Grow(Effects.Reach).Intersect(Pixels.Bounds());
            dressedDirty = dressedDirty.Union(seen);
            mipDirty = mipDirty.Union(seen);
            Version++;
            bare?.MarkDirty(r);
        }
        owner?.MarkDirty(r);
    }

    /// <summary>The layer as it looks, at 1/2^level of its size.</summary>
    public Raster Mip(int level)
    {
        if (level <= 0) return Shown;
        lock (mipLock)
        {
            var full = ShownNow();
            if (!mipDirty.IsEmpty)
            {
                var src = full;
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
                var src = mips.Count == 0 ? full : mips[^1];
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
