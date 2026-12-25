using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>A picture inside a scene.</summary>
/// <param name="Step">How many image pixels one pixel of it covers.</param>
/// <param name="Place">For Free Transform: where every one of its pixels goes. X, Y and Step don't count then.</param>
public sealed record ScenePart(Raster Pixels, double X = 0, double Y = 0, double Step = 1, SKMatrix? Place = null);

/// <summary>One layer of a scene: pictures to mix in, or a change of the colors of everything below.</summary>
/// <param name="Mask">Dark parts hide the layer there (or keep the colors as they were).</param>
/// <param name="Adjust">Not null = this layer has no picture of its own.</param>
/// <param name="Clipped">Layers that show only where this one is.</param>
/// <param name="Dress">An outline and a shadow the parts don't have yet, with the size of the whole picture.</param>
public sealed record SceneItem(SKBlendMode Blend, double Opacity, IReadOnlyList<ScenePart> Parts, ScenePart? Mask = null, Action<PixelBuffer>? Adjust = null, IReadOnlyList<SceneItem>? Clipped = null, (LayerEffects Effects, int Width, int Height)? Dress = null);

/// <summary>
/// Puts layers together, bottom to top. The window, saved files, thumbnails and the AI all look through this,
/// so what you see is what you save.
/// </summary>
public static class Compositor
{
    /// <summary>The layers as they are, each from its copy at 1/2^level of its size.</summary>
    /// <param name="instead">What to show in place of a layer, or null for the layer itself.</param>
    public static List<SceneItem> Scene(IEnumerable<Layer> layers, int level = 0, Func<Layer, SceneItem?>? instead = null)
    {
        var all = layers as IReadOnlyList<Layer> ?? [.. layers];
        var scene = new List<SceneItem>();
        static bool Seen(Layer l) => l.Visible && l.Opacity > 0;
        for (int i = 0; i < all.Count; i++)
        {
            var l = all[i];
            var clipped = new List<SceneItem>();
            if (l is { Adjustment: null, Clipped: false }) // a clipped one that comes by here has nothing to show on, so it is no base either
                for (; i + 1 < all.Count && all[i + 1].Clipped; i++)
                    if (Seen(all[i + 1])) clipped.Add(instead?.Invoke(all[i + 1]) ?? Item(all[i + 1], level));
            if (!Seen(l)) continue;
            if (clipped.Count == 0) scene.Add(instead?.Invoke(l) ?? Item(l, level));
            else if (instead?.Invoke(l) is { } other) scene.Add(other with { Clipped = clipped });
            else scene.Add(Item(l.Bare, level) with { Blend = BlendModes.For(l.BlendMode), Opacity = l.Opacity, Clipped = clipped, Dress = l.Effects is { } fx ? (fx, l.Pixels.Width, l.Pixels.Height) : null });
        }
        return scene;
    }

    /// <summary>Clipped layers on their own, without the layer they show on.</summary>
    public static List<SceneItem> Loose(IEnumerable<Layer> clipped) => [.. clipped.Where(l => l.Visible && l.Opacity > 0).Select(l => Item(l))];

    /// <summary>The layer that a clipped layer shows on, or null when it has none and is seen whole.</summary>
    public static Layer? BaseOf(IReadOnlyList<Layer> layers, Layer clipped)
    {
        int i = layers.IndexOfLayer(clipped);
        if (i < 0 || !clipped.Clipped) return null;
        while (i > 0 && layers[i].Clipped) i--;
        return layers[i] is { Clipped: false, Adjustment: null } below ? below : null;
    }

    static int IndexOfLayer(this IReadOnlyList<Layer> layers, Layer l)
    {
        for (int i = 0; i < layers.Count; i++) if (layers[i] == l) return i;
        return -1;
    }

    public static SceneItem Item(Layer l, int level = 0) => l.Adjustment is { } a
        ? new SceneItem(BlendModes.For(l.BlendMode), l.Opacity, [], MaskOf(l, level), a.Op.Run)
        : new SceneItem(BlendModes.For(l.BlendMode), l.Opacity, [new ScenePart(l.Mip(level), Step: 1 << level)]);

    public static ScenePart? MaskOf(Layer l, int level = 0) => l is { MaskOn: true, Mask: { } m } ? new ScenePart(m.Mip(level), Step: 1 << level) : null;

