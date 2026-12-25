using System.Text.Json.Nodes;
using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>Undo, the checks on commands, selections, brush strokes and layers.</summary>
public class EngineTests
{
    /// <summary>A picture with two layers, a text layer and a selection.</summary>
    internal static Editor Busy()
    {
        var ed = Support.NewPicture(120, 90);
        ed.Run("draw_gradient", """{"type":"linear","start":[0,0],"end":[120,90],"stops":[{"offset":0,"color":"#204080"},{"offset":1,"color":"#ffcc33"}]}""");
        ed.Run("add_layer", """{"name":"Shape"}""");
        ed.Run("draw_ellipse", """{"center_x":60,"center_y":45,"radius_x":30,"radius_y":20,"fill":"#cc2200aa"}""");
        ed.Run("add_text_layer", """{"text":"Hi","x":10,"y":10,"size":30}""");
        ed.Run("select_rectangle", """{"x":0,"y":0,"width":25,"height":90}""");
        ed.Run("add_layer_mask");
        ed.Run("select_layer", $$"""{"layer_id":"{{ed.Doc!.Layers[1].Id}}"}""");
        ed.Run("select_ellipse", """{"x":30,"y":20,"width":60,"height":50,"feather":4}""");
        return ed;
    }

    internal static string State(Editor ed)
    {
        var d = ed.Doc!;
        var hash = new HashCode();
        foreach (var l in d.Layers) hash.AddBytes(l.Pixels.Data);
        foreach (var l in d.Layers) hash.AddBytes(l.Mask?.Pixels.Data ?? []);
        if (d.Selection is { } s) hash.AddBytes(s.Mask.Data);
        return $"{d.Width}x{d.Height} active {d.IndexOf(d.ActiveLayerId)} " + string.Join(";", d.Layers.Select(l => $"{l.Id},{l.Name},{l.Visible},{l.Opacity},{l.BlendMode},{l.Clipped},{l.Text},{l.Mask is not null},{l.MaskOn},{l.Effects},{l.Adjustment?.Key}")) + $" lines {string.Join(",", d.Lines)} sel {d.Selection?.Bounds} {hash.ToHashCode()}";
    }

