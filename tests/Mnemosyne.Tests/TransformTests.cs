using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>Free Transform: resizing, turning, mirroring and moving what is on a layer.</summary>
public class TransformTests
{
    /// <summary>A 200 x 200 picture with an empty background and a red box, 40 x 20, at 80, 90 (its middle is 100, 100).</summary>
    static Editor Box()
    {
        var ed = Support.NewPicture(200, 200, "transparent");
        ed.Run("draw_rectangle", """{"x":80,"y":90,"width":40,"height":20,"fill":"#ff0000"}""");
        return ed;
    }

    static IntRect Used(Editor ed) => ed.Doc!.ActiveLayer.Pixels.Used();
    static (byte R, byte G, byte B, byte A) At(Editor ed, int x, int y) => ed.Doc!.ActiveLayer.Pixels.Pixel(x, y);

    [Theory]
    [InlineData("""{"scale_x":2,"scale_y":2}""", 60, 80, 80, 40)]
    [InlineData("""{"scale_x":0.5,"scale_y":0.5}""", 90, 95, 20, 10)]
    [InlineData("""{"scale_x":3}""", 40, 90, 120, 20)]
    [InlineData("""{"angle":90}""", 90, 80, 20, 40)]
    [InlineData("""{"angle":-90,"dx":10,"dy":5}""", 100, 85, 20, 40)]
    [InlineData("""{"angle":180}""", 80, 90, 40, 20)]
    [InlineData("""{"dx":-30,"dy":40}""", 50, 130, 40, 20)]
    [InlineData("""{"scale_x":-1}""", 80, 90, 40, 20)]
    [InlineData("""{"scale_x":0.13,"scale_y":0.13}""", 97, 99, 6, 2)]
    public void Level_boxes_end_exactly_where_expected_with_sharp_edges(string how, int x, int y, int w, int h)
    {
        var ed = Box();
        ed.Run("transform_layer", how);
        Assert.Equal(new IntRect(x, y, w, h), Used(ed));
        Assert.Equal((255, 0, 0, 255), At(ed, x, y));
        Assert.Equal((255, 0, 0, 255), At(ed, x + w - 1, y + h - 1));
    }

    [Fact]
    public void Turning_by_any_angle_keeps_the_size_and_smooths_the_edges()
    {
        var ed = Box();
        ed.Run("transform_layer", """{"angle":45}""");
        var u = Used(ed);
        double expected = (40 + 20) / Math.Sqrt(2); // the box around a turned box
        Assert.InRange(u.W, expected - 1, expected + 3);
        Assert.InRange(u.H, expected - 1, expected + 3);
        Assert.Equal((255, 0, 0, 255), At(ed, 100, 100));
        double covered = 0;
        for (int y = 0; y < 200; y++) for (int x = 0; x < 200; x++) covered += At(ed, x, y).A / 255.0;
        Assert.InRange(covered, 790, 810); // 40 x 20
    }

    [Fact]
    public void Mirroring_swaps_the_sides()
    {
        var ed = Box();
        ed.Run("draw_rectangle", """{"x":80,"y":90,"width":10,"height":20,"fill":"#0000ff"}""");
        ed.Run("transform_layer", """{"scale_x":-1}""");
        Assert.Equal((255, 0, 0, 255), At(ed, 82, 100));
        Assert.Equal((0, 0, 255, 255), At(ed, 117, 100));
    }

    [Fact]
    public void Only_moving_copies_every_pixel_as_it_is()
    {
        var ed = Support.NewPicture(100, 80, "transparent");
        ed.Run("draw_ellipse", """{"center_x":40,"center_y":40,"radius_x":21,"radius_y":13,"fill":"#12ab34cc"}""");
        ed.Run("filter_add_noise", """{"amount":60}""");
        var before = ed.Doc!.ActiveLayer.Pixels.Clone();
        ed.Run("transform_layer", """{"dx":7,"dy":-5}""");
        for (int y = 20; y < 60; y++) for (int x = 10; x < 70; x++) Assert.Equal(before.Pixel(x, y), At(ed, x + 7, y - 5));
    }

    [Fact]
    public void Shrinking_a_lot_stays_smooth()
    {
        // Fine black and white lines have to become even grey, not a pattern.
        var ed = Support.NewPicture(400, 400, "white");
        for (int x = 0; x < 400; x += 2) ed.Run("draw_rectangle", $$"""{"x":{{x}},"y":0,"width":1,"height":400,"fill":"black"}""");
        ed.Run("transform_layer", """{"scale_x":0.1,"scale_y":0.6}""");
        for (int x = 185; x < 215; x++) Assert.InRange(At(ed, x, 200).R, 110, 146);
    }

    [Fact]
    public void Only_the_selected_part_changes_and_the_selection_goes_along()
    {
        var ed = Support.NewPicture(200, 200, "white");
        ed.Run("draw_rectangle", """{"x":0,"y":0,"width":200,"height":200,"fill":"#00ff00"}""");
        ed.Run("select_rectangle", """{"x":20,"y":20,"width":20,"height":20}""");
        ed.Run("transform_layer", """{"scale_x":2,"scale_y":2,"dx":100}""");
        Assert.Equal(new IntRect(110, 10, 40, 40), ed.Doc!.Selection!.Bounds);
        Assert.Equal(0, At(ed, 30, 30).A); // the old place is empty
        Assert.Equal((0, 255, 0, 255), At(ed, 60, 30)); // the rest did not move
        ed.Undo();
        Assert.Equal((0, 255, 0, 255), At(ed, 30, 30));
        Assert.Equal(new IntRect(20, 20, 20, 20), ed.Doc.Selection!.Bounds); // one step in Undo
    }

