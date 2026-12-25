using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>The Healing Brush: things painted over disappear, and nobody can see where they were.</summary>
public class HealingTests
{
    /// <summary>Puts a red blob on a picture, heals it, and tells how far the result is from the picture without the blob.</summary>
    static (double Mean, int Max) Heal(Editor ed, int x, int y, int size)
    {
        var clean = ed.Doc!.ActiveLayer.Pixels.Clone();
        ed.Run("draw_ellipse", $$"""{"center_x":{{x}},"center_y":{{y}},"radius_x":{{size}},"radius_y":{{size / 2}},"fill":"red"}""");
        ed.Run("heal_area", $$"""{"points":[[{{x - size + 2}},{{y}}],[{{x + size - 2}},{{y}}]],"size":{{size + 8}}}""");
        double sum = 0;
        int max = 0, n = 0;
        for (int v = y - size / 2; v < y + size / 2; v++)
            for (int u = x - size; u < x + size; u++)
            {
                var (a, b) = (clean.Pixel(u, v), ed.Doc.ActiveLayer.Pixels.Pixel(u, v));
                int d = Math.Max(Math.Max(Math.Abs(a.R - b.R), Math.Abs(a.G - b.G)), Math.Max(Math.Abs(a.B - b.B), Math.Abs(a.A - b.A)));
                (sum, max, n) = (sum + d, Math.Max(max, d), n + 1);
            }
        return (sum / n, max);
    }

    [Fact]
    public void One_color_comes_back_exactly()
    {
        var ed = Support.NewPicture(300, 200, "#336699");
        Assert.Equal(0, Heal(ed, 150, 100, 30).Max);
    }

    [Fact]
    public void A_smooth_sky_stays_smooth()
    {
        var ed = Support.NewPicture(400, 300, "white");
        ed.Run("draw_gradient", """{"type":"linear","start":[0,0],"end":[100,300],"stops":[{"offset":0,"color":"#204080"},{"offset":1,"color":"#ffcc88"}]}""");
        var (mean, max) = Heal(ed, 200, 150, 40);
        Assert.True(mean < 4 && max < 14, $"mean {mean:0.00}, max {max}");
    }

    [Fact]
    public void A_pattern_continues()
    {
        var ed = Support.NewPicture(400, 300, "white");
        for (int x = 4; x < 400; x += 16) ed.Run("draw_rectangle", $$"""{"x":{{x}},"y":0,"width":8,"height":300,"fill":"black"}""");
        var (mean, _) = Heal(ed, 200, 150, 30);
        Assert.True(mean < 12, $"mean {mean:0.00}");
    }

    [Fact]
    public void The_result_is_always_the_same_and_nothing_else_changes()
    {
        var noisy = Support.NewPicture(300, 200, "#88aa66");
        noisy.Run("filter_add_noise", """{"amount":30}""");
        Raster Once()
        {
            var ed = new Editor();
            ed.Open(new ImageDocument(300, 200, "x", [noisy.Doc!.ActiveLayer.Copy()], 0));
            var before = ed.Doc!.ActiveLayer.Pixels.Clone();
            ed.Run("heal_area", """{"points":[[150,100]],"size":40}""");
            var after = ed.Doc.ActiveLayer.Pixels;
            for (int y = 0; y < 200; y++)
                for (int x = 0; x < 300; x++)
                    if (Math.Sqrt((x + 0.5 - 150) * (x + 0.5 - 150) + (y + 0.5 - 100) * (y + 0.5 - 100)) > 22) Assert.Equal(before.Pixel(x, y), after.Pixel(x, y));
            return after;
        }
        var first = Once();
        Assert.Equal(first.Data, Once().Data);
    }

