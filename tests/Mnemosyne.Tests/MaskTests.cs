using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>Layer masks: hiding parts of a layer without erasing them.</summary>
public class MaskTests
{
    /// <summary>A white background with a red layer above it, 200 x 100. The left half of the red layer is hidden.</summary>
    static Editor Half()
    {
        var ed = Support.NewPicture(200, 100, "white");
        ed.Run("add_layer", "{}");
        ed.Run("fill_layer", """{"color":"#ff0000"}""");
        ed.Run("select_rectangle", """{"x":100,"y":0,"width":100,"height":100}""");
        ed.Run("add_layer_mask");
        return ed;
    }

    static string Seen(Editor ed, int x, int y)
    {
        var (r, g, b, a) = ed.Doc!.Composite().Pixel(x, y);
        return a == 0 ? "clear" : CssColor.ToHex(r, g, b);
    }

    [Fact]
    public void A_mask_from_the_selection_hides_the_rest_and_erases_nothing()
    {
        var ed = Half();
        Assert.Equal(("#ffffff", "#ff0000"), (Seen(ed, 50, 50), Seen(ed, 150, 50)));
        Assert.Null(ed.Doc!.Selection);
        Assert.Equal((255, 0, 0, 255), ed.Doc.ActiveLayer.Pixels.Pixel(50, 50)); // still there
        ed.Run("set_layer_mask", """{"on":false}""");
        Assert.Equal("#ff0000", Seen(ed, 50, 50));
        ed.Undo();
        Assert.Equal("#ffffff", Seen(ed, 50, 50));
        ed.Run("invert_layer_mask");
        Assert.Equal(("#ff0000", "#ffffff"), (Seen(ed, 50, 50), Seen(ed, 150, 50)));
        ed.Undo();
        ed.Undo(); // the mask itself
        Assert.Null(ed.Doc.ActiveLayer.Mask);
        Assert.NotNull(ed.Doc.Selection);
        Assert.Equal("#ff0000", Seen(ed, 50, 50));
        ed.Redo();
        Assert.Equal("#ffffff", Seen(ed, 50, 50));
    }

    [Fact]
    public void Painting_goes_to_the_mask_while_you_work_on_it()
    {
        var ed = Half();
        ed.WorkOnMask(true);
        ed.Run("brush_stroke", """{"points":[[150,50]],"size":30,"hardness":1,"color":"#000000"}"""); // hide
        ed.Run("brush_stroke", """{"points":[[50,50]],"size":30,"hardness":1,"color":"#ffffff"}"""); // show
        Assert.Equal(("#ff0000", "#ffffff"), (Seen(ed, 50, 50), Seen(ed, 150, 50)));
        ed.Run("erase_stroke", """{"points":[[50,50]],"size":10,"hardness":1}"""); // erasing hides
        Assert.Equal("#ffffff", Seen(ed, 50, 50));
        ed.Run("invert_colors"); // and what was erased can be inverted
        Assert.Equal("#ff0000", Seen(ed, 50, 50));
        ed.Undo();
        ed.Run("brush_stroke", """{"points":[[180,50]],"size":10,"hardness":1,"color":"#808080"}""");
        Assert.Equal("#ff7f7f", Seen(ed, 180, 50)); // grey hides half
        for (int i = 0; i < 4; i++) ed.Undo();
        Assert.Equal(("#ffffff", "#ff0000"), (Seen(ed, 50, 50), Seen(ed, 150, 50)));
        Assert.All(new[] { 10, 50, 150, 190 }, x => Assert.Equal((255, 0, 0, 255), ed.Doc!.ActiveLayer.Pixels.Pixel(x, 50)));
        // Another layer: painting is normal again.
        ed.Run("select_layer", $$"""{"layer_id":"{{ed.Doc!.Layers[0].Id}}"}""");
        Assert.False(ed.Doc.MaskActive);
    }

    [Fact]
    public void The_AI_always_paints_on_the_layer()
    {
        var ed = Half();
        ed.WorkOnMask(true);
        ed.Execute("fill_layer", Support.J("""{"color":"#0000ff"}"""), CommandSource.Ai);
        Assert.Equal(("#ffffff", "#0000ff"), (Seen(ed, 50, 50), Seen(ed, 150, 50)));
    }

    [Fact]
    public void Zoomed_out_views_follow_every_change()
    {
        var ed = Half();
        var layer = ed.Doc!.ActiveLayer;
        Assert.Equal((0, 255), (layer.Mip(1).Pixel(25, 25).A, layer.Mip(1).Pixel(75, 25).A));
        ed.WorkOnMask(true);
        ed.Run("brush_stroke", """{"points":[[50,50]],"size":30,"hardness":1,"color":"#ffffff"}""");
        Assert.Equal((255, 255), (layer.Mip(1).Pixel(25, 25).A, layer.Mip(2).Pixel(12, 12).A));
        ed.WorkOnMask(false);
        ed.Run("clear_layer");
        Assert.Equal(0, layer.Mip(1).Pixel(75, 25).A);
        ed.Undo();
        Assert.Equal(255, layer.Mip(1).Pixel(75, 25).A);
    }