    /// <summary>
    /// Draws a scene into one part of a raster, over whatever is there.
    /// An image pixel (x, y) lands on (panX + x * zoom, panY + y * zoom). Nothing outside the region is touched.
    /// </summary>
    public static void Draw(IReadOnlyList<SceneItem> scene, Raster to, IntRect region, double zoom = 1, double panX = 0, double panY = 0)
    {
        region = region.Intersect(to.Bounds());
        if (region.IsEmpty) return;
        // Pictures go in groups; an adjustment has to wait until everything below it is there.
        for (int i = 0; i < scene.Count;)
        {
            if (scene[i].Adjust is { } change)
            {
                var item = scene[i++];
                Raster? mask = null;
                if (item.Mask is { } m)
                {
                    mask = new Raster(region.W, region.H);
                    Pictures([new SceneItem(SKBlendMode.SrcOver, 1, [m])], mask, mask.Bounds(), zoom, panX - region.X, panY - region.Y);
                }
                Adjust(to, region, change, item.Blend, item.Opacity, mask);
                continue;
            }
            if (scene[i] is { Dress: not null } or { Clipped: not null })
            {
                var item = scene[i++];
                if (item.Dress is { } dress)
                {
                    var image = IntRect.FromEdges((int)Math.Floor(panX), (int)Math.Floor(panY), (int)Math.Round(panX + dress.Width * zoom), (int)Math.Round(panY + dress.Height * zoom));
                    item = Dress(item with { Dress = null }, dress.Effects, region, image, zoom, panX, panY);
                }
                else item = Joined(item, region, zoom, panX, panY);
                Pictures([item], to, region, zoom, panX, panY);
                continue;
            }
            int end = i;
            while (end < scene.Count && scene[end] is { Adjust: null, Dress: null, Clipped: null }) end++;
            Pictures([.. scene.Skip(i).Take(end - i)], to, region, zoom, panX, panY);
            i = end;
        }
    }

    /// <summary>Puts a layer and what is clipped to it together in one picture, for one part of the screen.</summary>
    static SceneItem Joined(SceneItem item, IntRect region, double zoom, double panX, double panY)
    {
        var below = new Raster(region.W, region.H);
        Pictures([item with { Blend = SKBlendMode.SrcOver, Opacity = 1, Clipped = null }], below, below.Bounds(), zoom, panX - region.X, panY - region.Y);
        // Mixed as if the layer was solid. How see-through it is comes back at the end, so its soft edges stay exactly as they were.
        var both = Solid(PixelBuffer.Read(below, below.Bounds()));
        Draw(item.Clipped!, both, both.Bounds(), zoom, panX - region.X, panY - region.Y);
        Par.Rows(region.H, (y0, y1) =>
        {
            for (int i = y0 * both.Stride; i < y1 * both.Stride; i += 4)
            {
                int alpha = below.Data[i + 3];
                for (int c = i; c < i + 3; c++) both.Data[c] = (byte)((both.Data[c] * alpha + 127) / 255);
                both.Data[i + 3] = (byte)alpha;
            }
        });
        return new SceneItem(item.Blend, item.Opacity, [new ScenePart(both, (region.X - panX) / zoom, (region.Y - panY) / zoom, 1 / zoom)]);
    }

    /// <summary>The lowest layers of a picture, put together no bigger than this.</summary>
    public static Raster Small(ImageDocument d, int layers, int maxSide)
    {
        double zoom = Math.Min(1, maxSide / (double)Math.Max(d.Width, d.Height));
        int level = zoom >= 1 ? 0 : (int)Math.Floor(Math.Log2(1 / zoom) + 0.001);
        var small = new Raster(Math.Max(1, (int)Math.Round(d.Width * zoom)), Math.Max(1, (int)Math.Round(d.Height * zoom)));
        Draw(Scene(d.Layers.Take(layers), level), small, small.Bounds(), zoom);
        return small;
    }

    /// <summary>
    /// Adds an outline and a shadow to something that is not a layer yet, such as a layer being resized.
    /// They are made at the size of the screen, for one part of it, so they can follow the mouse.
    /// </summary>
    /// <param name="image">Where the whole picture is on the screen. What is outside it has no outline or shadow.</param>
    public static SceneItem Dress(SceneItem plain, LayerEffects fx, IntRect region, IntRect image, double zoom, double panX, double panY)
    {
        var e = fx with { OutlineWidth = fx.OutlineWidth * zoom, ShadowDistance = fx.ShadowDistance * zoom, ShadowSoftness = fx.ShadowSoftness * zoom };
        var box = region.Grow(Math.Min(e.Reach, 1500)).Intersect(image);
        if (box.IsEmpty) return plain with { Parts = [] };
        var bare = new Raster(box.W, box.H);
        Draw([plain with { Blend = SKBlendMode.SrcOver, Opacity = 1 }], bare, bare.Bounds(), zoom, panX - box.X, panY - box.Y);
        var dressed = new Raster(box.W, box.H);
        e.Draw(bare, dressed, new IntRect(region.X - box.X, region.Y - box.Y, region.W, region.H));
        return new SceneItem(plain.Blend, plain.Opacity, [new ScenePart(dressed, (box.X - panX) / zoom, (box.Y - panY) / zoom, 1 / zoom)]);
    }

