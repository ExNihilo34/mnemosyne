using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>Adjustment layers: they look like the change made for good, but the picture below stays as it was.</summary>
public class AdjustmentTests
{
    const string Sky = """{"type":"linear","start":[0,0],"end":[120,90],"stops":[{"offset":0,"color":"#204080"},{"offset":1,"color":"#ffcc33"}]}""";

    static Editor Photo(int w = 120, int h = 90)
    {
        var ed = Support.NewPicture(w, h);
        ed.Run("draw_gradient", Sky);
        ed.Run("draw_ellipse", """{"center_x":60,"center_y":45,"radius_x":30,"radius_y":20,"fill":"#cc2200"}""");
        return ed;
    }

    public static TheoryData<string, string> Every => new()
    {
        { "adjust_light_color", """{"exposure":30,"contrast":20,"highlights":-40,"shadows":50,"warmth":30,"tint":-10,"vibrance":40}""" },
        { "adjust_levels", """{"black":20,"white":220,"gamma":1.4}""" }, { "adjust_levels", """{"black":30,"channel":"red"}""" },
        { "adjust_curves", """{"points":[[0,20],[120,160],[255,240]]}""" }, { "adjust_brightness_contrast", """{"brightness":25,"contrast":-30}""" },
        { "adjust_hue_saturation", """{"hue":80,"saturation":20,"lightness":-10}""" }, { "desaturate", "{}" }, { "invert_colors", "{}" },
        { "adjust_posterize", """{"levels":4}""" }, { "adjust_threshold", """{"level":120}""" },
    };

    static void Add(Editor ed, string command, string settings) => ed.Run("add_adjustment_layer", $$"""{"adjustment":"{{command}}","settings":{{settings}}}""");

    [Theory, MemberData(nameof(Every))]
    public void Looks_the_same_as_the_change_made_for_good(string command, string settings)
    {
        var (forGood, layer) = (Photo(), Photo());
        var before = layer.Doc!.ActiveLayer.Pixels.Clone();
        forGood.Run(command, settings);
        Add(layer, command, settings);
        var (_, _, most) = Support.Compare(forGood.Doc!.Composite(), layer.Doc!.Composite());
        Assert.True(most <= 1, $"off by {most}");
        Assert.Equal(before.Data, layer.Doc.Layers[0].Pixels.Data); // the picture itself is untouched
        Assert.True(layer.Doc.Layers[1].Pixels.IsEmpty());
        layer.Run("delete_layer");
        Assert.Equal(before.Data, layer.Doc.Composite().Data);
    }

    [Fact]
    public void Merging_down_and_flattening_look_the_same_as_before()
    {
        foreach (string how in new[] { "merge_down", "flatten_image" })
        {
            var ed = Photo();
            ed.Run("select_ellipse", """{"x":20,"y":10,"width":60,"height":60,"feather":5}""");
            Add(ed, "adjust_hue_saturation", """{"hue":120}""");
            ed.Run("set_layer_opacity", $$"""{"layer_id":"{{ed.Doc!.ActiveLayerId}}","opacity":0.6}""");
            ed.Run("set_layer_blend_mode", $$"""{"layer_id":"{{ed.Doc.ActiveLayerId}}","blend_mode":"multiply"}""");
            var before = ed.Doc.Composite();
            ed.Run(how);
            Assert.Single(ed.Doc.Layers);
            Assert.Equal(before.Data, ed.Doc.Composite().Data);
        }
    }

    [Fact]
    public void A_selection_becomes_the_mask()
    {
        var ed = Photo();
        var was = ed.Doc!.Composite();
        ed.Run("select_rectangle", """{"x":0,"y":0,"width":50,"height":90}""");
        Add(ed, "invert_colors", "{}");
        Assert.Null(ed.Doc.Selection);
        Assert.NotNull(ed.Doc.ActiveLayer.Mask);
        var now = ed.Doc.Composite();
        Assert.Equal(was.Pixel(80, 40), now.Pixel(80, 40));
        Assert.Equal(255 - was.Pixel(20, 40).R, now.Pixel(20, 40).R);
        ed.Undo();
        Assert.NotNull(ed.Doc.Selection); // one step takes back all of it
        Assert.Single(ed.Doc.Layers);
    }