    public static TheoryData<string, string> EveryChange => new()
    {
        { "add_layer", "{}" }, { "add_adjustment_layer", """{"adjustment":"adjust_light_color","settings":{"exposure":30}}""" }, { "edit_adjustment_layer", """{"layer_id":"@adjust","settings":{"warmth":30}}""" }, { "delete_layer", "{}" }, { "duplicate_layer", "{}" }, { "layer_via_copy", "{}" }, { "layer_via_copy", """{"cut":true}""" }, { "merge_down", "{}" }, { "flatten_image", "{}" },
        { "set_layer_effects", """{"outline_width":4,"outline_color":"red","shadow_strength":0.5}""" }, { "add_layer_mask", "{}" }, { "add_layer_mask", """{"show":"outside_selection"}""" }, { "remove_layer_mask", """{"layer_id":"@text"}""" }, { "remove_layer_mask", """{"layer_id":"@text","apply":true}""" }, { "set_layer_mask", """{"layer_id":"@text","on":false}""" }, { "invert_layer_mask", """{"layer_id":"@text"}""" }, { "remove_background", """{"as_mask":true}""" },
        { "rename_layer", """{"layer_id":"@","name":"New name"}""" }, { "set_layer_visibility", """{"layer_id":"@","visible":false}""" }, { "set_layer_blend_mode", """{"layer_id":"@","blend_mode":"multiply"}""" }, { "set_layer_opacity", """{"layer_id":"@","opacity":0.4}""" },
        { "align_layer", """{"horizontal":"right","vertical":"bottom"}""" }, { "move_layer_in_stack", """{"direction":"top"}""" }, { "move_layer_in_stack", """{"direction":"bottom"}""" }, { "fill_layer", """{"color":"red"}""" }, { "clear_layer", "{}" },
        { "draw_rectangle", """{"x":5,"y":5,"width":70,"height":50,"fill":"blue","stroke":"white","corner_radius":6}""" }, { "draw_ellipse", """{"center_x":60,"center_y":45,"radius_x":20,"radius_y":25,"fill":"green"}""" },
        { "draw_line", """{"points":[[0,0],[100,80]],"width":7}""" }, { "draw_path", """{"d":"M10 10 C 40 80 80 80 110 10 Z","fill":"purple"}""" }, { "draw_gradient", """{"type":"radial","start":[60,45],"end":[110,45],"stops":[{"offset":0,"color":"white"},{"offset":1,"color":"black"}]}""" }, { "draw_text", """{"text":"Words","x":30,"y":30}""" },
        { "select_all", "{}" }, { "deselect", "{}" }, { "invert_selection", "{}" }, { "select_rectangle", """{"x":0,"y":0,"width":50,"height":50,"mode":"add"}""" }, { "select_ellipse", """{"x":0,"y":0,"width":50,"height":50}""" }, { "select_polygon", """{"points":[[0,0],[80,10],[40,80]],"mode":"subtract"}""" }, { "select_color", """{"x":60,"y":45}""" },
        { "feather_selection", """{"radius":5}""" }, { "crop_to_selection", "{}" }, { "select_subject", "{}" }, { "brush_stroke", """{"points":[[10,10],[100,80]],"size":12}""" }, { "erase_stroke", """{"points":[[50,45],[70,45]],"size":12}""" },
        { "set_layer_clipping", """{"layer_id":"@","clipped":true}""" }, { "remove_selected", "{}" }, { "change_selection", """{"grow":6,"smooth":3,"soften":2}""" }, { "select_layer_pixels", "{}" }, { "set_guides", """{"vertical":[30,60],"horizontal":[10]}""" }, { "retouch_stroke", """{"points":[[20,20],[90,60]],"effect":"darken","size":30}""" }, { "heal_area", """{"points":[[60,27]],"size":20}""" }, { "clone_stroke", """{"points":[[40,40]],"source_x":60,"source_y":45,"size":20}""" }, { "move_layer", """{"dx":7,"dy":-3}""" }, { "transform_layer", """{"scale_x":0.5,"scale_y":1.5,"angle":30,"dx":4}""" }, { "crop_image", """{"x":10,"y":10,"width":80,"height":60}""" }, { "resize_image", """{"width":60,"height":45}""" }, { "resize_canvas", """{"width":200,"height":100,"anchor":"top"}""" },
        { "rotate_image", """{"degrees":90}""" }, { "flip_image", """{"direction":"horizontal"}""" }, { "adjust_brightness_contrast", """{"brightness":30,"contrast":10}""" }, { "adjust_light_color", """{"exposure":20,"warmth":30,"vibrance":40}""" }, { "adjust_hue_saturation", """{"hue":80}""" }, { "invert_colors", "{}" }, { "desaturate", "{}" },
        { "add_text_layer", """{"text":"More","x":5,"y":5}""" }, { "edit_text_layer", """{"layer_id":"@text","text":"Changed","size":20}""" }, { "fill_area", """{"x":60,"y":45,"color":"yellow"}""" }, { "remove_background", "{}" }, { "auto_tone", "{}" },
        { "filter_gaussian_blur", """{"radius":4}""" }, { "filter_motion_blur", """{"distance":12}""" }, { "filter_sharpen", """{"amount":200}""" }, { "filter_add_noise", "{}" }, { "filter_pixelate", "{}" }, { "filter_find_edges", "{}" }, { "filter_emboss", "{}" },
        { "adjust_posterize", "{}" }, { "adjust_threshold", "{}" }, { "adjust_levels", """{"black":40,"white":200,"gamma":1.4}""" }, { "adjust_curves", """{"points":[[0,20],[128,180],[255,255]],"channel":"red"}""" },
    };

