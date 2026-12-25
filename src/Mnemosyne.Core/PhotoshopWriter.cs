using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>
/// Writes Photoshop files (.psd) with layers, following Adobe's published description of the format.
/// What Photoshop has no match for is written as pixels, so the picture always looks the same there.
/// </summary>
public static class PhotoshopWriter
{
    /// <param name="Changed">What can't be edited any more in that file, in words for people. Empty when everything is in it.</param>
    public sealed record Result(byte[] File, IReadOnlyList<string> Changed);

    const string Maker = "Mnemosyne";

    /// <summary>A layer as it goes into the file.</summary>
    sealed class Part
    {
        public required string Name;
        public required Raster Pixels;
        public string Blend = "normal";
        public double Opacity = 1;
        public bool Visible = true, Clipped, MaskOn = true;
        public Raster? Mask;
    }

    /// <summary>This file came from here, not from Photoshop itself, where it may hold things only Photoshop knows.</summary>
    public static bool MadeHere(byte[] start) => PhotoshopFile.LooksLikePhotoshop(start) && start.AsSpan(0, Math.Min(start.Length, 400)).IndexOf(Encoding.BigEndianUnicode.GetBytes(Maker)) >= 0;

    public static Result Write(ImageDocument d)
    {
        var changed = new SortedSet<string>();
        var parts = Parts(d, changed);
        var records = new Out();
        var pictures = new Out();
        var made = new (byte[][] Channels, IntRect Box)[parts.Count];
        for (int i = 0; i < parts.Count; i++) made[i] = Channels(parts[i]);

        records.I16(-parts.Count); // less than 0: the finished picture says how see-through it is
        for (int i = 0; i < parts.Count; i++)
        {
            var (p, (channels, box)) = (parts[i], made[i]);
            records.Box(box).I16(channels.Length);
            for (int c = 0; c < channels.Length; c++) records.I16(c < 3 ? c : c == 3 ? -1 : -2).I32(channels[c].Length);
            var extra = new Out();
            if (p.Mask is { } m) extra.I32(20).Box(m.Bounds()).Bytes(255, (byte)(p.MaskOn ? 0 : 2), 0, 0);
            else extra.I32(0);
            extra.I32(0); // blending ranges: everything
            var plain = Encoding.ASCII.GetBytes(p.Name.Length > 31 ? p.Name[..31] : p.Name); // the old short name; the real one follows
            extra.Bytes((byte)plain.Length).Bytes(plain).Fill(4);
            var name = new Out().I32(p.Name.Length).Bytes(Encoding.BigEndianUnicode.GetBytes(p.Name)).Fill(4);
            extra.Text("8BIMluni").I32(name.Length).Bytes(name.Done);
            records.Text("8BIM").Text(Key(p.Blend)).Bytes((byte)Math.Round(Math.Clamp(p.Opacity, 0, 1) * 255), (byte)(p.Clipped ? 1 : 0), (byte)(p.Visible ? 8 : 10), 0).I32(extra.Length).Bytes(extra.Done);
            foreach (var channel in channels) pictures.Bytes(channel);
            made[i] = default;
        }
        long size = (long)records.Length + pictures.Length;
        if (size > ProjectFile.MaxProjectBytes) throw new CommandException($"this Photoshop file would be {size / 1048576} MB, and Mnemosyne can open files up to 500 MB. Merge some layers or make the image smaller, then save again");
        records.Bytes(pictures.Done).Fill(4);

        var version = new Out().I32(1).Bytes(1).Unicode(Maker).Unicode(Maker).I32(1);
        var resolution = new Out().I32(72 << 16).I16(1).I16(1).I32(72 << 16).I16(1).I16(1);
        var guides = new Out().I32(1).I32(576).I32(576).I32(d.Lines.Count);
        foreach (var l in d.Lines) guides.I32(l.At * 32).Bytes((byte)(l.Upright ? 0 : 1));
        var resources = new Out();
        foreach (var (id, block) in new[] { (1057, version), (1005, resolution), (1032, guides) }) resources.Text("8BIM").I16(id).I16(0).I32(block.Length).Bytes(block.Done).Fill(2);

        var file = new Out().Text("8BPS").I16(1).Bytes(new byte[6]).I16(4).I32(d.Height).I32(d.Width).I16(8).I16(3).I32(0);
        file.I32(resources.Length).Bytes(resources.Done);
        file.I32(records.Length + 8).I32(records.Length).Bytes(records.Done).I32(0);
        Finished(file, d.Composite());
        return new Result(file.Done, [.. changed]);
    }

