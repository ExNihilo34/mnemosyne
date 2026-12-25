using System.Text.Json.Nodes;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>What changed since the last time the window was told.</summary>
[Flags]
public enum Change
{
    None = 0,
    /// <summary>Some pixels are different (see the area).</summary>
    Pixels = 1,
    /// <summary>The layer list is different: order, names, visibility, which one is active...</summary>
    Layers = 2,
    Selection = 4,
    /// <summary>The picture has a different size.</summary>
    Size = 8,
    History = 16,
    /// <summary>Another picture was opened, or it was closed.</summary>
    Document = 32,
    /// <summary>The name or the "unsaved" mark is different.</summary>
    Title = 64,
    /// <summary>Guide lines were added, moved or taken away.</summary>
    Guides = 128,
}

/// <summary>
/// The heart of the program: the open picture, its undo history, and the commands that change it.
/// Buttons, menus and the AI all run the same commands, so anything the program can do, the AI can do too.
/// </summary>
public sealed partial class Editor
{
    public ImageDocument? Doc { get; private set; }
    public History History { get; } = new();

    /// <summary>Raised after every command, on the thread that called <see cref="Flush"/>.</summary>
    public event Action<Change, IntRect>? Changed;

    /// <summary>An edit turned a text layer into ordinary pixels, so its words can't be edited any more. May come from another thread.</summary>
    public event Action<Layer>? WordsBecamePixels;

    readonly object pendingLock = new();
    Change pending;
    IntRect pendingArea;

    public Editor()
    {
        History.Changed += () => Notify(Change.History | Change.Title);
    }

    /// <summary>The open picture (commands only run when there is one).</summary>
    ImageDocument D => Doc ?? throw new CommandException("no image is open");

    public void Open(ImageDocument? doc)
    {
        trying = null;
        Doc = doc;
        History.Clear();
        Notify(Change.Document | Change.Layers | Change.Selection | Change.Size | Change.Pixels | Change.Title, doc?.Bounds ?? default);
        Flush();
    }

    void Notify(Change change, IntRect area = default)
    {
        // An outline or shadow shows outside the place that changed.
        if (!area.IsEmpty && Doc is { } d && d.Layers.Max(l => l.Effects?.Reach ?? 0) is > 0 and var reach) area = area.Grow(reach).Intersect(d.Bounds);
        lock (pendingLock)
        {
            pending |= change;
            pendingArea = pendingArea.Union(area);
        }
    }

    /// <summary>Tells the window about everything that changed since the last call.</summary>
    public void Flush()
    {
        Change change;
        IntRect area;
        lock (pendingLock)
        {
            (change, area) = (pending, pendingArea);
            pending = Change.None;
            pendingArea = default;
        }
        if (change != Change.None) Changed?.Invoke(change, area);
    }

    /// <summary>Marks the picture as changed, and says what to draw again.</summary>
    void Edited(Change change, IntRect area = default)
    {
        if (Doc is { } d)
        {
            d.Dirty = true;
            d.Changes++;
        }
        Notify(change | Change.Title, area);
    }

    public void MarkSaved(string? path, string name, int changesAtSave)
    {
        if (Doc is not { } d) return;
        d.Path = path;
        d.Name = name;
        d.Dirty = d.Changes != changesAtSave;
        Notify(Change.Title);
        Flush();
    }

    /// <summary>
    /// It was saved as a picture with all layers combined. The layers themselves are still only here, so it stays unsaved;
    /// a project keeps its own file, anything else goes on in the new one.
    /// </summary>
    public void MarkCombined(string path, string name, int changesAtSave)
    {
        if (Doc is not { } d) return;
        d.Combined = (name, changesAtSave);
        if (!ProjectFile.Is(d.Path))
        {
            (d.Path, d.Name) = (path, name);
            d.Dirty = true;
        }
        Notify(Change.Title);
        Flush();
    }

    public void MarkDirty()
    {
        if (Doc is not { } d) return;
        d.Dirty = true;
        Notify(Change.Title);
        Flush();
    }

    public string? Undo()
    {
        KeepAdjustment();
        var label = History.Undo();
        Flush();
        return label;
    }

    public string? Redo()
    {
        KeepAdjustment();
        var label = History.Redo();
        Flush();
        return label;
    }

    /// <summary>Goes back or forward until this many steps are done.</summary>
    public void GoToStep(int count)
    {
        History.GoTo(count);
        Flush();
    }

    // ---------- helpers for the commands ----------

    Layer Target(Args a)
    {
        var id = a.Text("layer_id");
        if (id is null) return D.ActiveLayer;
        return D.FindLayer(id) ?? throw new CommandException($"there is no layer with id \"{id}\"");
    }