    [Theory, MemberData(nameof(EveryChange))]
    public void Every_change_can_be_undone_and_redone_exactly(string name, string json)
    {
        var ed = Busy();
        if (json.Contains("@adjust"))
        {
            ed.Run("add_adjustment_layer", """{"adjustment":"adjust_light_color"}""");
            json = json.Replace("@adjust", ed.Doc!.ActiveLayerId);
        }
        json = json.Replace("@text", ed.Doc!.Layers[2].Id).Replace("\"@\"", $"\"{ed.Doc.ActiveLayerId}\"");
        string before = State(ed);
        int steps = ed.History.Done.Count;
        ed.Run(name, json);
        string after = State(ed);
        Assert.NotEqual(before, after);
        Assert.Equal(steps + 1, ed.History.Done.Count);
        for (int i = 0; i < 2; i++)
        {
            ed.Undo();
            Assert.Equal(before, State(ed));
            ed.Redo();
            Assert.Equal(after, State(ed));
        }
    }

    [Fact]
    public void Points_far_outside_the_picture_neither_freeze_nor_change_the_stroke()
    {
        var far = Support.NewPicture(200, 100);
        far.Run("brush_stroke", """{"points":[[-900000,50],[900000,50]],"size":10,"color":"red"}""");
        Assert.Equal((255, 0, 0, 255), far.Doc!.ActiveLayer.Pixels.Pixel(0, 50));
        Assert.Equal((255, 0, 0, 255), far.Doc.ActiveLayer.Pixels.Pixel(199, 50));
        Assert.Equal((255, 255, 255, 255), far.Doc.ActiveLayer.Pixels.Pixel(100, 60));
        Assert.Contains("1000000", Assert.Throws<CommandException>(() => far.Run("brush_stroke", """{"points":[[0,0],[1e12,5]]}""")).Message);
    }

    [Fact]
    public void A_selected_part_can_be_moved_right_out_of_the_picture()
    {
        var ed = Support.NewPicture(120, 90);
        ed.Run("select_rectangle", """{"x":20,"y":60,"width":30,"height":30}""");
        string before = State(ed);
        ed.Run("move_layer", """{"dx":200,"dy":0}""");
        Assert.Equal(0, ed.Doc!.ActiveLayer.Pixels.Pixel(25, 89).A);
        ed.Undo();
        Assert.Equal(before, State(ed));
    }

    [Fact]
    public void A_step_that_breaks_halfway_is_taken_back()
    {
        var ed = Busy();
        string before = State(ed);
        int steps = ed.History.Done.Count;
        Assert.Throws<InvalidOperationException>(() => ed.History.Grouped<int>("Broken", () =>
        {
            ed.Run("fill_layer", """{"color":"red"}""");
            ed.Run("add_layer");
            throw new InvalidOperationException();
        }));
        Assert.Equal(before, State(ed));
        Assert.Equal(steps, ed.History.Done.Count);
    }

    [Fact]
    public void A_picture_copy_does_not_count_as_saving_the_layers()
    {
        var ed = Support.NewPicture(50, 40);
        ed.Run("add_layer");
        ed.MarkCombined("C:/x/copy.png", "copy.png", ed.Doc!.Changes);
        Assert.True(ed.Doc.Dirty);
        Assert.Equal("copy.png", ed.Doc.Name);
        ed.MarkSaved("C:/x/work.mnem", "work.mnem", ed.Doc.Changes);
        ed.MarkCombined("C:/x/copy.png", "copy.png", ed.Doc.Changes);
        Assert.False(ed.Doc.Dirty);
        Assert.Equal(("C:/x/work.mnem", "work.mnem"), (ed.Doc.Path, ed.Doc.Name)); // still the project
    }

    [Fact]
    public void Every_command_that_changes_something_is_in_the_undo_test()
    {
        string[] others = ["get_document_info", "select_layer", "view_canvas", "sample_color", "generate_image", "new_document"];
        var tested = EveryChange.Select(r => (string)((object[])r)[0]).ToHashSet();
        Assert.Empty(Editor.Commands.Keys.Except(tested).Except(others));
    }