    [Fact]
    public void Only_layers_below_change_and_see_through_places_stay_see_through()
    {
        var ed = Support.NewPicture(60, 40, "transparent");
        ed.Run("draw_rectangle", """{"x":0,"y":0,"width":30,"height":40,"fill":"#ff000080"}""");
        Add(ed, "invert_colors", "{}");
        ed.Run("add_layer");
        ed.Run("draw_rectangle", """{"x":20,"y":0,"width":10,"height":40,"fill":"#ff0000"}""");
        var c = ed.Doc!.Composite();
        Assert.Equal((0, 255, 255, 128), c.Pixel(5, 5));
        Assert.Equal((255, 0, 0, 255), c.Pixel(25, 5));
        Assert.Equal(0, c.Pixel(50, 5).A);
    }

    [Fact]
    public void Trying_settings_is_one_step_and_other_work_keeps_it()
    {
        var ed = Photo();
        Add(ed, "adjust_light_color", "{}");
        var l = ed.Doc!.ActiveLayer;
        int steps = ed.History.Done.Count;
        for (int i = 1; i <= 20; i++) ed.TryAdjustment(l, l.Adjustment!.With(new JsonObject { ["exposure"] = i }));
        Assert.Equal(steps, ed.History.Done.Count);
        ed.Run("add_layer"); // anything else keeps it first
        Assert.Equal(steps + 2, ed.History.Done.Count);
        ed.Undo();
        Assert.Equal(20, l.Adjustment!.Settings["exposure"]!.GetValue<double>());
        ed.Undo();
        Assert.Equal(0, l.Adjustment!.Settings["exposure"]?.GetValue<double>() ?? 0);
        // Trying something and going back to where it was is no step at all.
        ed.TryAdjustment(l, l.Adjustment!.With(new JsonObject { ["exposure"] = 5 }));
        ed.TryAdjustment(l, l.Adjustment!.With(new JsonObject { ["exposure"] = 0 }));
        ed.KeepAdjustment();
        Assert.Equal(steps, ed.History.Done.Count);
        // Undo while still trying takes back just the try.
        ed.TryAdjustment(l, l.Adjustment!.With(new JsonObject { ["exposure"] = 9 }));
        ed.Undo();
        Assert.Equal(0, l.Adjustment!.Settings["exposure"]?.GetValue<double>() ?? 0);
        Assert.Equal(steps, ed.History.Done.Count);
    }

    [Fact]
    public void Kept_in_a_project_and_older_versions_can_still_open_projects_without_them()
    {
        var ed = Photo();
        string plain = Encoding.UTF8.GetString(Save(ed.Doc!));
        Assert.Equal(1, JsonNode.Parse(plain)!["version"]!.GetValue<int>());
        ed.Run("select_rectangle", """{"x":0,"y":0,"width":50,"height":90}""");
        Add(ed, "adjust_curves", """{"points":[[0,20],[120,160],[255,240]],"channel":"blue"}""");
        ed.Run("set_layer_opacity", $$"""{"layer_id":"{{ed.Doc!.ActiveLayerId}}","opacity":0.7}""");
        byte[] file = Save(ed.Doc);
        Assert.Equal(2, JsonNode.Parse(Encoding.UTF8.GetString(file))!["version"]!.GetValue<int>());
        var again = ProjectFile.Read(file, "again");
        Assert.Equal(ed.Doc.Layers[1].Adjustment!.Key, again.Layers[1].Adjustment!.Key);
        Assert.Equal(ed.Doc.Composite().Data, again.Composite().Data);
        // It can still be changed after opening it again.
        var next = new Editor();
        next.Open(again);
        next.Run("edit_adjustment_layer", $$"""{"layer_id":"{{again.Layers[1].Id}}","settings":{"channel":"rgb"} }""");
        Assert.Equal(3, next.Doc!.Layers[1].Adjustment!.Settings["points"]!.AsArray().Count);
    }

    static byte[] Save(ImageDocument d) => ProjectFile.Write(d);