    [Fact]
    public void A_big_thing_goes_and_the_coast_line_goes_on_behind_it()
    {
        // Sand below, sea above, each with its own grain, and a post in front of the line between them.
        var random = new Random(4);
        var clean = new Raster(480, 320);
        var px = new PixelBuffer(480, 320);
        for (int y = 0; y < 320; y++)
            for (int x = 0; x < 480; x++)
            {
                bool sand = y >= 160;
                int grain = random.Next(-18, 19), o = (y * 480 + x) * 4;
                (px.Data[o], px.Data[o + 1], px.Data[o + 2], px.Data[o + 3]) = sand ? ((byte)(120 + grain), (byte)(165 + grain), (byte)(195 + grain), (byte)255) : ((byte)(130 + grain / 3), (byte)(95 + grain / 3), (byte)(30 + grain / 3), (byte)255);
            }
        px.Write(clean, clean.Bounds(), 0, 0);
        var ed = new Editor();
        ed.Open(new ImageDocument(480, 320, "x", [new Layer("Beach", clean.Clone())], 0));
        ed.Run("draw_rectangle", """{"x":200,"y":70,"width":70,"height":180,"fill":"red"}""");
        var before = ed.Doc!.ActiveLayer.Pixels.Clone();
        ed.Run("select_rectangle", """{"x":200,"y":70,"width":70,"height":180}""");
        ed.Run("remove_selected");
        var after = ed.Doc.ActiveLayer.Pixels;
        int wrong = 0;
        for (int y = 70; y < 250; y++)
            for (int x = 200; x < 270; x++)
            {
                var p = after.Pixel(x, y);
                Assert.False(p.R > 230 && p.G < 60, $"red is left at {x}, {y}");
                if (p.R > 110 != y >= 160) wrong++;
            }
        Assert.True(wrong < 70 * 180 / 50, $"{wrong} pixels are sea instead of sand or the other way around");
        for (int y = 0; y < 320; y++)
            for (int x = 0; x < 480; x++)
                if (x < 197 || x >= 273 || y < 67 || y >= 253) Assert.Equal(before.Pixel(x, y), after.Pixel(x, y));
        ed.Undo();
        Assert.Equal(before.Data, ed.Doc.ActiveLayer.Pixels.Data);
    }

    [Fact]
    public void Removing_says_what_is_wrong()
    {
        var ed = Support.NewPicture(100, 80, "white");
        string Error() => Assert.Throws<CommandException>(() => ed.Run("remove_selected")).Message;
        Assert.Contains("select what should disappear", Error());
        ed.Run("select_all");
        Assert.Contains("Select less", Error());
        ed.Run("add_text_layer", """{"text":"Hi","x":5,"y":5}""");
        Assert.Contains("words", Error());
        Assert.NotNull(ed.Doc!.ActiveLayer.Text);
    }

    [Fact]
    public void A_shape_grows_the_same_on_all_sides()
    {
        var m = new Mask(20, 15);
        m.Data[7 * 20 + 10] = 1;
        m.Data[0] = 255;
        var big = Selection.Grow(m, 3);
        for (int y = 0; y < 15; y++)
            for (int x = 0; x < 20; x++)
                Assert.Equal(Math.Abs(x - 10) <= 3 && Math.Abs(y - 7) <= 3 || x <= 3 && y <= 3 ? 255 : 0, big.Data[y * 20 + x]);
        Assert.Equal(new byte[] { 255, 0 }, Selection.Grow(m, 0).Data[..2]);
    }

    [Fact]
    public void Only_the_selected_part_changes()
    {
        var ed = Support.NewPicture(300, 200, "white");
        ed.Run("draw_rectangle", """{"x":130,"y":80,"width":40,"height":40,"fill":"red"}""");
        ed.Run("select_rectangle", """{"x":0,"y":0,"width":150,"height":200}""");
        ed.Run("heal_area", """{"points":[[150,100]],"size":70}""");
        Assert.Equal((255, 0, 0, 255), ed.Doc!.ActiveLayer.Pixels.Pixel(155, 100));
        Assert.NotEqual((255, 0, 0, 255), ed.Doc.ActiveLayer.Pixels.Pixel(125 + 8, 100));
    }

    [Theory]
    [InlineData("""{"points":[[50,40]],"size":400}""", "isn't enough")] // everything is painted over
    [InlineData("""{"points":[[50,40]],"size":20,"layer_id":"@"}""", "nothing on the layer")]
    public void Says_what_is_wrong(string args, string says)
    {
        var ed = Support.NewPicture(100, 80, "white");
        ed.Run("add_layer", "{}");
        string empty = ed.Doc!.ActiveLayerId;
        ed.Run("select_layer", $$"""{"layer_id":"{{ed.Doc.Layers[0].Id}}"}""");
        var before = ed.Doc.Composite();
        Assert.Contains(says, Assert.Throws<CommandException>(() => ed.Run("heal_area", args.Replace("@", empty))).Message);
        Assert.Equal(before.Data, ed.Doc.Composite().Data);
    }

    [Fact]
    public void Works_at_the_edge_and_on_tiny_pictures()
    {
        var ed = Support.NewPicture(12, 9, "#808080");
        ed.Run("heal_area", """{"points":[[1,1]],"size":2}""");
        Assert.Equal((128, 128, 128, 255), ed.Doc!.ActiveLayer.Pixels.Pixel(0, 0));
        ed = Support.NewPicture(200, 100, "#808080");
        ed.Run("heal_area", """{"points":[[0,0],[199,0]],"size":20}""");
        ed.Run("heal_area", """{"points":[[-50,-50]],"size":10}"""); // outside the picture: nothing happens
        Assert.Equal((128, 128, 128, 255), ed.Doc!.ActiveLayer.Pixels.Pixel(199, 0));
    }
}