    [Fact]
    public void Going_back_many_steps_returns_the_very_first_picture()
    {
        var ed = Support.NewPicture();
        string first = State(ed);
        for (int i = 0; i < 20; i++) ed.Run("brush_stroke", $$"""{"points":[[{{i * 4}},10],[50,70]],"color":"#{{i:x2}}40ff"}""");
        string last = State(ed);
        ed.GoToStep(0);
        Assert.Equal(first, State(ed));
        Assert.Equal(20, ed.History.Undone.Count);
        ed.GoToStep(20);
        Assert.Equal(last, State(ed));
    }

    [Fact]
    public void Undo_keeps_to_its_limits_but_always_keeps_the_last_step()
    {
        var h = new History();
        h.Configure(10, 1000);
        for (int i = 0; i < 30; i++) h.Record(new HistoryEntry("step " + i, () => { }, () => { }, 1));
        Assert.Equal(10, h.Done.Count);
        h.Record(new HistoryEntry("big", () => { }, () => { }, 5000));
        Assert.Equal(["big"], h.Done);
    }

    [Fact]
    public void A_group_is_one_step_and_an_empty_group_is_none()
    {
        var ed = Support.NewPicture();
        string first = State(ed);
        ed.History.BeginGroup("Together");
        ed.Run("add_layer");
        ed.Run("fill_layer", """{"color":"red"}""");
        ed.History.EndGroup();
        Assert.Equal(["Together"], ed.History.Done);
        ed.History.BeginGroup("Nothing");
        ed.History.EndGroup();
        Assert.Equal("Together", ed.Undo());
        Assert.Equal(first, State(ed));
    }

    [Theory]
    [InlineData("fill_layer", "{}", "missing required setting \"color\"")]
    [InlineData("fill_layer", """{"color":"blurple"}""", "not a color")]
    [InlineData("fill_layer", """{"color":"red","shade":1}""", "unknown setting \"shade\"")]
    [InlineData("set_layer_opacity", """{"layer_id":"x","opacity":7}""", "at most 1")]
    [InlineData("filter_gaussian_blur", """{"radius":"lots"}""", "must be a number")]
    [InlineData("resize_image", """{"width":0,"height":10}""", "at least 1")]
    [InlineData("resize_image", """{"width":16000,"height":16000}""", "megapixels")]
    [InlineData("rename_layer", """{"layer_id":"nope","name":"x"}""", "no layer with id")]
    [InlineData("draw_path", """{"d":"this is no path","fill":"red"}""", "path")]
    [InlineData("rotate_image", """{"degrees":45}""", "90")]
    [InlineData("crop_to_selection", "{}", "select")]
    [InlineData("make_coffee", "{}", "make_coffee")]
    [InlineData("draw_line", """{"points":[[0,0],"x"]}""", "points")]
    [InlineData("flip_image", """{"direction":"sideways"}""", "must be one of")]
    public void Bad_input_gives_a_clear_message_and_changes_nothing(string name, string json, string part)
    {
        var ed = Support.NewPicture();
        string before = State(ed);
        var e = Assert.Throws<CommandException>(() => ed.Run(name, json));
        Assert.Contains(part, e.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, State(ed));
        Assert.Empty(ed.History.Done);
        Assert.False(ed.Doc!.Dirty);
    }

    [Fact]
    public void Numbers_sent_as_text_by_small_local_models_are_understood()
    {
        var ed = Support.NewPicture();
        ed.Run("select_rectangle", """{"x":"10","y":"5","width":"20","height":"30"}""");
        Assert.Equal(new IntRect(10, 5, 20, 30), ed.Doc!.Selection!.Bounds);
    }

