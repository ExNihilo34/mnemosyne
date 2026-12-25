using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>Growing, shrinking, smoothing and softening a selection, and selecting what is on a layer.</summary>
public class SelectionEdgeTests
{
    static Mask Shape(int w, int h, Func<int, int, bool> on)
    {
        var m = new Mask(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (on(x, y)) m.Data[y * w + x] = 255;
        return m;
    }

    /// <summary>Compared with looking at every pair of pixels, which is slow but surely right.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(7.5)]
    [InlineData(60)]
    public void Grows_by_the_real_distance(double by)
    {
        var random = new Random(3);
        var m = Shape(90, 70, (_, _) => random.Next(400) == 0);
        var on = Enumerable.Range(0, m.Data.Length).Where(i => m.Data[i] == 255).Select(i => (X: i % 90, Y: i / 90)).ToList();
        var big = SelectionEdge.Change(m, 0, by, 0);
        for (int y = 0; y < 70; y++)
            for (int x = 0; x < 90; x++)
            {
                double away = on.Min(p => Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y)));
                Assert.Equal(Math.Clamp((by + 1 - away) * 255, 0, 255), big.Data[y * 90 + x], 1.0);
            }
    }

    [Fact]
    public void Shrinks_from_its_edge_but_not_from_the_edge_of_the_picture()
    {
        var half = Shape(60, 40, (x, _) => x < 30);
        Assert.Equal(new IntRect(0, 0, 20, 40), Selection.From(SelectionEdge.Change(half, 0, -10, 0))!.Bounds);
        Assert.Equal(new IntRect(0, 0, 40, 40), Selection.From(SelectionEdge.Change(half, 0, 10, 0))!.Bounds);
        var all = Shape(60, 40, (_, _) => true);
        Assert.Equal(all.Data, SelectionEdge.Change(all, 0, -10, 0).Data);
    }

    [Fact]
    public void Smoothing_takes_away_specks_and_dents_and_keeps_the_rest()
    {
        var m = Shape(100, 100, (x, y) => x is >= 20 and < 80 && y is >= 20 and < 80 && !(x == 50 && y < 26) || x == 5 && y == 5);
        var smooth = SelectionEdge.Change(m, 10, 0, 0);
        Assert.Equal(0, smooth.Data[5 * 100 + 5]);
        Assert.Equal(255, smooth.Data[25 * 100 + 50]);
        Assert.Equal(255, smooth.Data[50 * 100 + 50]);
        Assert.InRange(Enumerable.Range(0, 100).Count(x => smooth.Data[50 * 100 + x] >= 128), 59, 61); // straight edges stay in place
        Assert.True(smooth.Data[20 * 100 + 20] < 128, "the corner is round now");
    }

    [Fact]
    public void The_command_says_what_is_wrong_and_can_be_undone()
    {
        var ed = Support.NewPicture(100, 80, "white");
        string Error(string args) => Assert.Throws<CommandException>(() => ed.Run("change_selection", args)).Message;
        Assert.Contains("nothing is selected", Error("""{"grow":5}"""));
        ed.Run("select_rectangle", """{"x":40,"y":30,"width":20,"height":20}""");
        Assert.Contains("nothing selected", Error("""{"grow":-15}"""));
        ed.Run("change_selection", """{"grow":5}""");
        Assert.Equal(new IntRect(35, 25, 30, 30), ed.Doc!.Selection!.Bounds);
        ed.Undo();
        Assert.Equal(new IntRect(40, 30, 20, 20), ed.Doc.Selection!.Bounds);
        ed.Run("change_selection", """{"soften":10}""");
        Assert.InRange(ed.Doc.Selection!.Mask.Data[40 * 100 + 40], 60, 200);
    }

    [Fact]
    public void What_is_on_a_layer()
    {
        var ed = Support.NewPicture(100, 80, "white");
        ed.Run("add_layer");
        Assert.Contains("nothing on", Assert.Throws<CommandException>(() => ed.Run("select_layer_pixels")).Message);
        ed.Run("draw_rectangle", """{"x":10,"y":10,"width":30,"height":20,"fill":"rgba(255,0,0,0.5)"}""");
        ed.Run("select_layer_pixels");
        Assert.Equal(new IntRect(10, 10, 30, 20), ed.Doc!.Selection!.Bounds);
        Assert.InRange(ed.Doc.Selection.Mask.Data[15 * 100 + 15], 126, 129); // half see-through is half selected
        ed.Run("select_rectangle", """{"x":60,"y":50,"width":10,"height":10}""");
        ed.Run("select_layer_pixels", """{"mode":"add"}""");
        Assert.Equal(new IntRect(10, 10, 60, 50), ed.Doc.Selection!.Bounds);
    }
}
