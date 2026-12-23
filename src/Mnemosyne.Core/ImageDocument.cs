using System.Globalization;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>A problem to show to the person in plain words (not a crash).</summary>
public class CommandException(string message) : Exception(message);

/// <summary>The picture being edited: its size and its stack of layers.</summary>
public sealed class ImageDocument
{
    /// <summary>Bigger pictures would need several gigabytes of memory.</summary>
    public const int MaxSide = 16000;
    public const long MaxPixels = 100_000_000;

    public int Width { get; set; }
    public int Height { get; set; }
    public string Name { get; set; }
    /// <summary>Where it was last saved or opened from (null = never saved).</summary>
    public string? Path { get; set; }
    public bool Dirty { get; set; }
    /// <summary>The last picture file it was saved to with all layers combined, and how many edits there were by then.</summary>
    public (string Name, int Changes)? Combined { get; set; }
    /// <summary>It has more in it than a picture file can hold: several layers, editable words or a mask.</summary>
    public bool HasLayers => Layers.Count > 1 || Layers.Any(l => l.Text is not null || l.Mask is not null || l.Effects is not null);
    /// <summary>Counts edits, so a save knows if more came in while it was writing.</summary>
    public int Changes { get; set; }
    public Selection? Selection { get; set; }
    /// <summary>Bottom to top.</summary>
    public List<Layer> Layers { get; set; } = [];
    public string ActiveLayerId
    {
        get => activeId;
        set
        {
            if (activeId != value) maskActive = false;
            activeId = value;
        }
    }

    string activeId = "";
    bool maskActive;

    /// <summary>Painting goes to the mask of the active layer instead of the layer itself.</summary>
    public bool MaskActive
    {
        get => maskActive && ActiveLayer.Mask is not null;
        set => maskActive = value;
    }

    /// <summary>What the painting tools paint on.</summary>
    public Layer PaintLayer => MaskActive ? ActiveLayer.Mask! : ActiveLayer;

    public IntRect Bounds => new(0, 0, Width, Height);

    public ImageDocument(int width, int height, string background = "white", string name = "Untitled")
    {
        Width = width;
        Height = height;
        Name = name;
        var bg = new Layer("Background", width, height);
        if (background is not ("transparent" or "") && CssColor.TryParse(background, out var c))
            bg.Pixels.Draw(g => g.Clear(c));
        Layers.Add(bg);
        ActiveLayerId = bg.Id;
    }

    public ImageDocument(int width, int height, string name, List<Layer> layers, int active)
    {
        Width = width;
        Height = height;
        Name = name;
        Layers = layers;
        ActiveLayerId = (active >= 0 && active < layers.Count ? layers[active] : layers[^1]).Id;
    }

    /// <summary>Says what's wrong with a picture size, or null if it's fine.</summary>
    public static string? SizeProblem(long w, long h)
    {
        if (w < 1 || h < 1) return "the size must be at least 1 x 1 pixel";
        if (w > MaxSide || h > MaxSide) return $"the longest side Mnemosyne supports is {MaxSide.ToString("N0", CultureInfo.InvariantCulture)} pixels";
        if (w * h > MaxPixels) return $"that would be {Math.Round(w * h / 1e6)} megapixels, and Mnemosyne supports up to {MaxPixels / 1_000_000}";
        return null;
    }

    public Layer ActiveLayer => FindLayer(ActiveLayerId) ?? Layers[^1];
    public Layer? FindLayer(string id) => Layers.Find(l => l.Id == id);
    public int IndexOf(string id) => Layers.FindIndex(l => l.Id == id);

    /// <summary>Combines all visible layers into one picture.</summary>
    public Raster Composite(IntRect? area = null)
    {
        var r = area ?? Bounds;
        var result = new Raster(r.W, r.H);
        DrawLayers(Layers, result, r);
        return result;
    }

    internal static void DrawLayers(IReadOnlyList<Layer> layers, Raster result, IntRect r)
    {
        var visible = layers.Where(l => l.Visible && l.Opacity > 0).Select(l => (l, img: l.Shown.AsImage())).ToList();
        try
        {
            // Bands of rows are combined at the same time, one per processor core.
            Par.Rows(r.H, (y0, y1) =>
            {
                var info = new SKImageInfo(r.W, y1 - y0, SKColorType.Bgra8888, SKAlphaType.Premul);
                using var surface = SKSurface.Create(info, result.Pointer + y0 * result.Stride, result.Stride);
                foreach (var (l, img) in visible)
                {
                    using var paint = LayerPaint(l);
                    surface.Canvas.DrawImage(img, -r.X, -r.Y - y0, SKSamplingOptions.Default, paint);
                }
                surface.Canvas.Flush();
            }, minPerPart: 64);
        }
        finally
        {
            foreach (var (_, img) in visible) img.Dispose();
        }
        GC.KeepAlive(result);
    }