    [Fact]
    public void Edits_stay_inside_the_selection()
    {
        var ed = Support.NewPicture();
        ed.Run("select_rectangle", """{"x":20,"y":20,"width":30,"height":30}""");
        ed.Run("fill_layer", """{"color":"black"}""");
        ed.Run("brush_stroke", """{"points":[[0,35],[100,35]],"size":10,"color":"red"}""");
        var px = ed.Doc!.Layers[0].Pixels;
        for (int y = 0; y < 80; y++)
            for (int x = 0; x < 100; x++)
                Assert.Equal(x is >= 20 and < 50 && y is >= 20 and < 50, px.Row(y)[x] != 0xFFFFFFFF);
    }

    [Fact]
    public void Selections_add_subtract_and_cross()
    {
        var ed = Support.NewPicture();
        int Count() => ed.Doc!.Selection!.Mask.Data.Count(b => b == 255);
        ed.Run("select_rectangle", """{"x":0,"y":0,"width":20,"height":20}""");
        ed.Run("select_rectangle", """{"x":10,"y":0,"width":20,"height":20,"mode":"add"}""");
        Assert.Equal(600, Count());
        ed.Run("select_rectangle", """{"x":0,"y":0,"width":30,"height":10,"mode":"subtract"}""");
        Assert.Equal(300, Count());
        ed.Run("select_rectangle", """{"x":0,"y":0,"width":10,"height":80,"mode":"intersect"}""");
        Assert.Equal(new IntRect(0, 10, 10, 10), ed.Doc!.Selection!.Bounds);
        ed.Run("invert_selection");
        Assert.Equal(7900, Count());
    }

    [Fact]
    public void A_stroke_that_is_cancelled_leaves_no_trace()
    {
        var ed = Busy();
        string before = State(ed);
        int steps = ed.History.Done.Count;
        ed.BeginStroke(ed.Doc!.ActiveLayer, new StrokeSettings { Size = 30 });
        ed.AddToStroke(30, 30);
        ed.AddToStroke(80, 60);
        Assert.NotEqual(before, State(ed));
        ed.CancelStroke();
        Assert.Equal(before, State(ed));
        Assert.Equal(steps, ed.History.Done.Count);
    }

    [Fact]
    public void A_see_through_stroke_does_not_build_up_where_it_crosses_itself()
    {
        var ed = Support.NewPicture();
        ed.Run("brush_stroke", """{"points":[[10,40],[90,40],[10,40],[90,40]],"size":20,"hardness":1,"opacity":0.5,"color":"black"}""");
        Assert.InRange(ed.Doc!.Layers[0].Pixels.Row(40)[50] & 255, 126u, 129u);
    }

    [Fact]
    public void The_last_layer_can_not_be_deleted()
    {
        var ed = Support.NewPicture();
        Assert.Throws<CommandException>(() => ed.Run("delete_layer"));
        Assert.Single(ed.Doc!.Layers);
    }

    [Fact]
    public void Painting_on_words_turns_them_into_pixels_and_undo_brings_them_back()
    {
        var ed = Support.NewPicture();
        ed.Run("add_text_layer", """{"text":"Hi","x":10,"y":10}""");
        ed.Run("brush_stroke", """{"points":[[10,10]]}""");
        Assert.Null(ed.Doc!.ActiveLayer.Text);
        ed.Undo();
        Assert.Equal("Hi", ed.Doc.ActiveLayer.Text!.Text);
    }

    [Fact]
    public void Copy_and_paste_puts_the_piece_back_where_it_came_from()
    {
        var ed = Support.NewPicture();
        ed.Run("draw_rectangle", """{"x":30,"y":20,"width":10,"height":10,"fill":"red"}""");
        ed.Run("select_rectangle", """{"x":25,"y":15,"width":20,"height":20}""");
        var piece = ed.CopyPiece(cut: true);
        Assert.Equal((20, 20), (piece.Width, piece.Height));
        Assert.Equal(0u, ed.Doc!.Layers[0].Pixels.Row(25)[35]);
        ed.PasteAsLayer(piece);
        Assert.Equal(2, ed.Doc.Layers.Count);
        Assert.Equal(0xFFFF0000, ed.Doc.ActiveLayer.Pixels.Row(25)[35]);
    }

