using SkiaSharp;

namespace Mnemosyne.Core;

public enum StrokeKind { Paint, Erase, Clone, Retouch }

public sealed record StrokeSettings
{
    public StrokeKind Kind { get; init; } = StrokeKind.Paint;
    public double Size { get; init; } = 20;
    public double Hardness { get; init; } = 0.8;
    public double Opacity { get; init; } = 1;
    public SKColor Color { get; init; } = SKColors.Black;
    /// <summary>Retouch Brush: what it does.</summary>
    public RetouchKind Retouch { get; init; }
    /// <summary>Clone Stamp: where to copy from, measured from the brush.</summary>
    public int OffsetX { get; init; }
    public int OffsetY { get; init; }
}

/// <summary>
/// One stroke with a brush, eraser, Clone Stamp or Retouch Brush. It paints straight onto the layer as points come in, so what you see
/// while dragging is exactly what you get. Only the 256 x 256 tiles the brush touches are remembered,
/// which keeps strokes quick on huge pictures and undo steps small.
/// </summary>
public sealed class StrokeSession
{
    const int T = 256;

    sealed class Tile
    {
        public IntRect Area;
        public required ushort[] Coverage; // how much paint has built up, 0-65535
        public required byte[] Before;
        public byte[]? Changed; // Retouch Brush: the same pixels with the full effect
    }

    readonly Layer layer;
    readonly Raster px;
    readonly Selection? selection;
    readonly StrokeSettings s;
    readonly Dictionary<(int, int), Tile> tiles = [];
    readonly double radius, spacing;
    readonly bool crisp;
    double lastX, lastY, carry;
    bool started;

    public StrokeSession(Layer layer, Selection? selection, StrokeSettings settings)
    {
        this.layer = layer;
        px = layer.Pixels;
        this.selection = selection;
        // On a mask, erasing means hiding.
        s = layer.IsMask && settings.Kind == StrokeKind.Erase ? settings with { Kind = StrokeKind.Paint, Color = SKColors.Black } : settings;
        radius = Math.Max(0.5, s.Size / 2);
        crisp = s.Hardness >= 0.99 || s.Size < 3;
        spacing = Math.Max(0.5, s.Size * 0.12);
    }

    public Layer Layer => layer;

    /// <summary>Continues the stroke to a point. Returns the area that changed.</summary>
    public IntRect Add(double x, double y)
    {
        IntRect dirty = default;
        if (!started)
        {
            started = true;
            (lastX, lastY) = (x, y);
            dirty = Dab(x, y);
        }
        else
        {
            double dx = x - lastX, dy = y - lastY, length = Math.Sqrt(dx * dx + dy * dy);
            if (length > 0)
            {
                double first = spacing - carry, count = Math.Max(0, Math.Floor((length - first) / spacing) + 1);
                // Only the part of the way that is near the picture counts, however far away the points are.
                var (enter, leave) = Near(dx / length, dy / length, length);
                double to = Math.Min(count - 1, Math.Ceiling((leave - first) / spacing));
                for (double i = Math.Max(0, Math.Floor((enter - first) / spacing)); i <= to; i++)
                {
                    double at = first + i * spacing;
                    dirty = dirty.Union(Dab(lastX + dx * at / length, lastY + dy * at / length));
                }
                carry = length - (first + (count - 1) * spacing);
                (lastX, lastY) = (x, y);
            }
        }
        if (!dirty.IsEmpty)
        {
            Compose(dirty);
            layer.MarkDirty(dirty);
        }
        return dirty;
    }

    /// <summary>From where to where a straight line from the last point can touch the picture. Nothing = leave before enter.</summary>
    (double Enter, double Leave) Near(double dirX, double dirY, double length)
    {
        double enter = 0, leave = length, reach = radius + 2;
        foreach (var (from, dir, size) in new[] { (lastX, dirX, px.Width), (lastY, dirY, px.Height) })
        {
            double low = -reach - from, high = size + reach - from;
            if (Math.Abs(dir) < 1e-12)
            {
                if (low > 0 || high < 0) return (0, -1);
                continue;
            }
            enter = Math.Max(enter, Math.Min(low / dir, high / dir));
            leave = Math.Min(leave, Math.Max(low / dir, high / dir));
        }
        return leave < enter ? (0, -1) : (enter, leave);
    }