    public static SKPaint LayerPaint(Layer l) => new()
    {
        BlendMode = BlendModes.For(l.BlendMode),
        Color = SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(l.Opacity, 0, 1) * 255)),
    };

    /// <summary>The whole picture, no bigger than maxSide on its longest side.</summary>
    public Raster CompositeScaled(int maxSide, out double scale)
    {
        scale = Math.Min(1.0, maxSide / (double)Math.Max(Width, Height));
        var full = Composite();
        if (scale >= 1) return full;
        return Resample.Resize(full, Math.Max(1, (int)Math.Round(Width * scale)), Math.Max(1, (int)Math.Round(Height * scale)));
    }

    /// <summary>A description of the picture and its layers, for the AI.</summary>
    public JsonObject Describe()
    {
        var layers = new JsonArray();
        for (int i = Layers.Count - 1; i >= 0; i--)
        {
            var l = Layers[i];
            var o = new JsonObject
            {
                ["id"] = l.Id,
                ["name"] = l.Name,
                ["visible"] = l.Visible,
                ["opacity"] = l.Opacity,
                ["blend_mode"] = l.BlendMode,
                ["position_from_bottom"] = i,
            };
            if (l.Mask is not null) o["mask"] = l.MaskOn ? "hides parts of this layer" : "turned off";
            if (l.Effects is { } e) o["effects"] = System.Text.Json.JsonSerializer.SerializeToNode(e);
            if (l.Text is { } t)
                o["text"] = new JsonObject
                {
                    ["words"] = t.Text, ["x"] = t.X, ["y"] = t.Y, ["size"] = t.Size, ["font"] = t.Font, ["color"] = t.Color, ["align"] = t.Align,
                };
            layers.Add(o);
        }
        JsonObject? sel = null;
        if (Selection is { } s)
        {
            sel = s.BoundsJson();
            sel["note"] = "Painting, filters and adjustments only change pixels inside the selection.";
        }
        return new JsonObject
        {
            ["name"] = Name,
            ["width"] = Width,
            ["height"] = Height,
            ["active_layer_id"] = ActiveLayerId,
            ["layers"] = layers,
            ["selection"] = sel,
        };
    }
}

/// <summary>Changing the size of pictures.</summary>
public static class Resample
{
    public static readonly SKSamplingOptions Smooth = new(SKCubicResampler.Mitchell);

    public static Raster Resize(Raster src, int width, int height)
    {
        // Shrinking a lot in one go looks rough, so halve step by step first.
        while (src.Width / 2.0 >= width && src.Height / 2.0 >= height)
        {
            var half = new Raster(Math.Max(1, (int)Math.Round(src.Width / 2.0, MidpointRounding.AwayFromZero)), Math.Max(1, (int)Math.Round(src.Height / 2.0, MidpointRounding.AwayFromZero)));
            Stretch(src, half, new SKRect(0, 0, half.Width, half.Height), new SKSamplingOptions(SKFilterMode.Linear));
            src = half;
        }
        if (src.Width == width && src.Height == height) return src;
        var result = new Raster(width, height);
        Stretch(src, result, new SKRect(0, 0, width, height), Smooth);
        return result;
    }

    /// <summary>Draws all of src into the given rectangle of dst.</summary>
    public static void Stretch(Raster src, Raster dst, SKRect to, SKSamplingOptions sampling)
    {
        using var img = src.AsImage();
        Par.Rows(dst.Height, (y0, y1) =>
        {
            var info = new SKImageInfo(dst.Width, y1 - y0, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, dst.Pointer + y0 * dst.Stride, dst.Stride);
            using var paint = new SKPaint();
            surface.Canvas.Translate(0, -y0);
            surface.Canvas.DrawImage(img, new SKRect(0, 0, src.Width, src.Height), to, sampling, paint);
            surface.Canvas.Flush();
        }, minPerPart: 64);
        GC.KeepAlive(src);
        GC.KeepAlive(dst);
    }
}
