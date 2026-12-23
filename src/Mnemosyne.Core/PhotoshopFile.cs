using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Mnemosyne.Core;

/// <summary>
/// Opens Photoshop files (.psd and the large .psb) with their layers, following Adobe's published description of the format.
/// Layers come over as pictures, with name, opacity, blend mode, mask and visibility. Things Mnemosyne has no match for,
/// such as adjustment layers and layer effects, are named in Missing.
/// </summary>
public static class PhotoshopFile
{
    /// <summary>Missing: what Mnemosyne has no match for. Flat: the layers were too many for the memory, so only the finished picture was opened.</summary>
    public sealed record Result(ImageDocument Document, IReadOnlyList<string> Missing, bool Shrunk, bool Flat)
    {
        /// <summary>The hidden top layer is the finished picture as Photoshop stored it.</summary>
        public bool HasOriginalLook => Document.Layers.Count > 1 && Document.Layers[^1] is { Name: OriginalLook, Visible: false };
    }

    public const string OriginalLook = "As in Photoshop";

    /// <summary>All layers together may take this much memory.</summary>
    public const long MaxLayerBytes = 3L * 1024 * 1024 * 1024;

    public static bool LooksLikePhotoshop(ReadOnlySpan<byte> file) => file.Length > 26 && file[..4].SequenceEqual("8BPS"u8);

    static CommandException Damaged => new("this Photoshop file is damaged and could not be read. Open another copy of it, or save it again in Photoshop.");