    IEnumerable<(int, int)> TilesIn(IntRect r)
    {
        for (int ty = r.Y / T; ty <= (r.Bottom - 1) / T; ty++)
            for (int tx = r.X / T; tx <= (r.Right - 1) / T; tx++)
                yield return (tx, ty);
    }

    Tile TileAt((int X, int Y) key)
    {
        if (tiles.TryGetValue(key, out var tile)) return tile;
        var area = new IntRect(key.X * T, key.Y * T, T, T).Intersect(px.Bounds());
        tile = new Tile { Area = area, Coverage = new ushort[area.W * area.H], Before = px.CopyRegion(area) };
        tiles[key] = tile;
        return tile;
    }

    /// <summary>One round touch of the brush.</summary>
    IntRect Dab(double cx, double cy)
    {
        double reach = radius + 1;
        var box = IntRect.FromEdges((int)Math.Floor(cx - reach), (int)Math.Floor(cy - reach), (int)Math.Ceiling(cx + reach), (int)Math.Ceiling(cy + reach)).Intersect(px.Bounds());
        if (selection is not null) box = box.Intersect(selection.Bounds);
        if (box.IsEmpty) return default;
        double hard = Math.Min(0.99, Math.Max(0, s.Hardness)) * radius, fade = 1 / Math.Max(0.0001, radius - hard);
        foreach (var key in TilesIn(box))
        {
            var tile = TileAt(key);
            var r = box.Intersect(tile.Area);
            Par.Rows(r.H, (y0, y1) =>
            {
                for (int y = r.Y + y0; y < r.Y + y1; y++)
                {
                    double dy = y + 0.5 - cy;
                    int row = (y - tile.Area.Y) * tile.Area.W - tile.Area.X;
                    for (int x = r.X; x < r.Right; x++)
                    {
                        double dx = x + 0.5 - cx, dist = Math.Sqrt(dx * dx + dy * dy);
                        double a = crisp ? radius + 0.5 - dist : (radius - dist) * fade;
                        if (a <= 0) continue;
                        ref ushort c = ref tile.Coverage[row + x];
                        if (a >= 1) c = 65535;
                        else c = (ushort)(c + a * (65535 - c) + 0.5);
                    }
                }
            }, 64);
        }
        return box;
    }

