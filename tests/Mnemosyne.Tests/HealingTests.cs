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
