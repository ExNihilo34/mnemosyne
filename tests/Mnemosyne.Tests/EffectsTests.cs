using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>Outlines and shadows that follow the layer.</summary>
public class EffectsTests
{
    /// <summary>A see-through picture with a red square from 40,40 to 60,60.</summary>
    static Editor Square()
    {
        var ed = Support.NewPicture(120, 100, "transparent");
        ed.Run("draw_rectangle", """{"x":40,"y":40,"width":20,"height":20,"fill":"#ff0000"}""");
        return ed;
    }

    static (byte R, byte G, byte B, byte A) See(Editor ed, int x, int y) => ed.Doc!.Composite().Pixel(x, y);

    [Fact]
    public void An_outline_goes_around_and_leaves_the_pixels_alone()
    {
        var ed = Square();
        ed.Run("set_layer_effects", """{"outline_width":5,"outline_color":"#0000ff"}""");
        Assert.Equal((255, 0, 0, 255), See(ed, 40, 50));
        Assert.Equal((0, 0, 255, 255), See(ed, 39, 50));
        Assert.Equal((0, 0, 255, 255), See(ed, 35, 50));
        Assert.Equal(0, See(ed, 34, 50).A);
        Assert.Equal((0, 0, 255, 255), See(ed, 64, 50));
        Assert.Equal(0, See(ed, 65, 50).A);
        Assert.Equal(0, See(ed, 35, 35).A); // round corners
        Assert.Equal(0, ed.Doc!.ActiveLayer.Pixels.Pixel(38, 50).A); // the layer itself has no outline in it
    }

    [Fact]
    public void A_shadow_falls_where_it_should_and_gets_softer()
    {
        var ed = Square();
        ed.Run("set_layer_effects", """{"shadow_strength":0.5,"shadow_distance":10,"shadow_angle":90,"shadow_softness":0}""");
        Assert.Equal((255, 0, 0, 255), See(ed, 50, 55));
        Assert.InRange(See(ed, 50, 65).A, 126, 129);
        Assert.Equal((0, 0, 0), (See(ed, 50, 65).R, See(ed, 50, 65).G, See(ed, 50, 65).B));
        Assert.Equal(0, See(ed, 50, 72).A);
        Assert.Equal(0, See(ed, 50, 38).A);
        ed.Run("set_layer_effects", """{"shadow_strength":0.5,"shadow_distance":10,"shadow_angle":90,"shadow_softness":8}""");
        Assert.InRange(See(ed, 50, 72).A, 5, 120);
    }

    [Fact]
    public void They_follow_every_change_exactly()
    {
        var ed = Square();
        ed.Run("set_layer_effects", """{"outline_width":3,"outline_color":"#00ff00","shadow_strength":0.8,"shadow_distance":7,"shadow_softness":6}""");
        ed.Doc!.Composite();
        ed.Doc.ActiveLayer.Mip(1);
        ed.Run("brush_stroke", """{"points":[[80,20],[100,30]],"size":6,"color":"blue"}""");
        ed.Run("erase_stroke", """{"points":[[50,30],[50,70]],"size":4}""");
        ed.Run("move_layer", """{"dx":-12,"dy":9}""");
        Same();
        ed.Undo();
        Same();
        ed.Run("add_layer_mask");
        ed.Run("select_rectangle", """{"x":0,"y":0,"width":50,"height":100}""");
        ed.Run("invert_layer_mask");
        Same();

        // What was updated piece by piece is the same as drawing everything new.
        void Same()
        {
            var l = ed.Doc!.ActiveLayer;
            var fresh = l.Copy();
            Assert.Equal(fresh.Shown.Data, l.Shown.Data);
            Assert.Equal(fresh.Mip(1).Data, l.Mip(1).Data);
        }
    }

    [Fact]
    public void Saved_in_projects_and_read_back()
    {
        var ed = Square();
        ed.Run("set_layer_effects", """{"outline_width":4,"outline_color":"#123456","shadow_strength":0.3,"shadow_color":"#654321","shadow_distance":12,"shadow_angle":200,"shadow_softness":5}""");
        var back = ProjectFile.Read(ProjectFile.Write(ed.Doc!), "back");
        Assert.Equal(ed.Doc!.ActiveLayer.Effects, back.ActiveLayer.Effects);
        Assert.Equal(ed.Doc.Composite().Data, back.Composite().Data);
    }

    [Fact]
    public void Wrong_numbers_in_a_project_file_are_put_right()
    {
        var e = new LayerEffects { OutlineWidth = 1e9, OutlineColor = "no color", ShadowStrength = double.NaN, ShadowDistance = -5, ShadowSoftness = 1e9 }.Checked();
        Assert.Equal((LayerEffects.MaxOutline, "#ffffff", 0, 0, LayerEffects.MaxSoftness), (e.OutlineWidth, e.OutlineColor, e.ShadowStrength, e.ShadowDistance, e.ShadowSoftness));
    }