    [Fact]
    public void Words_stay_editable_when_they_only_get_bigger_or_smaller()
    {
        var ed = Support.NewPicture(400, 300, "white");
        ed.Run("add_text_layer", """{"text":"Hello","x":100,"y":100,"size":40}""");
        var before = Used(ed);
        ed.Run("transform_layer", """{"scale_x":2,"scale_y":2}""");
        var t = ed.Doc!.ActiveLayer.Text;
        Assert.Equal(80, t!.Size);
        var after = Used(ed);
        Assert.InRange(after.W, before.W * 2 - 3, before.W * 2 + 3);
        Assert.InRange(after.X + after.W / 2.0, before.X + before.W / 2.0 - 2, before.X + before.W / 2.0 + 2); // around its middle
        string? told = null;
        ed.WordsBecamePixels += l => told = l.Name;
        ed.Run("transform_layer", """{"angle":20}""");
        Assert.Null(ed.Doc.ActiveLayer.Text);
        Assert.Equal("Hello", told);
        ed.Undo();
        Assert.Equal(80, ed.Doc.ActiveLayer.Text!.Size);
    }

    [Fact]
    public void Problems_are_explained()
    {
        var ed = Support.NewPicture(100, 100, "transparent");
        Assert.Contains("nothing on this layer", Assert.Throws<CommandException>(() => ed.Run("transform_layer", """{"angle":5}""")).Message);
        ed.Run("draw_rectangle", """{"x":0,"y":0,"width":20,"height":20,"fill":"red"}""");
        Assert.Contains("can't be 0", Assert.Throws<CommandException>(() => ed.Run("transform_layer", """{"scale_x":0}""")).Message);
        ed.Run("select_rectangle", """{"x":60,"y":60,"width":20,"height":20}""");
        Assert.Contains("nothing on this layer is selected", Assert.Throws<CommandException>(() => ed.Run("transform_layer", """{"angle":5}""")).Message);
        ed.Run("deselect", "{}");
        ed.Run("transform_layer", """{"dx":5000}"""); // out of the picture is allowed, and Undo brings it back
        Assert.True(Used(ed).IsEmpty);
        ed.Undo();
        Assert.Equal(new IntRect(0, 0, 20, 20), Used(ed));
    }

    [Theory]
    [InlineData(1.7, 0.6, 33, 12.5, -8)]
    [InlineData(-0.4, 2.2, 200, 0, 0)]
    [InlineData(1, 1, 270, 3, 3)]
    public void The_box_around_it_holds_everything(double sx, double sy, double angle, double dx, double dy)
    {
        var how = new Placement(sx, sy, angle, dx, dy);
        var box = new IntRect(80, 90, 40, 20);
        var b = how.Bounds(box);
        var ed = Box();
        ed.Run("transform_layer", FormattableString.Invariant($$"""{"scale_x":{{sx}},"scale_y":{{sy}},"angle":{{angle}},"dx":{{dx}},"dy":{{dy}}}"""));
        var u = Used(ed);
        Assert.Equal(b, b.Union(u));
        Assert.InRange(b.W - u.W, 0, 2);
        Assert.InRange(b.H - u.H, 0, 2);
    }

    [Fact]
    public void A_turned_crop_straightens_the_picture()
    {
        var ed = Support.NewPicture(200, 200, "white");
        ed.Run("add_layer", "{}");
        ed.Run("draw_rectangle", """{"x":60,"y":90,"width":80,"height":20,"fill":"#ff0000"}""");
        ed.Run("transform_layer", """{"angle":12}"""); // leaning
        ed.Run("crop_image", """{"x":40,"y":60,"width":120,"height":80,"angle":12}""");
        Assert.Equal((120, 80), (ed.Doc!.Width, ed.Doc.Height));
        // The bar is level again: 80 x 20 in the middle.
        foreach (var (x, y) in new[] { (23, 33), (96, 33), (23, 46), (96, 46) }) Assert.InRange(At(ed, x, y).A, 200, 255);
        foreach (var (x, y) in new[] { (17, 40), (102, 40), (60, 27), (60, 52) }) Assert.Equal(0, At(ed, x, y).A);
        // The background covers the whole new picture.
        var back = ed.Doc.Layers[0].Pixels;
        foreach (var (x, y) in new[] { (0, 0), (119, 0), (0, 79), (119, 79), (60, 40) }) Assert.Equal((255, 255, 255, 255), back.Pixel(x, y));
        ed.Undo();
        Assert.Equal((200, 200), (ed.Doc.Width, ed.Doc.Height));
    }

    [Fact]
    public void A_turned_crop_outside_the_picture_is_refused()
    {
        var ed = Support.NewPicture(200, 200, "white");
        Assert.Contains("outside", Assert.Throws<CommandException>(() => ed.Run("crop_image", """{"x":300,"y":10,"width":50,"height":50,"angle":5}""")).Message);
        Assert.Equal(200, ed.Doc!.Width);
    }
}