    /// <summary>Walks through the bytes; every step is checked, because the file can come from anywhere.</summary>
    ref struct Reader(ReadOnlySpan<byte> data)
    {
        readonly ReadOnlySpan<byte> data = data;
        public int At { get; private set; }
        public readonly int Left => data.Length - At;

        public ReadOnlySpan<byte> Take(long n)
        {
            if (n < 0 || n > Left) throw Damaged;
            var part = data.Slice(At, (int)n);
            At += (int)n;
            return part;
        }

        public void Skip(long n) => Take(n);
        public byte U8() => Take(1)[0];
        public int U16() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));
        public int I16() => BinaryPrimitives.ReadInt16BigEndian(Take(2));
        public int I32() => BinaryPrimitives.ReadInt32BigEndian(Take(4));
        public long U32() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));
        /// <summary>A length: 4 bytes, or 8 in a .psb file.</summary>
        public long Length(bool big) => big ? BinaryPrimitives.ReadInt64BigEndian(Take(8)) : U32();
        public string Key() => Encoding.Latin1.GetString(Take(4));
        public Reader Part(long n) => new(Take(n));

        /// <summary>Goes to the next block of extra information. Some programs fill up the end of a block with zeros, some don't.</summary>
        public bool NextBlock()
        {
            for (int fill = 0; fill < 4 && Left - fill >= 12; fill++)
            {
                var mark = data.Slice(At + fill, 4);
                if (!mark.SequenceEqual("8BIM"u8) && !mark.SequenceEqual("8B64"u8)) continue;
                At += fill + 4;
                return true;
            }
            return false;
        }
    }

    sealed class Header
    {
        public int Channels, Width, Height, Depth, Mode;
        public bool Big, SeeThrough; // SeeThrough: the finished picture has transparent parts
        public byte[] Palette = [];
        public int Colors => Mode switch { 1 or 8 or 2 or 0 => 1, 3 or 9 => 3, 4 => 4, _ => Math.Min(Channels, 3) };
    }

    sealed class Record
    {
        public IntRect Box, MaskBox;
        public List<(int Id, long Length)> Channels = [];
        public string Blend = "norm", Name = "Layer";
        public double Opacity = 1;
        public bool Hidden, Clipped, HasMask, MaskOff;
        public byte MaskOutside;
        public int Divider; // 0 = a layer, 1 and 2 = a group, 3 = the end of a group
        public readonly Dictionary<int, byte[]> Planes = [];
    }

    public static Result Read(byte[] file, string name)
    {
        try
        {
            return ReadAll(file, name);
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException or InvalidDataException or EndOfStreamException)
        {
            throw Damaged;
        }
    }

    static Result ReadAll(byte[] file, string name)
    {
        if (!LooksLikePhotoshop(file)) throw new CommandException("this isn't a Photoshop file");
        var r = new Reader(file);
        r.Skip(4);
        int version = r.U16();
        if (version is not (1 or 2)) throw new CommandException("this Photoshop file is of a kind Mnemosyne doesn't know");
        r.Skip(6);
        var h = new Header { Big = version == 2, Channels = r.U16(), Height = r.I32(), Width = r.I32(), Depth = r.U16(), Mode = r.U16() };
        if (h.Width < 1 || h.Height < 1 || h.Channels is < 1 or > 56) throw Damaged;
        if (h.Mode is not (0 or 1 or 2 or 3 or 4 or 8 or 9) || h.Depth is not (1 or 8 or 16 or 32)) throw new CommandException("this Photoshop file uses a color mode Mnemosyne can't read. In Photoshop, change it with Image > Mode > RGB Color and save it again");
        if ((long)h.Width * h.Height > 400_000_000) throw new CommandException("this picture is too large to open (more than 400 megapixels)");
        h.Palette = r.Take(r.U32()).ToArray();
        var resources = r.Part(r.U32()); // guides, thumbnails and the like
        bool finished = HasFinishedPicture(ref resources);

        var layers = new List<Record>();
        var missing = new SortedSet<string>();
        var section = r.Part(r.Length(h.Big));
        bool tooBig = ImageDocument.SizeProblem(h.Width, h.Height) is not null, flat = false;
        if (section.Left > 0)
        {
            var info = section.Part(section.Length(h.Big));
            if (info.Left > 0) layers = ReadLayers(ref info, h, missing, tooBig, ref flat);
            if (section.Left >= 4) section.Skip(section.U32()); // settings for all masks
            // Files with 16 or 32 bits per color keep their layers here instead.
            while (layers.Count == 0 && !flat && section.NextBlock())
            {
                string key = section.Key();
                long length = section.Length(h.Big && LongLength(key));
                var block = section.Part(Math.Min(length, section.Left));
                if (key is "Lr16" or "Lr32" or "Layr" && block.Left > 0) layers = ReadLayers(ref block, h, missing, tooBig, ref flat);
            }
        }

        var made = Build(layers, h, missing);
        if (made.Count == 0 || missing.Count > 0)
        {
            // Almost every file also has the finished picture in it.
            var whole = r.Left > 2 && (finished || made.Count == 0) ? Merged(ref r, h) : null;
            if (whole is null && made.Count == 0) throw new CommandException("this Photoshop file has no picture in it that Mnemosyne can read");
            if (made.Count == 0)
            {
                if (tooBig) whole = ImageFiles.FitLimits(whole!);
                return new Result(new ImageDocument(whole!.Width, whole.Height, name, [new Layer("Background", whole)], 0), [], tooBig, flat && !tooBig);
            }
            if (whole is not null && !whole.IsEmpty()) made.Add(new Layer(OriginalLook, whole) { Visible = false });
        }
        int active = made.FindLastIndex(l => l.Visible);
        return new Result(new ImageDocument(h.Width, h.Height, name, made, Math.Max(0, active)), [.. missing], false, false);
    }

    /// <summary>Photoshop can be told not to store the finished picture. Then there is only a white one, and a note that says so.</summary>
    static bool HasFinishedPicture(ref Reader r)
    {
        while (r.Left >= 12 && r.Key() == "8BIM")
        {
            int id = r.U16(), name = r.U8();
            r.Skip(name + (name + 1) % 2);
            long length = r.U32();
            var block = r.Part(length);
            if (length % 2 != 0 && r.Left > 0) r.Skip(1);
            if (id != 1057 || block.Left < 5) continue;
            block.Skip(4);
            return block.U8() != 0;
        }
        return true;
    }

    static bool LongLength(string key) => key is "LMsk" or "Lr16" or "Lr32" or "Layr" or "Mt16" or "Mt32" or "Mtrn" or "Alph" or "FMsk" or "lnk2" or "FEid" or "FXid" or "PxSD";

    // ---------- the layers ----------

    static List<Record> ReadLayers(ref Reader r, Header h, SortedSet<string> missing, bool onlyLook, ref bool flat)
    {
        int count = r.I16();
        h.SeeThrough = count < 0;
        flat = onlyLook;
        if (onlyLook) return [];
        var layers = new List<Record>();
        for (int i = 0; i < Math.Abs(count); i++) layers.Add(ReadRecord(ref r, h, missing));
        long pictures = layers.Sum(l => l.Divider != 0 ? 0L : l.HasMask || l.Clipped ? 3 : 1);
        flat = pictures * h.Width * h.Height * 4 > MaxLayerBytes;
        if (flat) return [];
        foreach (var l in layers)
            foreach (var (id, length) in l.Channels)
            {
                var data = r.Part(length);
                var box = id == -2 ? l.MaskBox : l.Box;
                if (data.Left < 2 || box.IsEmpty || id < -2 || id >= h.Colors) continue;
                if (box.W > 300_000 || box.H > 300_000 || box.Area > 400_000_000) throw Damaged;
                int how = data.U16();
                l.Planes[id] = Decode(ref data, how, box.W, box.H, h.Depth, h.Big, light: id >= 0);
            }
        return layers;
    }

    static Record ReadRecord(ref Reader r, Header h, SortedSet<string> missing)
    {
        var l = new Record { Box = ReadBox(ref r) };
        int channels = r.U16();
        for (int c = 0; c < channels; c++) l.Channels.Add((r.I16(), r.Length(h.Big)));
        if (r.Key() != "8BIM") throw Damaged;
        l.Blend = r.Key();
        l.Opacity = r.U8() / 255.0;
        l.Clipped = r.U8() != 0;
        l.Hidden = (r.U8() & 2) != 0;
        r.Skip(1);
        var extra = r.Part(r.U32());

        var mask = extra.Part(extra.U32());
        if (mask.Left >= 18)
        {
            (l.HasMask, l.MaskBox, l.MaskOutside) = (true, ReadBox(ref mask), mask.U8());
            int flags = mask.U8();
            l.MaskOff = (flags & 2) != 0;
            if ((flags & 1) != 0) l.MaskBox = l.MaskBox with { X = l.MaskBox.X + l.Box.X, Y = l.MaskBox.Y + l.Box.Y };
        }
        extra.Skip(extra.U32()); // blending ranges
        int length = extra.U8();
        l.Name = Encoding.Latin1.GetString(extra.Take(length));
        extra.Skip(Math.Min(extra.Left, (4 - (length + 1) % 4) % 4));

        while (extra.NextBlock())
        {
            string key = extra.Key();
            var block = extra.Part(extra.Length(h.Big && LongLength(key)));
            switch (key)
            {
                case "luni" when block.Left >= 4:
                    long letters = block.U32();
                    l.Name = Encoding.BigEndianUnicode.GetString(block.Take(Math.Min(letters * 2, block.Left / 2 * 2))).TrimEnd('\0');
                    break;
                case "lsct" or "lsdk" when block.Left >= 4: l.Divider = (int)block.U32(); break;
                case "iOpa" when block.Left >= 1: l.Opacity *= block.U8() / 255.0; break;
                case "lfx2" or "lrFX" or "lmfx": missing.Add("layer effects"); break;
                case "vmsk" or "vsms": missing.Add("vector masks"); break;
                case "SoCo" or "GdFl" or "PtFl": missing.Add("fill layers"); break;
                case "levl" or "curv" or "brit" or "blnc" or "hue " or "hue2" or "selc" or "thrs" or "nvrt" or "post" or "mixr" or "grdm" or "expA" or "vibA" or "blwh" or "phfl" or "clrL": missing.Add("adjustment layers"); break;
            }
        }
        return l;
    }

    static IntRect ReadBox(ref Reader r)
    {
        int top = r.I32(), left = r.I32(), bottom = r.I32(), right = r.I32();
        if (Math.Abs((long)top) > 1_000_000 || Math.Abs((long)left) > 1_000_000 || Math.Abs((long)bottom) > 1_000_000 || Math.Abs((long)right) > 1_000_000) throw Damaged;
        return IntRect.FromEdges(left, top, right, bottom);
    }

    /// <summary>Turns what the file says into Mnemosyne's layers, from the bottom up.</summary>
    static List<Layer> Build(List<Record> records, Header h, SortedSet<string> missing)
    {
        // Groups: from the top down, a group comes before what is in it.
        var hidden = new Stack<(bool Hidden, double Opacity)>();
        var shown = new (bool Hidden, double Opacity)[records.Count];
        for (int i = records.Count - 1; i >= 0; i--)
        {
            var l = records[i];
            var around = hidden.Count > 0 ? hidden.Peek() : (Hidden: false, Opacity: 1.0);
            if (l.Divider is 1 or 2)
            {
                hidden.Push((around.Hidden || l.Hidden, around.Opacity * l.Opacity));
                if (l.HasMask) missing.Add("masks on groups");
                if (l.Blend is not ("pass" or "norm")) missing.Add("blend modes on groups");
            }
            else if (l.Divider == 3 && hidden.Count > 0) hidden.Pop();
            shown[i] = around;
        }

        var made = new List<Layer>();
        Layer? under = null; // what a clipped layer is cut to
        for (int i = 0; i < records.Count; i++)
        {
            var l = records[i];
            if (l.Divider != 0 || !l.Planes.Keys.Any(k => k >= 0)) continue;
            var px = new Raster(h.Width, h.Height);
            Enumerable.Range(0, h.Colors).ToList().ForEach(c => l.Planes.TryAdd(c, new byte[l.Box.Area]));
            Mix(px, l.Box, [.. Enumerable.Range(0, h.Colors).Select(c => l.Planes[c])], l.Planes.GetValueOrDefault(-1), h);
            string name = new([.. l.Name.Where(c => !char.IsControl(c))]);
            var layer = new Layer(name.Length == 0 ? $"Layer {made.Count + 1}" : name.Length > 80 ? name[..80] : name, px)
            {
                Visible = !l.Hidden && !shown[i].Hidden, Opacity = Math.Clamp(l.Opacity * shown[i].Opacity, 0, 1), BlendMode = Blend(l.Blend, missing),
            };
            var mask = l.HasMask ? Mask(l, h) : null;
            if (!l.Clipped) under = layer;
            else if (under is not null)
            {
                mask = Within(under, mask, l.MaskOff);
                layer.Visible &= under.Visible;
                layer.Opacity *= under.Opacity;
            }
            if (mask is not null) layer.SetMask(new Layer("Mask", mask), l.Clipped || !l.MaskOff);
            made.Add(layer);
            l.Planes.Clear(); // big files would fill the memory twice
        }
        return made;
    }

    static string Blend(string key, SortedSet<string> missing)
    {
        if (Known(key) is { } id) return id;
        if (Known(new([.. key.Reverse()])) is { } turned) return turned; // ImageMagick writes them backwards on Windows
        missing.Add("some blend modes");
        // The closest one there is.
        return key switch { "lbrn" or "dkCl" or "fdiv" => "multiply", "lddg" or "lgCl" => "screen", "vLit" or "lLit" or "pLit" or "hMix" => "hard-light", "fsub" => "difference", _ => "normal" };

        static string? Known(string key) => key switch
        {
            "norm" or "pass" => "normal", "mul " => "multiply", "scrn" => "screen", "over" => "overlay", "dark" => "darken", "lite" => "lighten", "div " => "color-dodge", "idiv" => "color-burn",
            "hLit" => "hard-light", "sLit" => "soft-light", "diff" => "difference", "smud" => "exclusion", "hue " => "hue", "sat " => "saturation", "colr" => "color", "lum " => "luminosity", _ => null,
        };
    }

    static Raster Mask(Record l, Header h)
    {
        var mask = new Raster(h.Width, h.Height, clear: false);
        uint outside = Gray(l.MaskOutside);
        l.Planes.TryGetValue(-2, out var plane);
        Par.Rows(h.Height, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                var row = mask.Row(y);
                row.Fill(outside);
                if (plane is null || y < l.MaskBox.Y || y >= l.MaskBox.Bottom) continue;
                for (int x = Math.Max(0, l.MaskBox.X); x < Math.Min(h.Width, l.MaskBox.Right); x++)
                {
                    row[x] = Gray(plane[(y - l.MaskBox.Y) * l.MaskBox.W + x - l.MaskBox.X]);
                }
            }
        });
        return mask;
    }

    static uint Gray(byte v) => 0xFF000000 | v * 0x010101u;

    /// <summary>A clipped layer only shows where the layer below it is.</summary>
    static Raster Within(Layer under, Raster? own, bool ownOff)
    {
        var shape = under.Shown;
        var mask = new Raster(shape.Width, shape.Height, clear: false);
        Par.Rows(mask.Height, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                var row = mask.Row(y);
                var from = shape.Row(y);
                for (int x = 0; x < row.Length; x++)
                {
                    uint v = from[x] >> 24;
                    if (own is not null && !ownOff) v = (v * (own.Row(y)[x] & 255) + 127) / 255;
                    row[x] = Gray((byte)v);
                }
            }
        });
        return mask;
    }

    // ---------- the pixels ----------

    static Raster? Merged(ref Reader r, Header h)
    {
        int how = r.U16();
        bool alpha = h.SeeThrough && h.Channels > h.Colors;
        int channels = h.Colors + (alpha ? 1 : 0);
        if (h.Channels < channels) return null;
        var planes = new List<byte[]>();
        if (how == 1)
        {
            // The lengths of all rows of all channels come first.
            var lengths = r.Part((long)h.Channels * h.Height * (h.Big ? 4 : 2));
            for (int c = 0; c < channels; c++)
            {
                var rows = new int[h.Height];
                for (int y = 0; y < h.Height; y++) rows[y] = h.Big ? lengths.I32() : lengths.U16();
                planes.Add(To8(Unpack(ref r, rows, RowBytes(h.Width, h.Depth)), h.Width, h.Height, h.Depth, light: c < h.Colors));
            }
        }
        else if (how == 0)
            for (int c = 0; c < channels; c++) planes.Add(To8(r.Take((long)RowBytes(h.Width, h.Depth) * h.Height).ToArray(), h.Width, h.Height, h.Depth, light: c < h.Colors));
        else return null;
        var px = new Raster(h.Width, h.Height);
        Mix(px, px.Bounds(), [.. planes.Take(h.Colors)], alpha ? planes[^1] : null, h, onWhite: alpha);
        return px;
    }

    static int RowBytes(int w, int depth) => depth == 1 ? (w + 7) / 8 : checked(w * (depth / 8));

    static byte[] Decode(ref Reader r, int how, int w, int h, int depth, bool big, bool light)
    {
        int row = RowBytes(w, depth);
        int all = checked(row * h);
        switch (how)
        {
            case 0: return To8(r.Take(all).ToArray(), w, h, depth, light);
            case 1:
                var rows = new int[h];
                for (int y = 0; y < h; y++) rows[y] = big ? r.I32() : r.U16();
                return To8(Unpack(ref r, rows, row), w, h, depth, light);
            case 2 or 3:
                var data = new byte[all];
                using (var zip = new ZLibStream(new MemoryStream(r.Take(r.Left).ToArray()), CompressionMode.Decompress)) zip.ReadExactly(data);
                if (how == 3) Undo(data, w, h, depth);
                return To8(data, w, h, depth, light);
            default: throw Damaged;
        }
    }

    /// <summary>"PackBits": a count and that many bytes, or a count and one byte to repeat.</summary>
    static byte[] Unpack(ref Reader r, int[] rows, int width)
    {
        var result = new byte[checked(rows.Length * width)];
        for (int y = 0; y < rows.Length; y++)
        {
            var from = r.Take(rows[y]);
            var to = result.AsSpan(y * width, width);
            int i = 0, o = 0;
            while (i < from.Length && o < width)
            {
                int n = (sbyte)from[i++];
                if (n == -128) continue;
                if (n >= 0)
                {
                    n = Math.Min(n + 1, width - o);
                    if (i + n > from.Length) throw Damaged;
                    from.Slice(i, n).CopyTo(to[o..]);
                    (i, o) = (i + n, o + n);
                }
                else
                {
                    if (i >= from.Length) throw Damaged;
                    n = Math.Min(1 - n, width - o);
                    to.Slice(o, n).Fill(from[i++]);
                    o += n;
                }
            }
        }
        return result;
    }

    /// <summary>With "prediction" every value is stored as the difference from the one before it.</summary>
    static void Undo(byte[] data, int w, int h, int depth)
    {
        int row = RowBytes(w, depth);
        for (int y = 0; y < h; y++)
        {
            var line = data.AsSpan(y * row, row);
            if (depth == 8)
                for (int x = 1; x < w; x++) line[x] += line[x - 1];
            else if (depth == 16)
                for (int x = 1; x < w; x++) BinaryPrimitives.WriteUInt16BigEndian(line[(x * 2)..], (ushort)(BinaryPrimitives.ReadUInt16BigEndian(line[(x * 2)..]) + BinaryPrimitives.ReadUInt16BigEndian(line[(x * 2 - 2)..])));
            else if (depth == 32)
            {
                // The four bytes of the numbers are kept apart: first all first bytes, then all second bytes...
                for (int x = 1; x < row; x++) line[x] += line[x - 1];
                var apart = line.ToArray();
                for (int x = 0; x < w; x++)
                    for (int b = 0; b < 4; b++) line[x * 4 + b] = apart[b * w + x];
            }
        }
    }

    /// <summary>Makes every value one byte. light: it is a color, not how see-through something is.</summary>
    static byte[] To8(byte[] data, int w, int h, int depth, bool light)
    {
        if (depth == 8) return data;
        var result = new byte[checked(w * h)];
        int row = RowBytes(w, depth);
        Par.Rows(h, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
                for (int x = 0; x < w; x++)
                    result[y * w + x] = depth switch
                    {
                        1 => (data[y * row + x / 8] >> (7 - x % 8) & 1) != 0 ? (byte)0 : (byte)255, // black and white pictures: 1 is black
                        16 => (byte)((BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(y * row + x * 2)) + 128) / 257),
                        _ when light => FromLight(BinaryPrimitives.ReadSingleBigEndian(data.AsSpan(y * row + x * 4))),
                        _ => (byte)(Math.Clamp(BinaryPrimitives.ReadSingleBigEndian(data.AsSpan(y * row + x * 4)), 0, 1) * 255 + 0.5f),
                    };
        });
        return result;
    }

    /// <summary>32-bit files count light itself; screens want the usual curve.</summary>
    static byte FromLight(float v) => (byte)(255 * (v <= 0 || float.IsNaN(v) ? 0 : v >= 1 ? 1 : v <= 0.0031308f ? 12.92f * v : 1.055f * MathF.Pow(v, 1 / 2.4f) - 0.055f) + 0.5f);

    /// <summary>Puts separate color channels together, at the place of the layer. onWhite: see-through parts were already mixed with white, which is taken out again.</summary>
    static void Mix(Raster to, IntRect box, byte[][] planes, byte[]? alpha, Header h, bool onWhite = false)
    {
        var r = box.Intersect(to.Bounds());
        Par.Rows(r.H, (y0, y1) =>
        {
            for (int y = r.Y + y0; y < r.Y + y1; y++)
            {
                var row = to.Data.AsSpan(y * to.Stride, to.Stride);
                for (int x = r.X; x < r.Right; x++)
                {
                    int i = (y - box.Y) * box.W + x - box.X, o = x * 4;
                    int a = alpha is null ? 255 : alpha[i];
                    if (a == 0) continue;
                    var (red, green, blue) = Color(planes, i, h);
                    if (onWhite)
                    {
                        row[o] = (byte)Math.Clamp(blue - 255 + a, 0, a);
                        row[o + 1] = (byte)Math.Clamp(green - 255 + a, 0, a);
                        row[o + 2] = (byte)Math.Clamp(red - 255 + a, 0, a);
                        row[o + 3] = (byte)a;
                        continue;
                    }
                    row[o] = (byte)((blue * a + 127) / 255);
                    row[o + 1] = (byte)((green * a + 127) / 255);
                    row[o + 2] = (byte)((red * a + 127) / 255);
                    row[o + 3] = (byte)a;
                }
            }
        });
    }

    static (int R, int G, int B) Color(byte[][] p, int i, Header h)
    {
        switch (h.Mode)
        {
            case 3: return (p[0][i], p[1][i], p[2][i]);
            case 2 when h.Palette.Length >= 768: return (h.Palette[p[0][i]], h.Palette[256 + p[0][i]], h.Palette[512 + p[0][i]]);
            case 4: // ink: 255 is none, 0 is all
                int k = p[3][i];
                return (p[0][i] * k / 255, p[1][i] * k / 255, p[2][i] * k / 255);
            case 9: return FromLab(p[0][i] / 2.55, p[1][i] - 128, p[2][i] - 128);
            default: return (p[0][i], p[0][i], p[0][i]);
        }
    }

    static (int, int, int) FromLab(double l, double a, double b)
    {
        double y = (l + 16) / 116, x = y + a / 500, z = y - b / 200;
        static double Back(double t) => t > 6.0 / 29 ? t * t * t : (t - 16.0 / 116) * 3 * (6.0 / 29) * (6.0 / 29);
        (x, y, z) = (0.9642 * Back(x), Back(y), 0.8249 * Back(z)); // seen in the light of D50, as in Photoshop
        return (FromLight((float)(3.1339 * x - 1.6169 * y - 0.4906 * z)), FromLight((float)(-0.9788 * x + 1.9161 * y + 0.0335 * z)), FromLight((float)(0.0719 * x - 0.2290 * y + 1.4052 * z)));
    }
}