    [Fact]
    public void Copies_keep_them_and_merging_makes_them_real()
    {
        var ed = Square();
        ed.Run("set_layer_effects", """{"outline_width":5,"outline_color":"#0000ff"}""");
        var before = ed.Doc!.Composite();
        ed.Run("duplicate_layer");
        Assert.NotNull(ed.Doc.ActiveLayer.Effects);
        ed.Undo();
        ed.Run("add_layer");
        ed.Run("merge_down");
        Assert.Null(ed.Doc.ActiveLayer.Effects);
        Assert.Equal((0, 0, 255, 255), ed.Doc.ActiveLayer.Pixels.Pixel(37, 50));
        Assert.Equal(before.Data, ed.Doc.Composite().Data);
        ed.Undo();
        ed.Undo();
        Assert.NotNull(ed.Doc.ActiveLayer.Effects);
        ed.Run("flatten_image");
        Assert.Equal(before.Data, ed.Doc.Composite().Data);
    }

    [Fact]
    public void Applying_a_mask_keeps_the_effects_live()
    {
        var ed = Square();
        ed.Run("set_layer_effects", """{"outline_width":5,"outline_color":"#0000ff"}""");
        ed.Run("select_rectangle", """{"x":40,"y":40,"width":10,"height":20}""");
        ed.Run("add_layer_mask");
        var before = ed.Doc!.Composite();
        Assert.Equal((0, 0, 255, 255), See(ed, 53, 50)); // the outline goes around what the mask shows
        ed.Run("remove_layer_mask", """{"apply":true}""");
        Assert.Equal(before.Data, ed.Doc.Composite().Data);
        Assert.Equal(0, ed.Doc.ActiveLayer.Pixels.Pixel(53, 50).A);
    }

    [Fact]
    public void Words_stay_editable_and_a_bigger_picture_gets_bigger_effects()
    {
        var ed = Support.NewPicture(300, 100);
        ed.Run("add_text_layer", """{"text":"Hello","x":20,"y":20,"size":40}""");
        ed.Run("set_layer_effects", """{"outline_width":4,"shadow_strength":0.5,"shadow_distance":6,"shadow_softness":8}""");
        ed.Run("edit_text_layer", $$"""{"layer_id":"{{ed.Doc!.ActiveLayerId}}","text":"Goodbye"}""");
        Assert.Equal("Goodbye", ed.Doc.ActiveLayer.Text!.Text);
        Assert.Equal(4, ed.Doc.ActiveLayer.Effects!.OutlineWidth);
        ed.Run("resize_image", """{"width":600,"height":200}""");
        var e = ed.Doc.ActiveLayer.Effects!;
        Assert.Equal((8, 12, 16), (e.OutlineWidth, e.ShadowDistance, e.ShadowSoftness));
        ed.Undo();
        Assert.Equal(4, ed.Doc.ActiveLayer.Effects!.OutlineWidth);
        ed.Run("set_layer_effects");
        Assert.Null(ed.Doc.ActiveLayer.Effects);
    }

    [Fact]
    public void A_big_picture_takes_well_under_a_few_seconds()
    {
        var ed = Support.NewPicture(4000, 3000, "transparent");
        ed.Run("draw_ellipse", """{"center_x":2000,"center_y":1500,"radius_x":1900,"radius_y":1400,"fill":"red"}""");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        ed.Run("set_layer_effects", """{"outline_width":20,"shadow_strength":0.5,"shadow_distance":40,"shadow_softness":40}""");
        ed.Doc!.Composite();
        Assert.True(clock.Elapsed.TotalSeconds < 5, clock.Elapsed.ToString());
        Console.WriteLine($"effects on 12 megapixels: {clock.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0.5, 0)]
    [InlineData(1, 30)]
    [InlineData(3, 0)]
    public void A_layer_being_resized_shows_the_outline_and_shadow_it_will_have(double zoom, double angle)
    {
        var ed = Support.NewPicture(400, 300, "transparent");
        ed.Run("draw_rectangle", """{"x":60,"y":70,"width":100,"height":60,"fill":"#cc2222"}""");
        ed.Run("set_layer_effects", """{"outline_width":8,"outline_color":"#00ff00","shadow_strength":0.8,"shadow_distance":14,"shadow_softness":6}""");
        var layer = ed.Doc!.ActiveLayer;
        var how = new Placement(1.5, 1.2, angle, 40, 20);
        var (piece, box) = ed.PieceToTransform(layer)!.Value;
        Raster Look(SceneItem item)
        {
            var to = new Raster((int)(400 * zoom), (int)(300 * zoom));
            Compositor.Draw([item], to, to.Bounds(), zoom);
            return to;
        }
        var place = SkiaSharp.SKMatrix.Concat(how.Matrix(box), SkiaSharp.SKMatrix.CreateTranslation(box.X, box.Y));
        var all = new IntRect(0, 0, (int)(400 * zoom), (int)(300 * zoom));
        var before = Look(Compositor.Dress(new SceneItem(SkiaSharp.SKBlendMode.SrcOver, 1, [new ScenePart(piece, Place: place)]), layer.Effects!, all, all, zoom, 0, 0));
        ed.Run("transform_layer", $$"""{"scale_x":1.5,"scale_y":1.2,"angle":{{angle}},"dx":40,"dy":20}""");
        var after = Look(Compositor.Item(ed.Doc.ActiveLayer));
        long far = 0;
        for (int i = 0; i < before.Data.Length; i++) if (Math.Abs(before.Data[i] - after.Data[i]) > 48) far++;
        Assert.True(far < before.Data.Length * 0.006, $"{far * 100.0 / before.Data.Length:0.00}% of the picture looks different");
        Assert.Contains(before.Data, b => b != 0);
    }
}