    static string Key(string blend) => blend switch
    {
        "multiply" => "mul ", "screen" => "scrn", "overlay" => "over", "darken" => "dark", "lighten" => "lite", "color-dodge" => "div ", "color-burn" => "idiv", "hard-light" => "hLit", "soft-light" => "sLit",
        "difference" => "diff", "exclusion" => "smud", "hue" => "hue ", "saturation" => "sat ", "color" => "colr", "luminosity" => "lum ", _ => "norm",
    };

    // ---------- what goes in ----------

    static List<Part> Parts(ImageDocument d, SortedSet<string> changed)
    {
        var parts = new List<Part>();
        for (int i = 0; i < d.Layers.Count; i++)
        {
            var l = d.Layers[i];
            if (l.Adjustment is not null)
            {
                // The picture as it looks with this change, as a layer over what is below.
                changed.Add("adjustment layers");
                if (!l.Visible || l.Opacity <= 0) continue;
                var look = new Raster(d.Width, d.Height);
                Compositor.Draw(Compositor.Scene(d.Layers.Take(i + 1)), look, look.Bounds());
                if (!LayerEffects.Full(look, look.Bounds())) foreach (var p in parts) p.Visible = false; // they would shine through twice
                parts.Add(new Part { Name = l.Name, Pixels = look });
                continue;
            }
            int last = i;
            while (!l.Clipped && last + 1 < d.Layers.Count && d.Layers[last + 1].Clipped) last++;
            var group = d.Layers.GetRange(i, last - i + 1);
            if (group.Any(x => x.Text is not null)) changed.Add("words");
            if (group.Any(x => x.Effects is not null)) changed.Add("outlines and shadows");
            if (group.Any(x => x.Adjustment is not null)) changed.Add("adjustment layers");
            if (group.Count > 1 && (l.Effects is not null || group.Any(x => x.Adjustment is not null)))
            {
                // Photoshop would show the clipped layers on the shadow too, so these become one layer.
                changed.Add("clipped layers");
                var item = Compositor.Item(l.Bare) with { Dress = l.Effects is { } fx ? (fx, d.Width, d.Height) : null, Clipped = Compositor.Loose(group.Skip(1)) };
                var one = new Raster(d.Width, d.Height);
                Compositor.Draw([item with { Blend = SKBlendMode.SrcOver, Opacity = 1 }], one, one.Bounds());
                parts.Add(new Part { Name = l.Name, Pixels = one, Blend = l.BlendMode, Opacity = l.Opacity, Visible = l.Visible });
            }
            else
                foreach (var x in group)
                    parts.Add(new Part
                    {
                        Name = x.Name, Pixels = x.Effects is null ? x.Pixels : x.Shown, Mask = x.Effects is null ? x.Mask?.Pixels : null, MaskOn = x.MaskOn,
                        Blend = x.BlendMode, Opacity = x.Opacity, Visible = x.Visible, Clipped = x != l,
                    });
            i = last;
        }
        return parts;
    }

    // ---------- pixels ----------

    /// <summary>Red, green, blue, how see-through, and the mask if there is one, each packed.</summary>
    static (byte[][], IntRect) Channels(Part p)
    {
        var box = p.Pixels.Used();
        if (box.IsEmpty) box = new IntRect(0, 0, 1, 1); // a layer without any pixels would be left out
        var px = PixelBuffer.Read(p.Pixels, box);
        var channels = new byte[p.Mask is null ? 4 : 5][];
        Parallel.For(0, channels.Length, c =>
        {
            if (c == 4)
            {
                var m = p.Mask!;
                channels[c] = Pack(m.Width, m.Height, (y, row) =>
                {
                    var from = m.Data.AsSpan(y * m.Stride, m.Width * 4);
                    for (int x = 0; x < row.Length; x++) row[x] = (byte)((from[x * 4] * 29 + from[x * 4 + 1] * 150 + from[x * 4 + 2] * 77 + 128) >> 8);
                });
                return;
            }
            int at = c == 3 ? 3 : 2 - c;
            channels[c] = Pack(box.W, box.H, (y, row) =>
            {
                for (int x = 0, i = y * box.W * 4 + at; x < row.Length; x++, i += 4) row[x] = px.Data[i];
            });
        });
        return (channels, box);
    }