    /// <summary>Works out the layer's pixels in an area again from the remembered ones and the paint so far.</summary>
    void Compose(IntRect dirty)
    {
        double strength = Math.Clamp(s.Opacity, 0, 1) * (s.Kind == StrokeKind.Paint ? s.Color.Alpha / 255.0 : 1) / 65535;
        int pb = s.Color.Blue, pg = s.Color.Green, pr = s.Color.Red;
        if (s.Kind == StrokeKind.Clone)
        {
            // Copies come from the layer as it was when the stroke began, so the stroke can't copy itself.
            var from = new IntRect(dirty.X + s.OffsetX, dirty.Y + s.OffsetY, dirty.W, dirty.H).Intersect(px.Bounds());
            if (from.IsEmpty) return;
        }
        foreach (var key in TilesIn(dirty))
        {
            if (!tiles.TryGetValue(key, out var tile)) continue;
            var r = dirty.Intersect(tile.Area);
            if (s.Kind == StrokeKind.Retouch) tile.Changed ??= WithEffect(tile.Area);
            Par.Rows(r.H, (y0, y1) =>
            {
                for (int y = r.Y + y0; y < r.Y + y1; y++)
                {
                    int row = (y - tile.Area.Y) * tile.Area.W - tile.Area.X;
                    var dst = px.Data.AsSpan(y * px.Stride, px.Stride);
                    for (int x = r.X; x < r.Right; x++)
                    {
                        int cov = tile.Coverage[row + x];
                        if (cov == 0) continue;
                        double a = cov * strength;
                        if (selection is not null) a *= selection.Mask.Data[y * px.Width + x] / 255.0;
                        int b = (row + x) * 4, o = x * 4;
                        double keep = 1 - a;
                        switch (s.Kind)
                        {
                            case StrokeKind.Erase:
                                for (int c = 0; c < 4; c++) dst[o + c] = (byte)(tile.Before[b + c] * keep + 0.5);
                                break;
                            case StrokeKind.Retouch:
                                for (int c = 0; c < 4; c++) dst[o + c] = (byte)(tile.Before[b + c] * keep + tile.Changed![b + c] * a + 0.5);
                                break;
                            case StrokeKind.Paint:
                                dst[o] = (byte)(tile.Before[b] * keep + pb * a + 0.5);
                                dst[o + 1] = (byte)(tile.Before[b + 1] * keep + pg * a + 0.5);
                                dst[o + 2] = (byte)(tile.Before[b + 2] * keep + pr * a + 0.5);
                                dst[o + 3] = (byte)(tile.Before[b + 3] * keep + 255 * a + 0.5);
                                break;
                            default:
                            {
                                uint src = Original(x + s.OffsetX, y + s.OffsetY);
                                keep = 1 - a * ((src >> 24) / 255.0);
                                dst[o] = (byte)(tile.Before[b] * keep + (src & 255) * a + 0.5);
                                dst[o + 1] = (byte)(tile.Before[b + 1] * keep + ((src >> 8) & 255) * a + 0.5);
                                dst[o + 2] = (byte)(tile.Before[b + 2] * keep + ((src >> 16) & 255) * a + 0.5);
                                dst[o + 3] = (byte)(tile.Before[b + 3] * keep + (src >> 24) * a + 0.5);
                                break;
                            }
                        }
                    }
                }
            }, 64);
        }
    }

    /// <summary>The pixels of a tile with the full effect of the Retouch Brush, made from the layer as it was before the stroke. What is see-through stays so.</summary>
    byte[] WithEffect(IntRect area)
    {
        int reach = Retouch.Reach(s.Retouch, s.Size);
        var seen = new IntRect(area.X - reach, area.Y - reach, area.W + 2 * reach, area.H + 2 * reach).Intersect(px.Bounds());
        var img = new PixelBuffer(seen.W, seen.H);
        Par.Rows(seen.H, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
                for (int x = 0; x < seen.W; x++)
                {
                    uint p = Original(seen.X + x, seen.Y + y), alpha = p >> 24;
                    int o = (y * seen.W + x) * 4;
                    for (int c = 0; c < 3; c++) img.Data[o + c] = alpha == 0 ? (byte)0 : (byte)Math.Min(255, (((p >> (8 * c)) & 255) * 255 + alpha / 2) / alpha);
                    img.Data[o + 3] = (byte)alpha;
                }
        });
        Retouch.Run(img, s.Retouch, s.Size);
        var result = new byte[area.W * area.H * 4];
        for (int y = 0; y < area.H; y++)
            for (int x = 0; x < area.W; x++)
            {
                int from = ((area.Y - seen.Y + y) * seen.W + area.X - seen.X + x) * 4, to = (y * area.W + x) * 4, alpha = (int)(Original(area.X + x, area.Y + y) >> 24);
                for (int c = 0; c < 3; c++) result[to + c] = (byte)((img.Data[from + c] * alpha + 127) / 255);
                result[to + 3] = (byte)alpha;
            }
        return result;
    }

    /// <summary>A pixel as it was before the stroke began (0 = outside the picture).</summary>
    uint Original(int x, int y)
    {
        if (x < 0 || y < 0 || x >= px.Width || y >= px.Height) return 0;
        if (tiles.TryGetValue((x / T, y / T), out var t))
            return BitConverter.ToUInt32(t.Before, ((y - t.Area.Y) * t.Area.W + x - t.Area.X) * 4);
        return BitConverter.ToUInt32(px.Data, y * px.Stride + x * 4);
    }

    /// <summary>The tiles this stroke changed, with their pixels before it.</summary>
    internal List<(IntRect Area, byte[] Before)> Finish() => tiles.Values.Select(t => (t.Area, t.Before)).ToList();

    /// <summary>Puts everything back as it was.</summary>
    public IntRect Cancel()
    {
        IntRect all = default;
        foreach (var t in tiles.Values)
        {
            px.WriteRegion(t.Area, t.Before);
            all = all.Union(t.Area);
        }
        tiles.Clear();
        layer.MarkDirty(all);
        return all;
    }
}

