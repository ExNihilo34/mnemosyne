using System.Text.Json.Nodes;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>Layer masks: hiding parts of a layer without erasing them.</summary>
public sealed partial class Editor
{
    void AddMaskCommands(Dictionary<string, Func<Args, JsonObject?>> h)
    {
        h["add_layer_mask"] = a =>
        {
            var l = Target(a);
            if (l.Mask is not null) throw new CommandException("this layer already has a mask");
            string show = a.Text("show") ?? (D.Selection is null ? "all" : "selection");
            if (show != "all" && D.Selection is null) throw new CommandException("nothing is selected");
            var sel = D.Selection?.Mask.Data;
            var mask = NewMask(show switch { "selection" => i => sel![i], "outside_selection" => i => (byte)(255 - sel![i]), _ => _ => 255 });
            return History.Grouped("Add Mask", () =>
            {
                SetMask(l, mask, true, "Add Mask");
                if (show != "all") SetSelection(null, "Add Mask"); // the mask has taken over its job
                return Ok(("layer_id", l.Id));
            });
        };
        h["remove_layer_mask"] = a =>
        {
            var l = WithMask(a);
            if (a.Flag("apply")) WithPixels(l);
            if (a.Flag("apply")) History.Grouped<int>("Apply Mask", () => MergeMask(l, "Apply Mask"));
            else SetMask(l, null, true, "Delete Mask");
            return Ok(("layer_id", l.Id));
        };
        h["set_layer_mask"] = a =>
        {
            var l = WithMask(a);
            bool on = a.Flag("on");
            if (on != l.MaskOn) SetMask(l, l.Mask, on, on ? "Turn Mask On" : "Turn Mask Off");
            return Ok(("layer_id", l.Id), ("on", on));
        };
        h["invert_layer_mask"] = a =>
        {
            var l = WithMask(a);
            ApplyOp(l.Mask!, PixelOp.Create("invert_colors", a) with { Label = "Invert Mask" });
            return Ok(("layer_id", l.Id));
        };
    }

    Layer WithMask(Args a) => Target(a) is { Mask: not null } l ? l : throw new CommandException("this layer has no mask");

    /// <summary>Chooses what the painting tools paint on: the active layer or its mask.</summary>
    public void WorkOnMask(bool on)
    {
        if (Doc is not { } d || d.MaskActive == on) return;
        d.MaskActive = on;
        Notify(Change.Layers);
        Flush();
    }

    /// <summary>A mask with a brightness (0 = hidden, 255 = shown) for every pixel.</summary>
    Layer NewMask(Func<int, byte> value)
    {
        var px = new Raster(D.Width, D.Height, clear: false);
        Par.Rows(px.Height, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                var row = px.Row(y);
                for (int x = 0; x < row.Length; x++) row[x] = 0xFF000000 | value(y * px.Width + x) * 0x010101u;
            }
        });
        return new Layer("Mask", px);
    }

    void SetMask(Layer l, Layer? mask, bool on, string label)
    {
        var d = D;
        var (was, wasOn) = (l.Mask, l.MaskOn);
        void Apply(Layer? m, bool o)
        {
            l.SetMask(m, o);
            Edited(Change.Layers | Change.Pixels, d.Bounds);
        }
        Apply(mask, on);
        History.Record(new HistoryEntry(label, () => Apply(was, wasOn), () => Apply(mask, on), ((was?.Pixels.ByteCount ?? 0) + (mask?.Pixels.ByteCount ?? 0)) / 2));
    }

    /// <summary>Takes the hidden parts out of the layer for good, and removes the mask. A mask that is off just goes.</summary>
    int MergeMask(Layer l, string label)
    {
        if (l.Mask is null) return 0;
        var shown = l.MaskOn ? l.Unhidden.Clone() : null;
        SetMask(l, null, true, label);
        if (shown is not null) Paint(l, label, (px, area) => px.WriteRegion(area, shown.CopyRegion(area)), clip: false);
        return 0;
    }

    /// <summary>What a mask has where it ends, so it can go on like that outside.</summary>
    static SKColor Outside(Raster mask)
    {
        long sum = 0, n = 0;
        void Add(int x, int y)
        {
            sum += mask.Pixel(x, y).G;
            n++;
        }
        for (int x = 0; x < mask.Width; x++) (_, _) = (Twice(x, 0), Twice(x, mask.Height - 1));
        for (int y = 0; y < mask.Height; y++) (_, _) = (Twice(0, y), Twice(mask.Width - 1, y));
        return sum > n * 127 ? SKColors.White : SKColors.Black;

        int Twice(int x, int y)
        {
            Add(x, y);
            return 0;
        }
    }

    /// <summary>Fills what a changed mask leaves empty (when the picture got bigger, or it moved).</summary>
    static Raster FillOutside(Raster changed, Raster before)
    {
        var c = Outside(before);
        changed.Draw(g => g.DrawColor(c, SKBlendMode.DstOver));
        return changed;
    }

    /// <summary>The mask goes along when its layer moves, turns or changes size.</summary>
    void MoveMask(Layer l, Placement how, IntRect box, string label)
    {
        if (l.Mask is not { } mask) return;
        var next = new Raster(D.Width, D.Height);
        if (how.OnlyMoved) CopyInto(mask.Pixels, next, (int)how.Dx, (int)how.Dy);
        else Placement.Paint(mask.Pixels, how.Matrix(box), next, next.Bounds(), Resample.Smooth);
        FillOutside(next, mask.Pixels);
        Paint(mask, label, (px, area) => px.WriteRegion(area, next.CopyRegion(area)), clip: false);
    }
}