    [Theory]
    [InlineData("move_layer", """{"dx":30,"dy":0}""", 120, 140)]
    [InlineData("transform_layer", """{"scale_x":0.5,"scale_y":0.5}""", 95, 110)] // the middle of the layer is at 100
    [InlineData("flip_image", """{"direction":"horizontal"}""", 110, 90)]
    [InlineData("crop_image", """{"x":50,"y":0,"width":100,"height":100}""", 40, 60)]
    [InlineData("resize_image", """{"width":100,"height":50}""", 45, 55)]
    [InlineData("resize_canvas", """{"width":300,"height":100,"anchor":"left"}""", 90, 110)]
    [InlineData("rotate_image", """{"degrees":180}""", 110, 90)]
    public void The_mask_goes_along(string command, string args, int hidden, int shown)
    {
        var ed = Half();
        ed.Run(command, args);
        int y = Math.Min(50, ed.Doc!.Height / 2);
        Assert.Equal(("#ffffff", "#ff0000"), (Seen(ed, hidden, y), Seen(ed, shown, y)));
        ed.Undo();
        Assert.Equal(("#ffffff", "#ff0000"), (Seen(ed, 95, 50), Seen(ed, 105, 50)));
        ed.Redo();
        Assert.Equal(("#ffffff", "#ff0000"), (Seen(ed, hidden, y), Seen(ed, shown, y)));
    }

    [Fact]
    public void A_white_mask_stays_white_where_the_picture_grows()
    {
        var ed = Support.NewPicture(100, 100, "white");
        ed.Run("add_layer", "{}");
        ed.Run("add_layer_mask");
        ed.Run("resize_canvas", """{"width":200,"height":100,"anchor":"left"}""");
        ed.Run("fill_layer", """{"color":"#00ff00"}""");
        Assert.Equal("#00ff00", Seen(ed, 180, 50));
        ed.Run("move_layer", """{"dx":-50,"dy":0}""");
        ed.Run("fill_layer", """{"color":"#00ff00"}""");
        Assert.Equal("#00ff00", Seen(ed, 180, 50));
    }

    [Fact]
    public void Applying_merging_copying_and_flattening_keep_the_look()
    {
        var ed = Half();
        ed.Run("remove_layer_mask", """{"apply":true}""");
        Assert.Null(ed.Doc!.ActiveLayer.Mask);
        Assert.Equal((0, 255), (ed.Doc.ActiveLayer.Pixels.Pixel(50, 50).A, ed.Doc.ActiveLayer.Pixels.Pixel(150, 50).A));
        ed.Undo();
        Assert.NotNull(ed.Doc.ActiveLayer.Mask);
        Assert.Equal(255, ed.Doc.ActiveLayer.Pixels.Pixel(50, 50).A);
        ed.Run("remove_layer_mask");
        Assert.Equal("#ff0000", Seen(ed, 50, 50)); // deleted: everything shows
        ed.Undo();

        ed.Run("duplicate_layer");
        Assert.NotNull(ed.Doc.ActiveLayer.Mask);
        Assert.NotSame(ed.Doc.Layers[1].Mask, ed.Doc.Layers[2].Mask);
        ed.Run("merge_down"); // into a layer with a mask
        Assert.Equal(2, ed.Doc.Layers.Count);
        Assert.Equal(("#ffffff", "#ff0000"), (Seen(ed, 50, 50), Seen(ed, 150, 50)));
        ed.Undo();
        ed.Undo();
        ed.Run("layer_via_copy");
        Assert.Equal(0, ed.Doc.ActiveLayer.Pixels.Pixel(50, 50).A);
        ed.Undo();
        ed.Run("flatten_image");
        Assert.Equal(("#ffffff", "#ff0000"), (Seen(ed, 50, 50), Seen(ed, 150, 50)));
    }

    [Fact]
    public void Masks_are_saved_in_project_files()
    {
        var ed = Half();
        ed.WorkOnMask(true);
        ed.Run("brush_stroke", """{"points":[[180,50]],"size":10,"hardness":1,"color":"#808080"}""");
        ed.Run("set_layer_mask", """{"on":false}""");
        var back = ProjectFile.Read(ProjectFile.Write(ed.Doc!), "x");
        var layer = back.Layers[1];
        Assert.False(layer.MaskOn);
        Assert.Null(back.Layers[0].Mask);
        Assert.Equal(ed.Doc!.ActiveLayer.Mask!.Pixels.Data, layer.Mask!.Pixels.Data);
        layer.SetMask(layer.Mask, true);
        Assert.Equal((0, 255, 128), (layer.Shown.Pixel(50, 50).A, layer.Shown.Pixel(150, 50).A, layer.Shown.Pixel(180, 50).A));
    }

    [Fact]
    public void Remove_background_can_hide_instead_of_erase()
    {
        var ed = Support.NewPicture(200, 200, "white");
        ed.Run("draw_ellipse", """{"center_x":100,"center_y":100,"radius_x":50,"radius_y":50,"fill":"#2040c0"}""");
        ed.Run("remove_background", """{"as_mask":true}""");
        Assert.Equal(("clear", "#2040c0"), (Seen(ed, 10, 10), Seen(ed, 100, 100)));
        Assert.Equal((255, 255, 255, 255), ed.Doc!.ActiveLayer.Pixels.Pixel(10, 10)); // still there
        ed.Undo();
        Assert.Equal("#ffffff", Seen(ed, 10, 10));
    }

    [Theory]
    [InlineData("set_layer_mask", """{"on":true}""", "no mask")]
    [InlineData("remove_layer_mask", "{}", "no mask")]
    [InlineData("add_layer_mask", """{"show":"selection"}""", "nothing is selected")]
    public void Mistakes_get_a_clear_message(string command, string args, string says)
    {
        var ed = Support.NewPicture(50, 50, "white");
        Assert.Contains(says, Assert.Throws<CommandException>(() => ed.Run(command, args)).Message);
        ed.Run("add_layer_mask");
        Assert.Contains("already has a mask", Assert.Throws<CommandException>(() => ed.Run("add_layer_mask")).Message);
    }
}
