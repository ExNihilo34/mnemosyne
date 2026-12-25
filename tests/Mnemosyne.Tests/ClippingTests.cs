using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>Layers that show only where the layer below them is.</summary>
public class ClippingTests
{
    /// <summary>White paper, a blue circle on a layer of its own, and a red layer over everything, clipped to the circle.</summary>
    static Editor Circle(string circle = "blue")
    {
        var ed = Support.NewPicture(200, 200);
        ed.Run("add_layer", """{"name":"Circle"}""");
        ed.Run("draw_ellipse", $$"""{"center_x":100,"center_y":100,"radius_x":50,"radius_y":50,"fill":"{{circle}}"}""");
        ed.Run("add_layer", """{"name":"Photo"}""");
        ed.Run("fill_layer", """{"color":"red"}""");
        Clip(ed, "Photo");
        return ed;
    }

    static Layer Named(Editor ed, string name) => ed.Doc!.Layers.First(l => l.Name == name);
    static void Clip(Editor ed, string name, bool on = true) => ed.Run("set_layer_clipping", $$"""{"layer_id":"{{Named(ed, name).Id}}","clipped":{{(on ? "true" : "false")}}}""");

    static (int R, int G, int B, int A) At(Editor ed, int x, int y)
    {
        var p = ed.Doc!.Composite().Pixel(x, y);
        return (p.R, p.G, p.B, p.A);
    }

    static readonly (int, int, int, int) red = (255, 0, 0, 255), white = (255, 255, 255, 255), blue = (0, 0, 255, 255);

    [Fact]
    public void Shows_only_on_the_layer_below()
    {
        var ed = Circle();
        Assert.Equal((red, white), (At(ed, 100, 100), At(ed, 20, 20)));
        Clip(ed, "Photo", false);
        Assert.Equal(red, At(ed, 20, 20));
        ed.Undo();
        Assert.Equal(white, At(ed, 20, 20));
    }

    [Fact]
    public void Soft_edges_stay_exactly_as_they_were()
    {
        // The same circle painted red itself has to look the same as red clipped to a circle.
        var clipped = Circle();
        var painted = Support.NewPicture(200, 200);
        painted.Run("add_layer");
        painted.Run("draw_ellipse", """{"center_x":100,"center_y":100,"radius_x":50,"radius_y":50,"fill":"red"}""");
        Assert.True(Support.Compare(painted.Doc!.Composite(), clipped.Doc!.Composite()).Max <= 1);
    }

    [Fact]
    public void Several_share_a_layer_and_follow_when_it_is_hidden_or_see_through()
    {
        var ed = Circle();
        ed.Run("add_layer", """{"name":"Half"}""");
        ed.Run("draw_rectangle", """{"x":100,"y":0,"width":100,"height":200,"fill":"lime"}""");
        Clip(ed, "Half");
        Assert.Equal((red, (0, 255, 0, 255), white), (At(ed, 80, 100), At(ed, 120, 100), At(ed, 190, 100)));
        Named(ed, "Circle").Opacity = 0.5;
        Assert.InRange(At(ed, 80, 100).G, 126, 129);
        Named(ed, "Circle").Visible = false;
        Assert.Equal(white, At(ed, 100, 100));
    }

    [Fact]
    public void An_adjustment_can_change_only_one_layer()
    {
        var ed = Circle();
        ed.Run("add_adjustment_layer", """{"adjustment":"invert_colors"}""");
        Assert.Equal(((0, 255, 255, 255), (0, 0, 0, 255)), (At(ed, 100, 100), At(ed, 20, 20))); // the whole picture
        Clip(ed, ed.Doc!.ActiveLayer.Name);
        Assert.Equal(((0, 255, 255, 255), white), (At(ed, 100, 100), At(ed, 20, 20)));
    }

    [Fact]
    public void The_shadow_and_outline_of_the_layer_below_stay_outside()
    {
        var ed = Circle();
        ed.Run("set_layer_effects", $$"""{"layer_id":"{{Named(ed, "Circle").Id}}","outline_width":10,"outline_color":"black"}""");
        Assert.Equal((red, (0, 0, 0, 255), white), (At(ed, 100, 100), At(ed, 155, 100), At(ed, 170, 100)));
        // Zoomed out, drawn from the small copies, it is the same.
        var small = Compositor.Small(ed.Doc!, 3, 100);
        Assert.Equal((255, 0), (small.Pixel(50, 50).R, small.Pixel(77, 50).R));
        // And after painting on the layer below, too.
        ed.Run("draw_ellipse", $$"""{"center_x":30,"center_y":30,"radius_x":15,"radius_y":15,"fill":"blue","layer_id":"{{Named(ed, "Circle").Id}}"}""");
        Assert.Equal(red, At(ed, 30, 30));
        Assert.Equal(255, Compositor.Small(ed.Doc!, 3, 100).Pixel(15, 15).R);
    }