    static void Pictures(IReadOnlyList<SceneItem> items, Raster to, IntRect region, double zoom, double panX, double panY)
    {
        var images = new Dictionary<Raster, SKImage>(ReferenceEqualityComparer.Instance);
        SKImage ImageOf(Raster r) => images.TryGetValue(r, out var known) ? known : images[r] = r.AsImage();
        foreach (var item in items)
        {
            foreach (var p in item.Parts) ImageOf(p.Pixels);
            if (item.Mask is { } m) ImageOf(m.Pixels);
        }
        try
        {
            // Bands of rows are put together at the same time, one per processor core.
            Par.Rows(region.H, (y0, y1) =>
            {
                int top = region.Y + y0;
                var info = new SKImageInfo(region.W, y1 - y0, SKColorType.Bgra8888, SKAlphaType.Premul);
                using var surface = SKSurface.Create(info, to.Pointer + top * to.Stride + region.X * 4, to.Stride);
                var c = surface.Canvas;
                c.Translate(-region.X, -top);
                using var paint = new SKPaint();
                // Dark parts of a mask let less of what is below them through.
                using var bright = SKColorFilter.CreateLumaColor();
                using var hide = new SKPaint { BlendMode = SKBlendMode.DstIn, ColorFilter = bright };
                foreach (var item in items)
                {
                    paint.BlendMode = item.Blend;
                    paint.Color = SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(item.Opacity, 0, 1) * 255));
                    if (item.Parts.Count == 1 && item.Mask is null) Put(item.Parts[0], paint);
                    else
                    {
                        // Several pieces of one layer are put together first, then mixed as one.
                        c.SaveLayer(paint);
                        foreach (var p in item.Parts) Put(p, null);
                        if (item.Mask is { } mask) Put(mask, hide);
                        c.Restore();
                    }
                }
                c.Flush();

                void Put(ScenePart p, SKPaint? with)
                {
                    var image = images[p.Pixels];
                    double scale = zoom * p.Step;
                    c.Save();
                    if (p.Place is { } place)
                    {
                        c.Translate((float)panX, (float)panY);
                        c.Scale((float)zoom);
                        c.Concat(place);
                        using var smooth = with?.Clone() ?? new SKPaint();
                        smooth.IsAntialias = true;
                        c.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear), smooth);
                    }
                    else
                    {
                        c.Translate((float)(panX + p.X * zoom), (float)(panY + p.Y * zoom));
                        c.Scale((float)scale);
                        c.DrawImage(image, 0, 0, new SKSamplingOptions(scale >= 2 || Math.Abs(scale - 1) < 1e-6 ? SKFilterMode.Nearest : SKFilterMode.Linear), with);
                    }
                    c.Restore();
                }
            }, minPerPart: 32);
        }
        finally
        {
            foreach (var image in images.Values) image.Dispose();
            GC.KeepAlive(items);
            GC.KeepAlive(to);
        }
    }

    /// <summary>Changes the colors that are already there. How see-through each pixel is stays the same.</summary>
    /// <param name="mask">As big as the region: the darker, the less changes.</param>
    public static void Adjust(Raster to, IntRect region, Action<PixelBuffer> change, SKBlendMode blend, double opacity, Raster? mask)
    {
        var before = PixelBuffer.Read(to, region);
        var after = before.Clone();
        change(after);
        if (blend != SKBlendMode.SrcOver)
        {
            // Mixed as if nothing was see-through, because only the colors count here.
            var (under, over) = (Solid(before), Solid(after));
            under.Draw(c =>
            {
                using var image = over.AsImage();
                using var paint = new SKPaint { BlendMode = blend };
                c.DrawImage(image, 0, 0, SKSamplingOptions.Default, paint);
            });
            Buffer.BlockCopy(under.Data, 0, after.Data, 0, after.Data.Length);
        }
        int strength = (int)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        Par.Rows(region.H, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                var b = before.Data.AsSpan(y * region.W * 4, region.W * 4);
                var a = after.Data.AsSpan(y * region.W * 4, region.W * 4);
                var m = mask is null ? default : mask.Data.AsSpan(y * mask.Stride, region.W * 4);
                for (int i = 0; i < b.Length; i += 4)
                {
                    int k = strength;
                    if (mask is not null) k = PixelBuffer.Mul255(k, (m[i] * 29 + m[i + 1] * 150 + m[i + 2] * 77 + 128) >> 8);
                    if (k != 255)
                        for (int c = i; c < i + 3; c++) a[c] = (byte)((a[c] * k + b[c] * (255 - k) + 127) / 255);
                    a[i + 3] = b[i + 3];
                }
            }
        });
        after.Write(to, region);
    }

    static Raster Solid(PixelBuffer from)
    {
        var r = new Raster(from.Width, from.Height, clear: false);
        Buffer.BlockCopy(from.Data, 0, r.Data, 0, r.Data.Length);
        for (int i = 3; i < r.Data.Length; i += 4) r.Data[i] = 255;
        return r;
    }
}