    /// <summary>For painting: without a layer_id it goes to the mask when you are working on that.</summary>
    Layer PaintTarget(Args a) => a.Has("layer_id") || forAi ? Target(a) : D.PaintLayer;

    bool forAi; // the AI always means the layer, never its mask

    void Touch(Layer layer, IntRect area)
    {
        layer.MarkDirty(area);
        Edited(Change.Pixels, area);
    }

    /// <summary>The part of a layer an edit can touch: the given area, limited to the selection.</summary>
    /// <summary>Fills a part of a layer with matching picture from around it.</summary>
    void HealHole(Layer layer, string label, Mask hole, string advice, bool clip)
    {
        if (Selection.From(hole) is not { } found) return;
        // Enough of the surroundings to find matching pieces, but not the whole of a big picture.
        int margin = Math.Max(80, Math.Max(found.Bounds.W, found.Bounds.H));
        while (margin > 200 && found.Bounds.Grow(margin).Intersect(D.Bounds).Area > 6_000_000) margin = Math.Max(200, margin * 9 / 10); // more would take several GB of memory
        var around = found.Bounds.Grow(margin).Intersect(D.Bounds);
        Paint(layer, label, (px, area) =>
        {
            var work = PixelBuffer.Read(px, around);
            if (px.Part(around).IsEmpty()) throw new CommandException($"there is nothing on the layer \"{layer.Name}\" there. Click the layer with the picture first");
            var part = new byte[around.W * around.H];
            for (int y = 0; y < around.H; y++) Buffer.BlockCopy(hole.Data, (around.Y + y) * hole.Width + around.X, part, y * around.W, around.W);
            if (!Healing.Fill(work, part)) throw new CommandException($"there isn't enough picture around that spot to fill it. {advice}");
            work.Write(px, area, area.X - around.X, area.Y - around.Y);
        }, clip, found.Bounds);
    }

    IntRect EditArea(Layer layer, bool clip, IntRect? bounds)
    {
        var r = new IntRect(0, 0, layer.Pixels.Width, layer.Pixels.Height);
        if (bounds is { } b) r = r.Intersect(b);
        if (clip && D.Selection is { } s) r = r.Intersect(s.Bounds);
        return r;
    }

    /// <summary>
    /// Changes a layer's pixels and records an undo step holding only the part that really changed.
    /// If part of the picture is selected, only that part changes (unless clip is off).
    /// </summary>
    void Paint(Layer layer, string label, Action<Raster, IntRect> edit, bool clip = true, IntRect? bounds = null)
    {
        WithPixels(layer);
        var area = EditArea(layer, clip, bounds);
        var text = layer.Text;
        byte[]? before = null, after = null;
        IntRect box = default;
        if (!area.IsEmpty)
        {
            var old = layer.Pixels.CopyRegion(area);
            try
            {
                edit(layer.Pixels, area);
            }
            catch
            {
                layer.Pixels.WriteRegion(area, old); // never leave a half-finished edit behind
                layer.MarkDirty(area);
                throw;
            }
            if (clip) D.Selection?.Limit(layer.Pixels, old, area);
            box = ChangedBox(layer.Pixels, old, area);
            if (!box.IsEmpty)
            {
                before = box == area ? old : CropBytes(old, area, box);
                after = layer.Pixels.CopyRegion(box);
            }
        }
        if (box.IsEmpty && text is null)
        {
            Edited(Change.None);
            return;
        }
        // Painting on a text layer turns its words into ordinary pixels.
        layer.Text = null;
        var change = text is null ? Change.None : Change.Layers;
        void Apply(byte[]? bytes, TextSettings? t)
        {
            if (bytes is not null) layer.Pixels.WriteRegion(box, bytes);
            layer.Text = t;
            Touch(layer, box);
            Notify(change);
        }
        Touch(layer, box);
        Notify(change);
        if (text is not null) WordsBecamePixels?.Invoke(layer);
        History.Record(new HistoryEntry(label, () => Apply(before, text), () => Apply(after, null), box.Area * 8));
    }

    /// <summary>Like Paint, for drawing with the drawing engine. Drawing outside the area is cut off.</summary>
    void PaintWith(Layer layer, string label, Action<SKCanvas> draw, bool clip = true, IntRect? bounds = null) =>
        Paint(layer, label, (px, area) => px.Draw(canvas =>
        {
            canvas.ClipRect(new SKRect(area.X, area.Y, area.Right, area.Bottom));
            draw(canvas);
        }), clip, bounds);

    /// <summary>Runs a filter or adjustment. It sees a little more than the area it changes (a blur needs its neighbours).</summary>
    void ApplyOp(Layer layer, PixelOp op) =>
        Paint(layer, op.Label, (px, area) =>
        {
            var all = new IntRect(0, 0, px.Width, px.Height);
            var read = op.WholeLayer ? all : area.Grow(op.Pad).Intersect(all);
            var buf = PixelBuffer.Read(px, read);
            op.Run(buf);
            buf.Write(px, area, area.X - read.X, area.Y - read.Y);
        });

