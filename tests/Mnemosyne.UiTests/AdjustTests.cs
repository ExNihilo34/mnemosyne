namespace Mnemosyne.UiTests;

/// <summary>The Adjust panel: looks and adjustments that can be changed at any time.</summary>
public class AdjustTests
{
    static Driver Start((int, int)? size = null)
    {
        var app = new Driver(size: size ?? (1366, 768));
        app.NewImage(600, 400);
        app.Press("Ctrl+1");
        app.Click("swatch-fg");
        app.Set("color-hex", "#3060c0");
        app.Click("dialog-ok");
        app.Click("swatch-bg");
        app.Set("color-hex", "#ffcc33");
        app.Click("dialog-ok");
        app.Press("G");
        app.Drag([(0, 0), (599, 399)]);
        app.WaitStatus("Done");
        return app;
    }

    static void Tab(Driver app, string which)
    {
        if (app.Has("tab-" + which)) app.Click("tab-" + which); // on a very wide screen both are there, without tabs
    }

    [UiFact]
    public void A_look_can_be_changed_later_and_taken_away()
    {
        using var app = Start();
        string before = app.Export().At(300, 200);
        Tab(app, "adjust");
        Thread.Sleep(500);
        app.Shot("adjust-new");
        app.Click("look-warm");
        app.Find("adjust-warmth");
        Driver.Wait(() => app.Rows().Length == 2, "the new layer");
        Assert.Equal("Warm evening", app.Rows()[0].Current.Name);
        Assert.Equal("48", app.Text("adjust-warmth"));
        Thread.Sleep(500);
        app.Shot("adjust-look");
        string warm = app.Export().At(300, 200);
        Assert.NotEqual(before, warm);
        app.Set("adjust-warmth", "-60");
        Driver.Wait(() => app.LastStep.StartsWith("Change Light"), "one step for the change");
        string cold = app.Export().At(300, 200);
        Assert.NotEqual(warm, cold);
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Change Light and Color");
        Assert.Equal("48", app.Text("adjust-warmth"));
        Assert.Equal(warm, app.Export().At(300, 200));
        // Something else first, then back to it: the sliders come back with the layer.
        app.Press("Ctrl+Shift+N");
        Driver.Wait(() => app.Rows().Length == 3, "another layer");
        app.Find("add-adjust_levels");
        var r = app.Rows()[1].Current.BoundingRectangle;
        app.ClickAt(r.X + r.Width * 0.6, r.Y + r.Height / 2);
        app.Find("adjust-warmth");
        app.Click("adjust-eye");
        Driver.Wait(() => app.Export().At(300, 200) == before, "the picture without it");
        app.Click("adjust-eye");
        app.Click("adjust-delete");
        Driver.Wait(() => app.Rows().Length == 2, "it to go away");
        Assert.Equal(before, app.Export().At(300, 200));
    }

    [UiFact]
    public void Every_kind_can_be_added_and_a_slider_makes_one_step()
    {
        using var app = Start();
        Tab(app, "adjust");
        foreach (string kind in new[] { "adjust_light_color", "adjust_levels", "adjust_curves", "adjust_brightness_contrast", "adjust_hue_saturation", "desaturate", "invert_colors", "adjust_posterize", "adjust_threshold" })
        {
            string before = app.Export().At(150, 100);
            app.Menu("layer", "adjust-layer." + kind);
            app.Find("adjust-delete");
            Driver.Wait(() => app.Rows().Length == 2, "the layer for " + kind);
            Thread.Sleep(350);
            app.Shot("adjust-" + kind.Replace("adjust_", "").Replace('_', '-'));
            if (kind is "desaturate" or "invert_colors" or "adjust_posterize" or "adjust_threshold") Assert.NotEqual(before, app.Export().At(150, 100));
            app.Click("adjust-delete");
            Driver.Wait(() => app.Rows().Length == 1, "it to go away");
        }
        app.Menu("layer", "adjust-layer.adjust_hue_saturation");
        var s = app.Find("adjust-slide-hue").Current.BoundingRectangle;
        double y = s.Y + s.Height / 2;
        app.DragScreen(new(s.X + s.Width / 2, y), new(s.X + s.Width * 0.6, y), new(s.X + s.Width * 0.7, y), new(s.X + s.Width * 0.8, y));
        Driver.Wait(() => app.LastStep == "Change Hue/Saturation", "the step");
        app.Press("Ctrl+Z");
        Assert.Equal("0", app.Text("adjust-hue"));
        Driver.Wait(() => app.LastStep == "Add Hue/Saturation", "only one step");
    }

    [UiFact]
    public void Works_on_a_selected_part_and_is_kept_in_a_project()
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory("mnemosyne-adjust-").FullName, "part.mnem");
        string inside, outside;
        using (var app = Start())
        {
            var was = app.Export();
            app.Press("M");
            app.Drag([(100, 100), (300, 300)]);
            Tab(app, "adjust");
            app.Find("look-grey").SetFocus(); // scrolls to it, as the Tab key does
            app.Click("look-grey");
            Driver.Wait(() => app.Rows().Length == 2, "the layer");
            Thread.Sleep(300);
            app.Shot("adjust-part");
            var now = app.Export();
            (inside, outside) = (now.At(200, 200), now.At(500, 350));
            Assert.Equal(was.At(500, 350), outside);
            Assert.Equal((inside[1..3], inside[1..3]), (inside[3..5], inside[5..7]));
            app.Set("adjust-exposure", "20");
            app.Press("Ctrl+Shift+S"); // at once: the newest setting has to be in the file
            app.FileDialog(file);
            app.WaitStatus("Saved");
            inside = app.Export().At(200, 200);
            app.Close();
        }
        using (var app = new Driver(file: file, size: (1366, 768)))
        {
            Driver.Wait(() => app.Rows().Length == 2, "the project");
            Assert.Equal("20", app.Text("adjust-exposure"));
            Assert.Equal((inside, outside), (app.Export().At(200, 200), app.Export().At(500, 350)));
        }
        Directory.Delete(Path.GetDirectoryName(file)!, true);
    }
}
