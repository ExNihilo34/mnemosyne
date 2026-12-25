using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>Putting layers in line: while dragging, and with the align buttons.</summary>
public class SnappingTests
{
    static readonly Snapping snaps = new(new IntRect(0, 0, 800, 600), [new IntRect(100, 100, 50, 40)]);

    [Theory]
    [InlineData(4, 300, -4, 0)] // left edge of the picture
    [InlineData(695, 300, 5, 0)] // its right edge
    [InlineData(347, 300, 3, 0)] // its middle: 350 + 50 = 400
    [InlineData(148, 300, 2, 0)] // beside the other layer
    [InlineData(300, 137, 0, 3)] // below the other layer
    [InlineData(300, 250, 0, 0)] // nothing near
    public void Pulls_to_the_nearest_line(double x, double y, double dx, double dy)
    {
        var (gx, gy, lines) = snaps.Find(x, y, 100, 60, 6);
        Assert.Equal((dx, dy), (gx, gy));
        Assert.Equal(dx != 0 || dy != 0, lines.Count > 0);
        Assert.All(lines, g => Assert.Equal(dx != 0, g.Upright));
    }

    [Fact]
    public void Edges_never_go_to_a_middle()
    {
        Assert.Equal(0, snaps.Find(398, 200, 100, 60, 6).Dx);
        // In line already: no move, but the line is shown.
        var (dx, dy, lines) = snaps.Find(350, 270, 100, 60, 6);
        Assert.Equal((0, 0), (dx, dy));
        Assert.Equal([new Guide(true, 400, 0, 600), new Guide(false, 300, 0, 800)], lines);
    }

    static Editor WithBox()
    {
        var ed = Support.NewPicture(400, 300);
        ed.Run("add_layer");
        ed.Run("draw_rectangle", """{"x":50,"y":60,"width":100,"height":40,"fill":"#cc2222"}""");
        return ed;
    }

    [Theory]
    [InlineData("left", "none", 0, 60)]
    [InlineData("center", "middle", 150, 130)]
    [InlineData("right", "bottom", 300, 260)]
    [InlineData("none", "top", 50, 0)]
    public void Aligning_moves_what_is_on_the_layer_in_one_step(string across, string down, int x, int y)
    {
        var ed = WithBox();
        var l = ed.Doc!.ActiveLayer;
        ed.Run("align_layer", $$"""{"horizontal":"{{across}}","vertical":"{{down}}"}""");
        Assert.Equal(new IntRect(x, y, 100, 40), ed.SeenBox(l));
        Assert.Equal("Align", ed.History.UndoLabel);
        ed.Undo();
        Assert.Equal(new IntRect(50, 60, 100, 40), ed.SeenBox(l));
    }

    [Fact]
    public void Aligning_says_what_is_wrong()
    {
        var ed = WithBox();
        Assert.Contains("say where to", Assert.Throws<CommandException>(() => ed.Run("align_layer")).Message);
        ed.Run("add_layer");
        Assert.Contains("nothing on", Assert.Throws<CommandException>(() => ed.Run("align_layer", """{"horizontal":"left"}""")).Message);
        ed.Run("add_adjustment_layer", """{"adjustment":"invert_colors"}""");
        Assert.Throws<CommandException>(() => ed.Run("align_layer", """{"horizontal":"left"}"""));
    }

    [Fact]
    public void Finds_the_layer_under_the_mouse_and_what_a_mask_hides()
    {
        var ed = WithBox();
        var (back, box) = (ed.Doc!.Layers[0], ed.Doc.Layers[1]);
        Assert.Equal((box, back, null), (ed.LayerAt(60, 70), ed.LayerAt(10, 10), ed.LayerAt(-1, 5)));
        ed.Run("select_rectangle", """{"x":50,"y":60,"width":30,"height":40}""");
        ed.Run("add_layer_mask");
        ed.Run("deselect");
        Assert.Equal(new IntRect(50, 60, 30, 40), ed.SeenBox(box));
        Assert.Equal(back, ed.LayerAt(120, 70));
        ed.Run("set_layer_visibility", $$"""{"layer_id":"{{box.Id}}","visible":false}""");
        Assert.Equal(back, ed.LayerAt(60, 70));
    }
}
