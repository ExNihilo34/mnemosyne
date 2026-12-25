using System.Buffers.Binary;
using System.Text;
using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>
/// Opening Photoshop files. The files in Fixtures/photoshop were written by ImageMagick, so someone else's idea of the format is checked too;
/// the rest is written here, byte by byte after Adobe's description, for what ImageMagick can't write.
/// </summary>
public class PhotoshopTests
{
    static PhotoshopFile.Result Sample(string name) => PhotoshopFile.Read(File.ReadAllBytes(Support.Fixture($"photoshop/{name}")), name);

    static void Near((int R, int G, int B, int A) want, (int R, int G, int B, int A) got, int by = 1) =>
        Assert.True(Math.Abs(want.R - got.R) <= by && Math.Abs(want.G - got.G) <= by && Math.Abs(want.B - got.B) <= by && Math.Abs(want.A - got.A) <= by, $"should be {want} but is {got}");

    [Theory]
    [InlineData("layers-8bit.psd")]
    [InlineData("layers-16bit.psd")]
    [InlineData("layers-zip.psd")]
    [InlineData("layers-large.psb")]
    public void Reads_files_made_by_ImageMagick(string name)
    {
        var d = Sample(name).Document;
        Assert.Equal((64, 48), (d.Width, d.Height));
        Assert.Equal(["Sky", "Red box", "Half green"], d.Layers.Select(l => l.Name));
        Near((0x33, 0x66, 0x99, 255), d.Layers[0].Pixels.Pixel(63, 47));
        Near((255, 0, 0, 255), d.Layers[1].Pixels.Pixel(5, 7));
        Near((255, 0, 0, 255), d.Layers[1].Pixels.Pixel(24, 16));
        Assert.Equal(0, d.Layers[1].Pixels.Pixel(25, 16).A);
        Assert.Equal(0, d.Layers[1].Pixels.Pixel(4, 7).A);
        Near((0, 255, 0, 128), d.Layers[2].Pixels.Pixel(40, 20));
        Assert.Null(d.Path);
        Assert.False(d.Dirty);
    }

    [Fact]
    public void Reads_gray_and_print_colors()
    {
        var gray = Sample("layers-gray.psd").Document;
        var (r, g, b, a) = gray.Layers[0].Pixels.Pixel(1, 1);
        Assert.True(r == g && g == b && a == 255 && r is > 70 and < 130, $"{r} {g} {b} {a}");
        var ink = Sample("layers-cmyk.psd").Document;
        Near((0x33, 0x66, 0x99, 255), ink.Layers[0].Pixels.Pixel(1, 1), by: 3);
        Near((255, 0, 0, 255), ink.Layers[1].Pixels.Pixel(6, 8), by: 3);
    }

    // ---------- files written here ----------

