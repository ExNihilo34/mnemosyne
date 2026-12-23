using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>Image > Light and Color.</summary>
public class LightColorTests
{
    static (int R, int G, int B) One(LightColor how, int r, int g, int b)
    {
        var img = new PixelBuffer(1, 1, [(byte)b, (byte)g, (byte)r, 255]);
        how.Run(img);
        return (img.Data[2], img.Data[1], img.Data[0]);
    }

    static int Grey(LightColor how, int v) => One(how, v, v, v).G;

    [Fact]
    public void All_zero_changes_nothing()
    {
        for (int v = 0; v < 256; v++) Assert.Equal((v, 255 - v, v / 2), One(default, v, 255 - v, v / 2));
    }

    [Theory]
    [InlineData(100, 0, 0, 0)]
    [InlineData(-100, 0, 0, 0)]
    [InlineData(0, 100, 0, 0)]
    [InlineData(0, -100, 0, 0)]
    [InlineData(0, 0, 100, 0)]
    [InlineData(0, 0, -100, 0)]
    [InlineData(0, 0, 0, 100)]
    [InlineData(0, 0, 0, -100)]
    [InlineData(100, 100, 100, 100)]
    [InlineData(-100, -100, -100, -100)]
    [InlineData(100, -100, -100, 100)]
    [InlineData(-100, 100, 100, -100)]
    public void Tones_never_swap_places(double exposure, double contrast, double highlights, double shadows)
    {
        var how = new LightColor(exposure, contrast, highlights, shadows, 0, 0, 0);
        for (int v = 1; v < 256; v++) Assert.True(Grey(how, v) >= Grey(how, v - 1), $"{v - 1} -> {Grey(how, v - 1)}, {v} -> {Grey(how, v)}");
    }

    [Fact]
    public void Brighter_keeps_black_and_does_not_burn_out()
    {
        var how = new LightColor(50, 0, 0, 0, 0, 0, 0); // one stop, like in a camera
        Assert.Equal(0, Grey(how, 0));
        Assert.InRange(Grey(how, 128), 170, 180);
        Assert.InRange(Grey(how, 230), 240, 253);
        Assert.InRange(Grey(new(-50, 0, 0, 0, 0, 0, 0), 128), 88, 96);
    }

    [Fact]
    public void Dark_and_bright_parts_change_by_themselves()
    {
        LightColor shadows = new(0, 0, 0, 60, 0, 0, 0), highlights = new(0, 0, -60, 0, 0, 0, 0);
        Assert.True(Grey(shadows, 50) > 70);
        Assert.InRange(Grey(shadows, 220), 220, 222);
        Assert.True(Grey(highlights, 205) < 190);
        Assert.InRange(Grey(highlights, 35), 33, 35);
    }

    [Fact]
    public void Warmth_and_tint_change_the_color_but_not_the_brightness()
    {
        var (r, g, b) = One(new(0, 0, 0, 0, 50, 0, 0), 128, 128, 128);
        Assert.True(r > 135 && b < 115 && r > g && g > b);
        Assert.InRange(0.299 * r + 0.587 * g + 0.114 * b, 126, 130);
        (r, g, b) = One(new(0, 0, 0, 0, -50, 0, 0), 128, 128, 128);
        Assert.True(b > 140 && r < 122);
        (r, g, b) = One(new(0, 0, 0, 0, 0, 50, 0), 128, 128, 128);
        Assert.True(g < 125 && r > 130 && b > 130);
    }

    [Fact]
    public void Vividness_changes_pale_colors_most_and_ends_in_black_and_white()
    {
        LightColor vivid = new(0, 0, 0, 0, 0, 0, 60);
        static int Spread((int R, int G, int B) c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
        double pale = Spread(One(vivid, 150, 130, 120)) / 30.0, strong = Spread(One(vivid, 220, 60, 40)) / 180.0;
        Assert.True(pale > 1.4 && strong < 1.25 && pale > strong, $"{pale} {strong}");
        var (r, g, b) = One(new(0, 0, 0, 0, 0, 0, -100), 200, 80, 30);
        Assert.True(r == g && g == b);
    }

    [Fact]
    public void Every_look_can_be_used_and_changes_the_picture()
    {
        foreach (var (id, _, how) in LightColor.Looks)
        {
            double[] all = [how.Exposure, how.Contrast, how.Highlights, how.Shadows, how.Warmth, how.Tint, how.Vibrance];
            Assert.All(all, v => Assert.InRange(v, -100, 100));
            Assert.Equal(id == "none", One(how, 150, 110, 80) == (150, 110, 80));
        }
    }
}
