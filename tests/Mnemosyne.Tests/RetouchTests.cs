using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>The Retouch Brush changes only what it touches, and by as much as it says.</summary>
public class RetouchTests
{
    static Editor After(string effect, string color = "#806040", string more = "\"size\":60,\"hardness\":1")
    {
        var ed = Support.NewPicture(600, 300, color);
        ed.Run("retouch_stroke", $$"""{"points":[[150,150]],"effect":"{{effect}}",{{more}}}""");
        return ed;
    }

    static (int R, int G, int B, int A) At(Editor ed, int x, int y)
    {
        var p = ed.Doc!.ActiveLayer.Pixels.Pixel(x, y);
        return (p.R, p.G, p.B, p.A);
    }

    static int Spread((int R, int G, int B, int A) p) => Math.Max(p.R, Math.Max(p.G, p.B)) - Math.Min(p.R, Math.Min(p.G, p.B));

    [Fact]
    public void Lighter_darker_and_colors()
    {
        var (light, dark, vivid, gray) = (At(After("lighten"), 150, 150), At(After("darken"), 150, 150), At(After("vivid"), 150, 150), At(After("fade"), 150, 150));
        Assert.True(light.R > 150 && light.G > 120 && light.B > 90, light.ToString());
        Assert.True(dark.R < 100 && dark.G < 65 && dark.B < 40, dark.ToString());
        Assert.True(Spread(vivid) > 64 + 20, vivid.ToString());
        Assert.True(Spread(gray) <= 1, gray.ToString());
        foreach (string effect in new[] { "lighten", "darken", "vivid", "fade", "soften", "sharpen" }) Assert.Equal((0x80, 0x60, 0x40, 255), At(After(effect), 150, 190)); // outside the brush
    }

    [Theory]
    [InlineData("lighten")]
    [InlineData("darken")]
    public void Black_and_white_stay(string effect)
    {
        Assert.Equal((0, 0, 0, 255), At(After(effect, "black"), 150, 150));
        Assert.Equal((255, 255, 255, 255), At(After(effect, "white"), 150, 150));
    }

    [Fact]
    public void Strength_is_a_share_of_the_full_effect_and_more_strokes_add_up()
    {
        int full = At(After("lighten"), 150, 150).R - 128;
        var ed = After("lighten", more: "\"size\":60,\"hardness\":1,\"opacity\":0.5");
        int half = At(ed, 150, 150).R - 128;
        Assert.InRange(half, full / 2 - 1, full / 2 + 1);
        ed.Run("retouch_stroke", """{"points":[[150,150]],"effect":"lighten","size":60,"hardness":1,"opacity":0.5}""");
        Assert.True(At(ed, 150, 150).R - 128 > half + 5);
        // Back and forth in one stroke is still one stroke.
        var many = Support.NewPicture(600, 300, "#806040");
        many.Run("retouch_stroke", """{"points":[[150,150],[170,150],[150,150],[170,150],[150,150]],"effect":"lighten","size":60,"hardness":1,"opacity":0.5}""");
        Assert.Equal(half, At(many, 150, 150).R - 128);
    }

    [Fact]
    public void Softens_and_sharpens_an_edge_without_seams_between_tiles()
    {
        foreach (string effect in new[] { "soften", "sharpen" })
        {
            var ed = Support.NewPicture(600, 600, "#606060");
            ed.Run("draw_rectangle", """{"x":0,"y":300,"width":600,"height":300,"fill":"#a0a0a0"}""");
            ed.Run("retouch_stroke", $$"""{"points":[[100,300],[500,300]],"effect":"{{effect}}","size":80,"hardness":1}""");
            int above = At(ed, 200, 298).R, below = At(ed, 200, 301).R;
            if (effect == "soften") Assert.True(above > 0x68 && below < 0x98, $"{above} {below}");
            else Assert.True(above < 0x60 && below > 0xa0, $"{above} {below}");
            // The stroke crosses the borders of the tiles at 256 and 512. Along the edge every column has to look the same.
            for (int y = 280; y < 320; y++)
                for (int x = 150; x < 450; x++) Assert.InRange(At(ed, x, y).R, At(ed, 200, y).R - 1, At(ed, 200, y).R + 1);
        }
    }

    [Fact]
    public void See_through_parts_stay_and_a_selection_is_kept()
    {
        var ed = Support.NewPicture(200, 200, "transparent");
        ed.Run("draw_rectangle", """{"x":0,"y":0,"width":100,"height":200,"fill":"#806040"}""");
        foreach (string effect in new[] { "lighten", "vivid", "soften", "sharpen" }) ed.Run("retouch_stroke", $$"""{"points":[[100,20],[100,180]],"effect":"{{effect}}","size":60}""");
        Assert.Equal(0, At(ed, 110, 100).A);
        Assert.Equal(255, At(ed, 90, 100).A);
        Assert.True(At(ed, 97, 100).G > 0x50); // no dark rim from the empty side

        var part = Support.NewPicture(200, 200, "#806040");
        part.Run("select_rectangle", """{"x":0,"y":0,"width":100,"height":200}""");
        part.Run("retouch_stroke", """{"points":[[100,100]],"effect":"darken","size":60,"hardness":1}""");
        Assert.Equal(0x80, At(part, 105, 100).R);
        Assert.True(At(part, 95, 100).R < 0x70);
    }
}