    sealed class Bytes
    {
        readonly List<byte> all = [];
        public Bytes Add(params byte[] b) { all.AddRange(b); return this; }
        public Bytes Text(string s) => Add(Encoding.Latin1.GetBytes(s));
        public Bytes N2(int v) { var b = new byte[2]; BinaryPrimitives.WriteInt16BigEndian(b, (short)v); return Add(b); }
        public Bytes N4(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, v); return Add(b); }
        public Bytes Sized(Bytes inner) => N4(inner.all.Count).Add([.. inner.all]);
        public Bytes Block(string key, Bytes inner) => Text("8BIM").Text(key).Sized(inner);
        public byte[] Done => [.. all];
    }

    sealed record L(string Name, (int X, int Y, int W, int H) Box, byte[] Color)
    {
        public string Blend = "norm";
        public byte Opacity = 255, Flags;
        public bool Clipped;
        public int Divider;
        public (int X, int Y, int W, int H, byte Outside, byte Flags, byte Value)? Mask;
        public string[] Extras = [];
    }

    /// <summary>A Photoshop file with these layers (bottom first), 40 x 30, every layer in one color.</summary>
    static byte[] Make(L[] layers, int mode = 3, int depth = 8, bool finished = true, byte[]? merged = null, int count = 1)
    {
        int colors = mode == 4 ? 4 : mode == 1 ? 1 : 3;
        byte[] Value(byte v) => depth switch { 8 => [v], 16 => [v, v], _ => BitConverter.GetBytes(v / 255f).Reverse().ToArray() };
        byte[] Plane(int w, int h, byte v) => [.. Enumerable.Repeat(Value(v), w * h).SelectMany(x => x)];
        var info = new Bytes();
        if (layers.Length > 0)
        {
            info.N2(layers.Length * count);
            var pixels = new Bytes();
            foreach (var l in layers)
            {
                info.N4(l.Box.Y).N4(l.Box.X).N4(l.Box.Y + l.Box.H).N4(l.Box.X + l.Box.W);
                var channels = new List<(int Id, byte[] Data)> { (-1, Plane(l.Box.W, l.Box.H, l.Color[^1])) };
                for (int c = 0; c < colors; c++) channels.Add((c, Plane(l.Box.W, l.Box.H, l.Color[c])));
                if (l.Mask is { } m) channels.Add((-2, Plane(m.W, m.H, m.Value)));
                info.N2(channels.Count);
                foreach (var (id, data) in channels)
                {
                    info.N2(id).N4(data.Length + 2);
                    pixels.N2(0).Add(data);
                }
                var extra = new Bytes();
                if (l.Mask is { } k) extra.Sized(new Bytes().N4(k.Y).N4(k.X).N4(k.Y + k.H).N4(k.X + k.W).Add(k.Outside, k.Flags, 0, 0));
                else extra.N4(0);
                extra.N4(0).Add((byte)Math.Min(3, l.Name.Length)).Text(l.Name.PadRight(3)[..3]);
                extra.Block("luni", new Bytes().N4(l.Name.Length).Add(Encoding.BigEndianUnicode.GetBytes(l.Name)));
                if (l.Divider > 0) extra.Block("lsct", new Bytes().N4(l.Divider));
                foreach (string key in l.Extras) extra.Block(key, new Bytes().N4(0));
                info.Text("8BIM").Text(l.Blend).Add(l.Opacity, l.Clipped ? (byte)1 : (byte)0, l.Flags, 0).Sized(extra);
            }
            info.Add(pixels.Done);
        }
        var section = depth == 8 ? new Bytes().Sized(info).N4(0) : new Bytes().N4(0).N4(0).Block(depth == 16 ? "Lr16" : "Lr32", info);
        if (layers.Length == 0) section = new Bytes();
        var version = new Bytes().Text("8BIM").N2(1057).N2(0).Sized(new Bytes().N4(1).Add(finished ? (byte)1 : (byte)0, 0));
        merged ??= [10, 20, 30, 40];
        var file = new Bytes().Text("8BPS").N2(1).Add(new byte[6]).N2(count < 0 ? colors + 1 : colors).N4(30).N4(40).N2(depth).N2(mode).N4(0).Sized(version).Sized(section).N2(0);
        for (int c = 0; c < (count < 0 ? colors + 1 : colors); c++) file.Add(Plane(40, 30, merged[c]));
        return file.Done;
    }

    static readonly L Red = new("Red", (0, 0, 40, 30), [255, 0, 0, 255]);

    static ImageDocument Read(params L[] layers) => PhotoshopFile.Read(Make(layers), "x.psd").Document;

    [Fact]
    public void Takes_over_name_opacity_blend_mode_and_visibility()
    {
        var d = Read(Red, new L("Schöne Grüße 你好", (10, 5, 20, 10), [0, 0, 255, 128]) { Blend = "mul ", Opacity = 128 }, new L("Hidden", (-5, -5, 10, 10), [0, 255, 0, 255]) { Flags = 2 });
        Assert.Equal(("Schöne Grüße 你好", "multiply", true), (d.Layers[1].Name, d.Layers[1].BlendMode, d.Layers[1].Visible));
        Assert.Equal(128 / 255.0, d.Layers[1].Opacity, 3);
        Near((0, 0, 255, 128), d.Layers[1].Pixels.Pixel(10, 5));
        Assert.Equal(0, d.Layers[1].Pixels.Pixel(9, 5).A);
        Assert.False(d.Layers[2].Visible);
        Near((0, 255, 0, 255), d.Layers[2].Pixels.Pixel(4, 4)); // the part that sticks out is cut off
        Assert.Equal(0, d.Layers[2].Pixels.Pixel(5, 5).A);
        Assert.Equal(d.Layers[1].Id, d.ActiveLayerId);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public void Reads_more_bits_per_color(int depth)
    {
        var d = PhotoshopFile.Read(Make([Red, new L("Half", (0, 0, 10, 10), [0, 0, 255, 128])], depth: depth), "x.psd").Document;
        Assert.Equal(["Red", "Half"], d.Layers.Select(l => l.Name));
        Near((255, 0, 0, 255), d.Layers[0].Pixels.Pixel(3, 3));
        Near((0, 0, 255, 128), d.Layers[1].Pixels.Pixel(3, 3)); // how see-through it is must not get the curve for light
    }

    [Fact]
    public void Masks_hide_the_same_parts()
    {
        var d = Read(Red with { Mask = (10, 10, 10, 10, 0, 0, 255) }, Red with { Name = "Off", Mask = (10, 10, 10, 10, 0, 2, 255) }, new L("Relative", (5, 5, 20, 20), [0, 0, 255, 255]) { Mask = (2, 2, 4, 4, 255, 1, 0) });
        Assert.Equal((0, 255, 0), (d.Layers[0].Shown.Pixel(9, 10).A, d.Layers[0].Shown.Pixel(10, 10).A, d.Layers[0].Shown.Pixel(20, 10).A));
        Assert.False(d.Layers[1].MaskOn);
        Assert.Equal(255, d.Layers[1].Shown.Pixel(0, 0).A);
        Assert.Equal((255, 0, 255), (d.Layers[2].Shown.Pixel(6, 6).A, d.Layers[2].Shown.Pixel(7, 7).A, d.Layers[2].Shown.Pixel(11, 11).A));
    }

    [Fact]
    public void Groups_hide_and_fade_what_is_in_them()
    {
        L End(string n) => new(n, (0, 0, 0, 0), [0, 0, 0, 0]) { Divider = 3 };
        L Group(string n, byte opacity = 255, byte flags = 0) => new(n, (0, 0, 0, 0), [0, 0, 0, 0]) { Divider = 1, Opacity = opacity, Flags = flags, Blend = "pass" };
        var d = Read(Red, End("e1"), Red with { Name = "In hidden" }, End("e2"), Red with { Name = "Deeper" }, Group("Inner"), Group("Hidden group", flags: 2), End("e3"), Red with { Name = "Faded", Opacity = 128 }, Group("Half", 128), Red with { Name = "Top" });
        Assert.Equal(["Red", "In hidden", "Deeper", "Faded", "Top"], d.Layers.Select(l => l.Name));
        Assert.Equal([true, false, false, true, true], d.Layers.Select(l => l.Visible));
        Assert.Equal(0.252, d.Layers[3].Opacity, 2);
        Assert.Equal(1, d.Layers[4].Opacity);
    }

    [Fact]
    public void Clipped_layers_only_show_on_the_layer_below()
    {
        var d = Read(new L("Shape", (10, 10, 10, 10), [0, 0, 255, 255]), Red with { Name = "Clipped", Clipped = true }, Red with { Name = "Clipped too", Clipped = true, Mask = (0, 0, 15, 30, 0, 0, 255) });
        Assert.Equal((false, true, true), (d.Layers[0].Clipped, d.Layers[1].Clipped, d.Layers[2].Clipped));
        var all = d.Composite();
        Assert.Equal((0, 255, 255, 0), (all.Pixel(9, 15).A, all.Pixel(10, 15).A, all.Pixel(19, 15).A, all.Pixel(20, 15).A));
        Near((255, 0, 0, 255), all.Pixel(15, 15));
        d.Layers[1].Visible = false;
        all = d.Composite(); // now only the masked one covers the blue shape
        Near((255, 0, 0, 255), all.Pixel(14, 15));
        Near((0, 0, 255, 255), all.Pixel(15, 15));
        Assert.Equal(255, d.Layers[1].Pixels.Pixel(0, 0).A); // nothing is lost, only hidden
    }

    [Fact]
    public void Says_what_it_has_no_match_for_and_keeps_the_original_look()
    {
        var adjust = new L("Curves 1", (0, 0, 0, 0), [0, 0, 0, 0]) { Extras = ["curv"] };
        var r = PhotoshopFile.Read(Make([Red with { Extras = ["lfx2"] }, adjust]), "x.psd");
        Assert.Equal(["adjustment layers", "layer effects"], r.Missing);
        Assert.True(r.HasOriginalLook);
        Near((10, 20, 30, 255), r.Document.Layers[^1].Pixels.Pixel(5, 5));
        Assert.Equal("Red", r.Document.ActiveLayer.Name);
        // Photoshop didn't store the finished picture, only a stand-in: that must not be shown as the original look.
        Assert.False(PhotoshopFile.Read(Make([Red with { Extras = ["lfx2"] }, adjust], finished: false), "x.psd").HasOriginalLook);
        Assert.Empty(PhotoshopFile.Read(Make([Red]), "x.psd").Missing);
    }

    [Fact]
    public void Files_without_layers_open_as_one_picture()
    {
        var d = PhotoshopFile.Read(Make([], merged: [200, 100, 50, 0]), "flat.psd").Document;
        Near((200, 100, 50, 255), Assert.Single(d.Layers).Pixels.Pixel(39, 29));
        var lab = PhotoshopFile.Read(Make([], mode: 9, merged: [138, 209, 195]), "lab.psd").Document; // L 54, a 81, b 67 is red
        Near((255, 0, 0, 255), lab.Layers[0].Pixels.Pixel(1, 1), by: 12);
    }

    [Fact]
    public void Damaged_and_strange_files_give_a_clear_message()
    {
        string Error(byte[] b) => Assert.Throws<CommandException>(() => PhotoshopFile.Read(b, "x.psd")).Message;
        Assert.Contains("isn't a Photoshop file", Error([1, 2, 3]));
        var good = Make([Red, Red with { Mask = (10, 10, 10, 10, 0, 0, 255) }]);
        Assert.Contains("damaged", Error(good[..200]));
        var strange = (byte[])good.Clone();
        strange[25] = 7; // a color mode for special inks
        Assert.Contains("RGB Color", Error(strange));
        strange = (byte[])good.Clone();
        strange[14] = 0x7F; // two thousand million rows
        Assert.Contains("too large", Error(strange));
    }

    [Fact]
    public void No_damage_can_crash_it()
    {
        var samples = new List<byte[]> { Make([Red, Red with { Mask = (10, 10, 10, 10, 0, 0, 255), Clipped = true }], count: -1) };
        samples.AddRange(Directory.GetFiles(Support.Fixture("photoshop")).Select(File.ReadAllBytes));
        var random = new Random(7);
        int opened = 0, refused = 0;
        foreach (var good in samples)
            for (int i = 0; i < 400; i++)
            {
                var bad = (byte[])good.Clone();
                if (i % 4 == 0) bad = bad[..random.Next(bad.Length)];
                else for (int n = 0; n <= i % 4; n++) bad[random.Next(26, Math.Min(bad.Length, 1200))] = (byte)random.Next(256);
                try
                {
                    PhotoshopFile.Read(bad, "x.psd").Document.Composite();
                    opened++;
                }
                catch (CommandException)
                {
                    refused++;
                }
            }
        Assert.True(opened > 0 && refused > 0, $"{opened} opened, {refused} refused");
    }

    [Fact]
    public void What_was_opened_can_be_saved_as_a_project_and_looks_the_same()
    {
        var d = Read(Red, new L("Shape", (10, 10, 10, 10), [0, 0, 255, 255]) { Opacity = 200 }, Red with { Name = "Clipped", Clipped = true, Blend = "scrn" });
        var again = ProjectFile.Read(ProjectFile.Write(d), "x.mnem");
        Assert.True(Support.Compare(d.Composite(), again.Composite()).Max <= 1);
        Assert.Equal(d.Layers.Select(l => l.Name), again.Layers.Select(l => l.Name));
    }
}