    static byte[] CropBytes(byte[] bytes, IntRect from, IntRect box)
    {
        var result = GC.AllocateUninitializedArray<byte>(box.W * box.H * 4);
        for (int y = 0; y < box.H; y++)
            Buffer.BlockCopy(bytes, ((box.Y - from.Y + y) * from.W + box.X - from.X) * 4, result, y * box.W * 4, box.W * 4);
        return result;
    }

    /// <summary>The smallest rectangle holding every pixel that differs from before.</summary>
    static IntRect ChangedBox(Raster now, byte[] before, IntRect area)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = 0; y < area.H; y++)
        {
            var a = now.Row(area.Y + y).Slice(area.X, area.W);
            var b = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(before.AsSpan(y * area.W * 4, area.W * 4));
            int first = a.CommonPrefixLength(b);
            if (first == area.W) continue;
            int last = area.W - 1;
            while (a[last] == b[last]) last--;
            minX = Math.Min(minX, first);
            maxX = Math.Max(maxX, last);
            minY = Math.Min(minY, y);
            maxY = y;
        }
        return maxX < 0 ? default : IntRect.FromEdges(area.X + minX, area.Y + minY, area.X + maxX + 1, area.Y + maxY + 1);
    }

    /// <summary>Changes the selection, with an undo step.</summary>
    void SetSelection(Selection? next, string label)
    {
        var d = D;
        var previous = d.Selection;
        void Apply(Selection? s)
        {
            d.Selection = s;
            Edited(Change.Selection);
        }
        Apply(next);
        long bytes = (long)d.Width * d.Height * ((previous is null ? 0 : 1) + (next is null ? 0 : 1));
        History.Record(new HistoryEntry(label, () => Apply(previous), () => Apply(next), bytes));
    }

    /// <summary>Puts a layer into the stack and makes it the active one.</summary>
    void Insert(Layer layer, int index, string label)
    {
        var d = D;
        string previous = d.ActiveLayerId;
        if (index < d.Layers.Count && d.Layers[index].Clipped) layer.Clipped = true; // in the middle of clipped layers it joins them
        void Apply()
        {
            d.Layers.Insert(index, layer);
            d.ActiveLayerId = layer.Id;
            Edited(Change.Layers | Change.Pixels, d.Bounds);
        }
        Apply();
        History.Record(new HistoryEntry(label, () =>
        {
            d.Layers.Remove(layer);
            d.ActiveLayerId = previous;
            Edited(Change.Layers | Change.Pixels, d.Bounds);
        }, Apply, layer.Pixels.ByteCount));
    }

    void Remove(Layer layer, string label, string nextActive)
    {
        var d = D;
        int index = d.IndexOf(layer.Id);
        string previous = d.ActiveLayerId;
        void Apply()
        {
            d.Layers.Remove(layer);
            d.ActiveLayerId = nextActive;
            Edited(Change.Layers | Change.Pixels, d.Bounds);
        }
        Apply();
        History.Record(new HistoryEntry(label, () =>
        {
            d.Layers.Insert(index, layer);
            d.ActiveLayerId = previous;
            Edited(Change.Layers | Change.Pixels, d.Bounds);
        }, Apply, layer.Pixels.ByteCount));
    }

    /// <summary>Changes one setting of a layer, with an undo step.</summary>
    void SetProperty<T>(Layer layer, string label, T before, T after, Action<T> set)
    {
        void Apply(T value)
        {
            set(value);
            Edited(Change.Layers | Change.Pixels, D.Bounds);
        }
        Apply(after);
        History.Record(new HistoryEntry(label, () => Apply(before), () => Apply(after)));
    }

    /// <summary>Replaces every layer's pixels (crop, resize, rotate...), remembering the old ones for undo.</summary>
    JsonObject Transform(string label, int w, int h, Func<Raster, Raster> change, Func<TextSettings, TextSettings?> mapText, double scale = 1, Func<RulerLine, RulerLine>? lines = null)
    {
        var d = D;
        if (ImageDocument.SizeProblem(w, h) is { } problem) throw new CommandException(problem);
        var before = d.Layers.Select(l => (Layer: l, l.Pixels, Mask: l.Mask?.Pixels, l.Text, l.Effects)).ToList();
        var after = d.Layers.Select(l => (Layer: l, Pixels: l.Adjustment is null ? change(l.Pixels) : new Raster(w, h), Mask: l.Mask is { } m ? FillOutside(change(m.Pixels), m.Pixels) : null, Text: l.Text is { } t ? mapText(t) : null, Effects: scale == 1 ? l.Effects : l.Effects?.Scaled(scale))).ToList();
        var (oldW, oldH, oldSelection, oldLines) = (d.Width, d.Height, d.Selection, d.Lines);
        IReadOnlyList<RulerLine> newLines = lines is null ? [] : RulerLine.Tidy(oldLines.Select(lines), w, h);
        void Apply(int nw, int nh, List<(Layer Layer, Raster Pixels, Raster? Mask, TextSettings? Text, LayerEffects? Effects)> layers, Selection? selection, IReadOnlyList<RulerLine> guides)
        {
            d.Width = nw;
            d.Height = nh;
            d.Lines = guides;
            foreach (var (l, px, mask, text, effects) in layers)
            {
                l.SetPixels(px);
                if (mask is not null) l.Mask!.SetPixels(mask);
                l.Text = text;
                if (l.Effects != effects) l.SetEffects(effects);
            }
            d.Selection = selection; // a selection doesn't survive a change of size
            Edited(Change.Size | Change.Layers | Change.Selection | Change.Pixels, d.Bounds);
        }
        Apply(w, h, after, null, newLines);
        long bytes = ((long)oldW * oldH + (long)w * h) * 4 * d.Layers.Count;
        History.Record(new HistoryEntry(label, () => Apply(oldW, oldH, before, oldSelection, oldLines), () => Apply(w, h, after, null, newLines), bytes));
        return new JsonObject { ["width"] = w, ["height"] = h };
    }

    // ---------- clipboard and dropped pictures (from the window) ----------

    (IntRect Place, int W, int H) lastCopy;

    /// <summary>The selected pixels of the active layer, cut to size, for the clipboard.</summary>
    public Raster CopyPiece(bool cut)
    {
        KeepAdjustment();
        var layer = WithPixels(D.ActiveLayer);
        var b = D.Selection?.Bounds ?? D.Bounds;
        var full = Selection.Cut(layer.Shown, D.Selection);
        var piece = new Raster(b.W, b.H, clear: false);
        piece.WriteRegion(piece.Bounds(), full.CopyRegion(b));
        lastCopy = (b, b.W, b.H);
        if (cut) Paint(layer, "Cut", (px, area) => Clear(px, area));
        Flush();
        return piece;
    }

    static void Clear(Raster px, IntRect area)
    {
        for (int y = area.Y; y < area.Bottom; y++) px.Row(y).Slice(area.X, area.W).Clear();
    }

    /// <summary>Puts a picture on a new layer: where it was copied from if it came from here, else in the middle.</summary>
    public string PasteAsLayer(Raster picture, string name = "Pasted layer", string label = "Paste", bool shrinkToFit = false)
    {
        KeepAdjustment();
        var d = D;
        double scale = shrinkToFit ? Math.Min(1, Math.Min(d.Width / (double)picture.Width, d.Height / (double)picture.Height)) : 1;
        if (scale < 1) picture = Resample.Resize(picture, Math.Max(1, (int)Math.Round(picture.Width * scale)), Math.Max(1, (int)Math.Round(picture.Height * scale)));
        bool ours = label == "Paste" && picture.Width == lastCopy.W && picture.Height == lastCopy.H
            && lastCopy.Place.Right <= d.Width && lastCopy.Place.Bottom <= d.Height;
        int x = ours ? lastCopy.Place.X : (int)Math.Round((d.Width - picture.Width) / 2.0);
        int y = ours ? lastCopy.Place.Y : (int)Math.Round((d.Height - picture.Height) / 2.0);
        var layer = new Layer(name, d.Width, d.Height);
        CopyInto(picture, layer.Pixels, x, y);
        History.Grouped(label, () =>
        {
            Insert(layer, d.IndexOf(d.ActiveLayerId) + 1, label);
            if (d.Selection is not null) SetSelection(null, label);
            return 0;
        });
        Flush();
        return layer.Id;
    }

    /// <summary>Copies pixels to (x, y) without any mixing. Parts outside are cut off.</summary>
    internal static void CopyInto(Raster from, Raster to, int x, int y)
    {
        var r = new IntRect(x, y, from.Width, from.Height).Intersect(new IntRect(0, 0, to.Width, to.Height));
        if (r.IsEmpty) return;
        Par.Rows(r.H, (y0, y1) =>
        {
            for (int i = y0; i < y1; i++)
                from.Row(r.Y + i - y).Slice(r.X - x, r.W).CopyTo(to.Row(r.Y + i).Slice(r.X, r.W));
        });
    }
}

public static class RasterExtensions
{
    public static IntRect Bounds(this Raster r) => new(0, 0, r.Width, r.Height);
}