public sealed partial class Editor
{
    StrokeSession? stroke;

    /// <summary>Starts a stroke that follows the mouse. Finish it with <see cref="EndStroke"/>. With onNewLayer the paint gets a layer of its own right above this one, in the same undo step.</summary>
    public void BeginStroke(Layer layer, StrokeSettings settings, bool onNewLayer = false)
    {
        CancelStroke();
        KeepAdjustment();
        if (!onNewLayer) WithPixels(layer);
        if (onNewLayer)
        {
            var fresh = new Layer($"Layer {D.Layers.Count}", D.Width, D.Height);
            strokeLayer = (fresh, D.IndexOf(layer.Id) + 1, D.ActiveLayerId);
            D.Layers.Insert(strokeLayer.Value.Index, fresh);
            D.ActiveLayerId = fresh.Id;
            Notify(Change.Layers);
            layer = fresh;
        }
        stroke = new StrokeSession(layer, D.Selection, settings);
    }

    (Layer Layer, int Index, string Before)? strokeLayer;

    /// <summary>Takes the stroke's own layer out again; what was painted goes in as one step, or not at all.</summary>
    void TakeStrokeLayerOut()
    {
        if (strokeLayer is not { } own) return;
        strokeLayer = null;
        D.Layers.Remove(own.Layer);
        D.ActiveLayerId = own.Before;
        Notify(Change.Layers | Change.Pixels, D.Bounds);
    }

    public bool InStroke => stroke is not null;

    public void AddToStroke(double x, double y)
    {
        if (stroke is null) return;
        var dirty = stroke.Add(x, y);
        if (dirty.IsEmpty) return;
        Notify(Change.Pixels, dirty);
        Flush();
    }

    public void CancelStroke()
    {
        if (stroke is null) return;
        var area = stroke.Cancel();
        stroke = null;
        Notify(Change.Pixels, area);
        TakeStrokeLayerOut();
        Flush();
    }

    /// <summary>Finishes the stroke and records it as one undo step.</summary>
    public void EndStroke(string label)
    {
        if (stroke is not { } session) return;
        stroke = null;
        if (strokeLayer is { } own)
        {
            bool painted = session.Finish().Any(part => !ChangedBox(own.Layer.Pixels, part.Item2, part.Item1).IsEmpty);
            TakeStrokeLayerOut();
            if (painted) Insert(own.Layer, own.Index, label);
        }
        else CommitStroke(session, label);
        Flush();
    }

    void CommitStroke(StrokeSession session, string label)
    {
        var layer = session.Layer;
        var parts = new List<(IntRect Box, byte[] Before, byte[] After)>();
        foreach (var (area, before) in session.Finish())
        {
            var box = ChangedBox(layer.Pixels, before, area);
            if (!box.IsEmpty) parts.Add((box, CropBytes(before, area, box), layer.Pixels.CopyRegion(box)));
        }
        if (parts.Count == 0) return;
        var text = layer.Text;
        layer.Text = null;
        var change = text is null ? Change.None : Change.Layers;
        void Apply(bool after, TextSettings? t)
        {
            foreach (var p in parts)
            {
                layer.Pixels.WriteRegion(p.Box, after ? p.After : p.Before);
                Touch(layer, p.Box);
            }
            layer.Text = t;
            Notify(change);
        }
        foreach (var p in parts) Edited(Change.Pixels, p.Box);
        Notify(change);
        if (text is not null) WordsBecamePixels?.Invoke(layer);
        History.Record(new HistoryEntry(label, () => Apply(false, text), () => Apply(true, null), parts.Sum(p => p.Box.Area * 8)));
    }
}