    [Fact]
    public void Merging_keeps_the_look()
    {
        foreach (bool dressed in new[] { false, true })
        {
            var ed = Circle();
            if (dressed) ed.Run("set_layer_effects", $$"""{"layer_id":"{{Named(ed, "Circle").Id}}","outline_width":10,"outline_color":"black"}""");
            var before = ed.Doc!.Composite();
            ed.Run("merge_down", $$"""{"layer_id":"{{Named(ed, "Photo").Id}}"}""");
            Assert.Equal(2, ed.Doc.Layers.Count);
            Assert.True(Support.Compare(before, ed.Doc.Composite()).Max <= 1, dressed ? "with an outline" : "plain");
            if (dressed) continue;
            ed.Undo();
            Assert.Equal(0, Support.Compare(before, ed.Doc.Composite()).Max);
        }
        var over = Circle();
        over.Run("add_layer", """{"name":"Top"}""");
        Assert.Contains("clipped", Assert.Throws<CommandException>(() => over.Run("merge_down", $$"""{"layer_id":"{{Named(over, "Top").Id}}"}""")).Message);
    }

    [Fact]
    public void Moving_in_and_out_of_clipped_layers()
    {
        var ed = Circle();
        ed.Run("add_layer", """{"name":"Other"}""");
        ed.Run("move_layer_in_stack", $$"""{"layer_id":"{{Named(ed, "Photo").Id}}","direction":"up"}""");
        Assert.False(Named(ed, "Photo").Clipped); // over another layer it is whole again
        ed.Undo();
        Assert.True(Named(ed, "Photo").Clipped);
        ed.Run("move_layer_in_stack", $$"""{"layer_id":"{{Named(ed, "Other").Id}}","direction":"down"}""");
        Assert.True(Named(ed, "Other").Clipped); // between the circle and the photo it joins them
        ed.Run("select_layer", $$"""{"layer_id":"{{Named(ed, "Circle").Id}}"}""");
        ed.Run("add_layer", """{"name":"New"}""");
        Assert.True(Named(ed, "New").Clipped);
        Assert.Equal((red, white), (At(ed, 100, 100), At(ed, 20, 20)));
    }

    [Fact]
    public void Explains_when_there_is_nothing_to_clip_to()
    {
        var ed = Support.NewPicture();
        Assert.Contains("no layer below", Assert.Throws<CommandException>(() => Clip(ed, "Background")).Message);
        ed.Run("add_adjustment_layer", """{"adjustment":"invert_colors"}""");
        ed.Run("add_layer", """{"name":"Top"}""");
        Assert.Contains("adjustment", Assert.Throws<CommandException>(() => Clip(ed, "Top")).Message);
        // Left over from before, such as after deleting layers: shown whole, never lost.
        Named(ed, "Top").Clipped = true;
        ed.Run("fill_layer", """{"color":"red"}""");
        Assert.Equal(red, At(ed, 5, 5));
        // A second one over it is whole too, and not cut to the first.
        ed.Run("clear_layer");
        ed.Run("add_layer", """{"name":"Last"}""");
        Named(ed, "Last").Clipped = true;
        ed.Run("fill_layer", """{"color":"blue"}""");
        Assert.Null(Compositor.BaseOf(ed.Doc!.Layers, Named(ed, "Last")));
        Assert.Equal(blue, At(ed, 5, 5));
    }

    [Fact]
    public void Is_kept_in_projects_and_copies_and_can_be_clicked_only_where_it_shows()
    {
        var ed = Circle();
        var again = ProjectFile.Read(ProjectFile.Write(ed.Doc!), "x");
        Assert.True(again.Layers[2].Clipped);
        Assert.Equal(0, Support.Compare(ed.Doc!.Composite(), again.Composite()).Max);
        Assert.True(Named(ed, "Photo").Copy().Clipped);
        Assert.Equal(("Photo", "Background"), (ed.LayerAt(100, 100)!.Name, ed.LayerAt(10, 10)!.Name));
    }

    [Theory]
    [InlineData("multiply")]
    [InlineData("screen")]
    public void Parts_drawn_on_their_own_match_the_whole(string mode)
    {
        // The window redraws small parts while you paint. Their borders must not show.
        var ed = Circle("#8040c0");
        ed.Run("set_layer_blend_mode", $$"""{"layer_id":"{{Named(ed, "Photo").Id}}","blend_mode":"{{mode}}"}""");
        ed.Run("set_layer_effects", $$"""{"layer_id":"{{Named(ed, "Circle").Id}}","shadow_distance":8,"shadow_softness":6}""");
        var scene = Compositor.Scene(ed.Doc!.Layers);
        var whole = new Raster(150, 150);
        Compositor.Draw(scene, whole, whole.Bounds(), 0.75);
        var parts = new Raster(150, 150);
        for (int y = 0; y < 150; y += 37)
            for (int x = 0; x < 150; x += 41) Compositor.Draw(scene, parts, new IntRect(x, y, 41, 37), 0.75);
        Assert.True(Support.Compare(whole, parts).Max <= 2);
    }
}