    /// <summary>The finished picture at the end of the file, for programs that don't know layers. See-through parts are mixed with white there.</summary>
    static void Finished(Out file, Raster look)
    {
        var channels = new byte[4][];
        Parallel.For(0, 4, c => channels[c] = Pack(look.Width, look.Height, (y, row) =>
        {
            int at = c == 3 ? 3 : 2 - c, i = y * look.Stride;
            for (int x = 0; x < row.Length; x++, i += 4) row[x] = c == 3 ? look.Data[i + 3] : (byte)Math.Min(255, look.Data[i + at] + 255 - look.Data[i + 3]);
        }));
        file.I16(1);
        foreach (var c in channels) file.Bytes(c.AsSpan(2, look.Height * 2)); // the lengths of all rows come first
        foreach (var c in channels) file.Bytes(c.AsSpan(2 + look.Height * 2));
    }

    delegate void FillRow(int y, Span<byte> row);

    /// <summary>One channel: the kind of packing, the length of every row, then the rows ("PackBits").</summary>
    static byte[] Pack(int w, int h, FillRow fill)
    {
        var data = new MemoryStream(2 + h * 2 + h * 16);
        data.SetLength(2 + h * 2);
        data.Position = data.Length;
        var lengths = new byte[2 + h * 2];
        lengths[1] = 1;
        var row = new byte[w];
        var packed = new byte[w + w / 128 + 2];
        for (int y = 0; y < h; y++)
        {
            fill(y, row);
            int n = PackRow(row, packed);
            BinaryPrimitives.WriteUInt16BigEndian(lengths.AsSpan(2 + y * 2), checked((ushort)n));
            data.Write(packed, 0, n);
        }
        data.Position = 0;
        data.Write(lengths);
        return data.ToArray();
    }

    static int PackRow(ReadOnlySpan<byte> row, Span<byte> to)
    {
        int i = 0, o = 0;
        while (i < row.Length)
        {
            int same = 1;
            while (same < 128 && i + same < row.Length && row[i + same] == row[i]) same++;
            if (same >= 3)
            {
                (to[o], to[o + 1]) = ((byte)(257 - same), row[i]);
                (i, o) = (i + same, o + 2);
                continue;
            }
            int from = i;
            while (i < row.Length && i - from < 128 && !(i + 2 < row.Length && row[i] == row[i + 1] && row[i] == row[i + 2])) i++;
            to[o++] = (byte)(i - from - 1);
            row[from..i].CopyTo(to[o..]);
            o += i - from;
        }
        return o;
    }

    /// <summary>Collects numbers and text the way Photoshop writes them: the biggest part first.</summary>
    sealed class Out
    {
        readonly MemoryStream to = new();
        public int Length => checked((int)to.Length);
        public byte[] Done => to.ToArray();

        public Out Bytes(params ReadOnlySpan<byte> b)
        {
            if (to.Length + b.Length > 2_000_000_000) throw new CommandException("this Photoshop file would be too big. Merge some layers or make the image smaller, then save again");
            to.Write(b);
            return this;
        }

        public Out I16(int v) => Bytes((byte)(v >> 8), (byte)v);
        public Out I32(int v) => Bytes((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        public Out Text(string s) => Bytes(Encoding.ASCII.GetBytes(s));
        public Out Unicode(string s) => I32(s.Length).Bytes(Encoding.BigEndianUnicode.GetBytes(s));
        public Out Box(IntRect r) => I32(r.Y).I32(r.X).I32(r.Bottom).I32(r.Right);

        /// <summary>Zeros until the length can be divided by this.</summary>
        public Out Fill(int by)
        {
            while (to.Length % by != 0) to.WriteByte(0);
            return this;
        }
    }
}