    [Fact]
    public async Task Big_edits_run_in_the_background_and_a_second_one_is_refused_meanwhile()
    {
        var ed = Support.NewPicture(3000, 2000);
        ed.Run("draw_rectangle", """{"x":500,"y":500,"width":900,"height":900,"fill":"red"}""");
        var work = ed.ExecuteAsync("filter_gaussian_blur", new JsonObject { ["radius"] = 20 });
        Assert.True(ed.Busy);
        await Assert.ThrowsAsync<CommandException>(() => ed.ExecuteAsync("invert_colors", new JsonObject()));
        await work;
        Assert.False(ed.Busy);
        Assert.Equal(["Rectangle", "Gaussian Blur"], ed.History.Done);
    }

    [Fact]
    public void Painting_on_text_can_get_a_layer_of_its_own()
    {
        var ed = Support.NewPicture(100, 80);
        ed.Run("add_text_layer", """{"text":"Hi","x":10,"y":10,"size":30}""");
        var words = ed.Doc!.ActiveLayer;
        string before = State(ed);
        int steps = ed.History.Done.Count;
        var brush = new StrokeSettings { Kind = StrokeKind.Paint, Size = 20, Hardness = 1, Opacity = 1, Color = CssColor.Parse("#ff0000") };

        ed.BeginStroke(words, brush, onNewLayer: true);
        ed.AddToStroke(50, 40);
        ed.CancelStroke();
        Assert.Equal(before, State(ed));

        ed.BeginStroke(words, brush, onNewLayer: true);
        ed.AddToStroke(-500, -500); // nothing painted
        ed.EndStroke("Brush");
        Assert.Equal(before, State(ed));
        Assert.Equal(steps, ed.History.Done.Count);

        ed.BeginStroke(words, brush, onNewLayer: true);
        ed.AddToStroke(50, 40);
        ed.EndStroke("Brush");
        Assert.Equal(3, ed.Doc.Layers.Count);
        Assert.Equal(2, ed.Doc.IndexOf(ed.Doc.ActiveLayerId)); // right above the words
        Assert.Equal("Hi", words.Text!.Text);
        string after = State(ed);
        Assert.Equal(steps + 1, ed.History.Done.Count);
        ed.Undo();
        Assert.Equal(before, State(ed));
        ed.Redo();
        Assert.Equal(after, State(ed));
    }

    [Fact]
    public void It_says_when_words_become_pixels()
    {
        var ed = Support.NewPicture(100, 80);
        var told = new List<string>();
        ed.WordsBecamePixels += l => told.Add(l.Name);
        ed.Run("add_text_layer", """{"text":"Hi","x":10,"y":10,"size":30}""");
        ed.Run("filter_gaussian_blur", """{"radius":4}""");
        Assert.Single(told);
        ed.Undo();
        ed.Redo();
        ed.Run("invert_colors", "{}"); // already pixels now
        Assert.Single(told);
    }

    [Fact]
    public async Task Waiting_for_slow_work_ends_with_a_whole_picture()
    {
        var ed = Support.NewPicture(100, 80);
        Assert.True(ed.WaitForWork(TimeSpan.Zero));
        using var mayEnd = new ManualResetEventSlim(); // so it is surely still working, however busy the computer is
        var slow = ed.InBackground("Something slow", () => { mayEnd.Wait(); return 5; });
        Assert.False(ed.WaitForWork(TimeSpan.FromMilliseconds(20)));
        mayEnd.Set();
        Assert.True(ed.WaitForWork(TimeSpan.FromSeconds(5)));
        Assert.Equal(5, await slow);
        var broken = ed.InBackground<int>("Something broken", () => { Thread.Sleep(50); throw new CommandException("no"); });
        Assert.True(ed.WaitForWork(TimeSpan.FromSeconds(5)));
        await Assert.ThrowsAsync<CommandException>(() => broken);
    }
}