    [Theory]
    [InlineData("add_adjustment_layer", """{"adjustment":"adjust_threshold","settings":{"exposure":4}}""")]
    [InlineData("add_adjustment_layer", """{"adjustment":"adjust_posterize","settings":{"levels":9999}}""")]
    [InlineData("edit_adjustment_layer", """{"settings":{"exposure":4}}""")]
    [InlineData("add_adjustment_layer", """{"adjustment":"filter_gaussian_blur"}""")]
    public void Wrong_settings_are_refused_in_plain_words(string command, string args)
    {
        var ed = Photo();
        string before = EngineTests.State(ed);
        Assert.NotEmpty(Assert.Throws<CommandException>(() => ed.Run(command, args)).Message);
        Assert.Equal(before, EngineTests.State(ed));
    }

    [Fact]
    public void Work_that_needs_pixels_is_refused_and_painting_goes_to_the_mask()
    {
        var ed = Photo();
        Add(ed, "invert_colors", "{}");
        string before = EngineTests.State(ed);
        foreach (var (command, args) in new[] { ("fill_layer", """{"color":"red"}"""), ("brush_stroke", """{"points":[[5,5]],"size":9}"""), ("filter_gaussian_blur", """{"radius":3}"""), ("set_layer_effects", """{"outline_width":4}"""), ("layer_via_copy", "{}"), ("remove_background", "{}"), ("draw_text", """{"text":"a","x":1,"y":1}"""), ("move_layer", """{"dx":4,"dy":4}""") })
        {
            Assert.Throws<CommandException>(() => ed.Run(command, args));
            Assert.Equal(before, EngineTests.State(ed));
        }
        ed.Run("add_layer_mask");
        var was = ed.Doc!.Layers[0].Pixels.Pixel(60, 45);
        ed.Run("brush_stroke", """{"points":[[60,45]],"size":20,"color":"black","hardness":1}""");
        Assert.Equal(was, ed.Doc.Composite().Pixel(60, 45)); // hidden there, so the old color is back
    }

    [Fact]
    public void Turning_and_cropping_keep_the_adjustment()
    {
        var ed = Photo();
        ed.Run("select_rectangle", """{"x":0,"y":0,"width":50,"height":90}""");
        Add(ed, "invert_colors", "{}");
        var look = ed.Doc!.Composite();
        ed.Run("rotate_image", """{"degrees":90}""");
        Assert.NotNull(ed.Doc.Layers[1].Adjustment);
        ed.Run("rotate_image", """{"degrees":270}""");
        Assert.Equal(look.Data, ed.Doc.Composite().Data);
        ed.Run("crop_image", """{"x":30,"y":20,"width":60,"height":40}""");
        Assert.Equal(look.Part(new IntRect(30, 20, 60, 40)).Data, ed.Doc.Composite().Data);
    }

    [Fact]
    public void A_part_of_the_picture_looks_like_the_same_part_of_the_whole()
    {
        var ed = Photo(400, 300);
        ed.Run("select_ellipse", """{"x":50,"y":50,"width":200,"height":150,"feather":20}""");
        Add(ed, "adjust_light_color", """{"exposure":40,"warmth":50}""");
        var part = new IntRect(70, 60, 130, 90);
        Assert.Equal(ed.Doc!.Composite().Part(part).Data, ed.Doc.Composite(part).Data);
    }

    [Fact]
    public void Drawing_a_big_window_with_an_adjustment_is_quick_enough_for_a_slider()
    {
        var ed = Photo(6000, 4000);
        Add(ed, "adjust_light_color", """{"exposure":40,"warmth":50}""");
        var screen = new Raster(3000, 1300); // what a 3440 wide window shows
        var times = new List<double>();
        for (int i = 0; i < 12; i++)
        {
            var w = Stopwatch.StartNew();
            Compositor.Draw(Compositor.Scene(ed.Doc!.Layers, 1), screen, screen.Bounds(), 0.5);
            if (i >= 2) times.Add(w.Elapsed.TotalMilliseconds); // the first ones make the smaller copies
        }
        times.Sort();
        Console.WriteLine($"3000 x 1300 with Light and Color: median {times[5]:0.0} ms, {times[0]:0.0} to {times[^1]:0.0}, 10 times");
        Assert.True(times[5] < 200, $"median {times[5]:0} ms");
    }
}
