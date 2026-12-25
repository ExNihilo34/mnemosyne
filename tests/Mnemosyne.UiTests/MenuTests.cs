namespace Mnemosyne.UiTests;

/// <summary>Every menu item, used from the menu or with its keys, and every dialog.</summary>
public class MenuTests
{
    /// <summary>A picture with colors, shapes and two layers to work on.</summary>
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
        app.Press("Ctrl+Shift+N");
        app.Press("U");
        app.Drag([(200, 100), (400, 300)]);
        return app;
    }

    [UiFact]
    public void Light_and_color_with_a_look()
    {
        using var app = Start();
        app.Press("Ctrl+Shift+A");
        app.Choose("field-look", "Warm evening");
        Assert.Equal("48", app.Text("field-warmth"));
        app.Set("field-warmth", "60");
        app.Shot("light-color");
        app.Set("field-exposure", "150"); // too much
        app.Press("Enter");
        app.Find("dialog-ok"); // still open, says what is allowed
        app.Click("dialog-reset");
        Assert.Equal("0", app.Text("field-warmth"));
        app.Set("field-vibrance", "-100");
        app.Press("Enter");
        app.WaitStatus("Done: Light and Color");
        string grey = app.Export().At(300, 200);
        Assert.Equal((grey[1..3], grey[1..3]), (grey[3..5], grey[5..7]));
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Light and Color");
    }

    [UiFact]
    public void Adjustments_show_on_the_picture_and_can_be_cancelled()
    {
        using var app = Start();
        app.Press("Ctrl+[");
        app.Press("Ctrl+]");
        app.Press("Ctrl+E"); // merge down
        app.WaitStatus("", 1);
        string before = app.Export().At(300, 200);
        foreach (var (menu, id, title) in new[]
        {
            ("image", "adjust.lightColor", "light-color"), ("image", "adjust.levels", "levels"), ("image", "adjust.curves", "curves"), ("image", "adjust.brightnessContrast", "brightness"), ("image", "adjust.hueSaturation", "hue"), ("image", "adjust.posterize", "posterize"), ("image", "adjust.threshold", "threshold"),
            ("image", "image.removeBackground", "remove-background"), ("filter", "filter.blur", "blur"), ("filter", "filter.motionBlur", "motion-blur"), ("filter", "filter.sharpen", "sharpen"), ("filter", "filter.noise", "noise"), ("filter", "filter.pixelate", "mosaic"),
        })
        {
            app.Menu(menu, id);
            app.Shot("dialog-" + title);
            app.Click("dialog-cancel");
            Driver.Wait(() => !app.Has("dialog-cancel"), "the dialog to close");
        }
        Assert.Equal(before, app.Export().At(300, 200));
        // Now for real, with the keyboard.
        app.Press("Ctrl+U");
        app.Set("field-hue", "180");
        app.Shot("hue-preview");
        app.Click("field-preview");
        app.Click("dialog-reset");
        app.Set("field-hue", "120");
        app.Press("Enter");
        Driver.Wait(() => !app.Has("dialog-ok"), "the dialog to close");
        Assert.NotEqual(before, app.Export().At(300, 200));
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Hue/Saturation");
        app.Press("Ctrl+L");
        app.Set("field-black", "300");
        app.Press("Enter");
        app.Shot("form-problem");
        app.Set("field-black", "250");
        app.Set("field-white", "10");
        app.Press("Enter");
        Driver.Wait(() => !app.Has("dialog-ok"), "the dialog to close");
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Levels");
        app.Press("Ctrl+M");
        var r = app.Find("curve").Current.BoundingRectangle;
        app.DragScreen(new(r.X + r.Width / 2, r.Y + r.Height / 2), new(r.X + r.Width / 2, r.Y + r.Height / 4));
        app.Shot("curve-drawn");
        app.Click("dialog-ok");
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Curves");
        Assert.Equal(before, app.Export().At(300, 200));
    }

    [UiFact]
    public void Commands_that_need_no_dialog()
    {
        using var app = Start();
        string Label(string id)
        {
            app.Press("Ctrl+Z");
            Driver.Wait(() => app.Status.StartsWith("Undid"), id + " to be undone, status: " + app.Status);
            string s = app.Status;
            app.Press("Ctrl+Y");
            Driver.Wait(() => app.Status.StartsWith("Redid"), "redo");
            return s;
        }
        var labels = new List<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var (menu, id) in new[]
        {
            ("image", "adjust.invert"), ("image", "adjust.desaturate"), ("image", "image.autoTone"), ("filter", "filter.edges"), ("filter", "filter.emboss"), ("image", "image.rotate90"), ("image", "image.rotate180"), ("image", "image.rotate270"), ("image", "image.flipH"), ("image", "image.flipV"),
            ("layer", "layer.duplicate"), ("layer", "layer.down"), ("layer", "layer.up"), ("layer", "layer.bottom"), ("layer", "layer.top"), ("select", "select.subject"), ("select", "select.inverse"), ("layer", "layer.viaCopy"), ("layer", "layer.viaCut"), ("select", "select.all"), ("select", "select.none"),
            ("layer", "layer.delete"), ("layer", "layer.mergeDown"), ("layer", "layer.flatten"),
        })
        {
            app.Menu(menu, id);
            if (id is "layer.down" or "layer.bottom" or "layer.viaCopy") Thread.Sleep(100);
            labels.Add(id + ": " + Label(id));
            Console.WriteLine($"{clock.Elapsed.TotalSeconds:0.0} s: {id}");
        }
        Assert.Equal(24, labels.Count);
        app.Press("Ctrl+Alt+Z");
        app.Shot("undo-history");
        app.Press("Esc");
    }

    [UiFact]
    public void Sizes_selection_and_view()
    {
        using var app = Start();
        app.Press("Ctrl+Alt+I");
        app.Set("field-width", "300");
        Assert.Equal("200", app.Text("field-height")); // proportions kept
        app.Shot("dialog-image-size");
        app.Click("dialog-ok");
        Driver.Wait(() => app.Text("status-size").StartsWith("300 x 200"), "the new size");
        app.Press("Ctrl+Alt+C");
        app.Set("field-width", "500");
        app.Choose("field-anchor", "Top left");
        app.Shot("dialog-canvas-size");
        app.Click("dialog-ok");
        Driver.Wait(() => app.Text("status-size").StartsWith("500 x 200"), "the new canvas");
        app.Press("Ctrl+1");
        app.Press("M");
        app.Drag([(50, 50), (250, 150)]);
        app.Press("Shift+F6");
        app.Set("field-radius", "8");
        app.Press("Enter");
        app.Shot("feathered");
        app.Menu("select", "select.crop");
        app.Press("Ctrl+-");
        app.Press("Ctrl+=");
        app.Press("Ctrl+0");
        app.Press("Ctrl+,");
        app.Shot("dialog-preferences");
        app.Set("field-steps", "200");
        app.Choose("field-minutes", "Every 2 minutes");
        app.Click("dialog-save");
        app.WaitStatus("Preferences saved");
        Assert.Contains("200", File.ReadAllText(Path.Combine(app.Folder, "settings-v2.json")));
        app.Click("menu-image");
        app.Shot("menu-image");
        app.Press("Esc");
        app.Press("Esc");
        app.Press("F1");
        app.Shot("help-start");
        app.Press("Esc");
        app.Press("Ctrl+F1");
        app.Shot("help-shortcuts");
        app.Press("Esc");
        app.Menu("help", "help.about");
        app.Shot("about");
        app.Click("dialog-view-licence");
        app.Shot("licence");
        app.Press("Esc");
    }

    [UiFact]
    public void Layers_panel()
    {
        using var app = Start();
        app.Press("F2");
        app.Type("My shape\n");
        app.Click("layer-duplicate");
        app.Choose("layer-blend", "Multiply");
        app.Set("layer-opacity", "50");
        app.Press("Enter");
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid");
        app.Press("Ctrl+Y");
        app.Shot("layers");
        app.Click("layer-down");
        app.Click("layer-up");
        app.Click("layer-delete");
        app.Click("layer-add");
        Assert.True(app.Has("status"));
        app.Press("X");
        app.Click("swap-colors");
        app.Press("D");
        // Copy a selected piece and paste it.
        app.Press("Ctrl+E");
        app.Press("M");
        app.Drag([(200, 100), (300, 200)]);
        app.Press("Ctrl+C");
        app.WaitStatus("Copied");
        app.Press("Ctrl+V");
        app.WaitStatus("Pasted as a new layer");
        app.Press("Ctrl+Z");
        app.Press("Ctrl+X");
        app.WaitStatus("Cut to the clipboard");
        app.Shot("cut");
        var p = app.Export();
        Assert.Equal((600, 400), (p.Width, p.Height));
    }

    [UiFact]
    public void Layers_can_be_dragged_and_right_clicked()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(600, 400);
        app.Press("Ctrl+Shift+N");
        app.Press("Ctrl+Shift+N");
        string[] Names() => app.Rows().Select(r => r.Current.Name).ToArray();
        System.Windows.Point Middle(int row)
        {
            var r = app.Rows()[row].Current.BoundingRectangle;
            return new System.Windows.Point(r.X + r.Width * 0.6, r.Y + r.Height / 2);
        }
        Driver.Wait(() => Names().Length == 3, "three layers");
        Assert.Equal(["Layer 2", "Layer 1", "Background"], Names());

        // The top layer goes below the others.
        var below = Middle(2);
        app.DragScreen(Middle(0), new System.Windows.Point(below.X, below.Y + 14));
        Driver.Wait(() => Names()[2] == "Layer 2", "the layer to move down: " + string.Join(", ", Names()));
        Assert.Equal(["Layer 1", "Background", "Layer 2"], Names());
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Arrange Layer");
        Assert.Equal(["Layer 2", "Layer 1", "Background"], Names());

        // Up again, and a picture of the line that shows where it goes.
        var top = Middle(0);
        app.DragHolding(() => app.Shot("layer-dragging"), Middle(2), new System.Windows.Point(top.X, top.Y - 10));
        Driver.Wait(() => Names()[0] == "Background", "the layer to move up");

        // A little shake is a click, not a drag, and Esc gives up.
        app.DragScreen(Middle(1), new System.Windows.Point(Middle(1).X + 2, Middle(1).Y + 3));
        Assert.Equal(["Background", "Layer 2", "Layer 1"], Names());
        app.DragHolding(() => app.Press("Esc"), Middle(0), Middle(2));
        Thread.Sleep(150);
        Assert.Equal(["Background", "Layer 2", "Layer 1"], Names());

        // The right-click menu works on the layer under the mouse.
        var second = Middle(1);
        app.ClickAt(second.X, second.Y, right: true);
        app.Find("right-layer.duplicate");
        app.Shot("layer-menu");
        app.Click("right-layer.duplicate");
        Driver.Wait(() => Names().Contains("Layer 2 copy"), "the copy");

        // So does the one on the picture.
        app.Press("Ctrl+A");
        var p = app.OnScreen(300, 200);
        app.ClickAt(p.X, p.Y, right: true);
        app.Find("right-select.none");
        app.Shot("picture-menu");
        app.Click("right-select.none");
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Deselect");
        // With many layers the active one always comes into view.
        for (int i = 0; i < 9; i++) app.Press("Ctrl+Shift+N");
        app.Press("Ctrl+Shift+["); // send to back
        app.WaitStatus("Done");
        app.Settle();
        var place = app.Find("layer-list").Current.BoundingRectangle;
        Driver.Wait(() => app.Rows()[^1].Current.BoundingRectangle is { Height: > 20 } r && r.Top >= place.Top - 1 && r.Bottom <= place.Bottom + 1, "the active layer to be fully in view");
        app.Shot("many-layers");
    }

    [UiFact]
    public void Panel_divider_is_remembered()
    {
        string folder = Directory.CreateTempSubdirectory("mnemosyne-divider-").FullName;
        double height;
        using (var app = new Driver(folder, size: (1366, 768)))
        {
            app.NewImage(600, 400);
            if (app.Has("tab-ai")) app.Click("tab-ai");
            double Height() => app.Find("layer-list").Current.BoundingRectangle.Height;
            double before = Height();
            var list = app.Find("layer-list").Current.BoundingRectangle;
            if (app.Find("ai-provider").Current.BoundingRectangle.X > list.Right) return; // on a very wide screen the panels stand side by side, without a divider
            double x = list.X + list.Width / 2, y = app.Find("ai-provider").Current.BoundingRectangle.Y - 7;
            for (int i = 0; i < 12 && Math.Abs(Height() - before) < 1; i++) // find the divider between the two panels
                app.DragScreen(new System.Windows.Point(x, y - i), new System.Windows.Point(x, y - i - 60));
            height = Height();
            Assert.InRange(before - height, 30, 90);
            app.Shot("divider");
            app.Close();
        }
        using (var app = new Driver(folder, size: (1366, 768)))
        {
            app.NewImage(600, 400);
            Assert.InRange(app.Find("layer-list").Current.BoundingRectangle.Height, height - 3, height + 3);
        }
        Directory.Delete(folder, true);
    }

    [UiFact]
    public void Zoom_buttons()
    {
        using var app = Start((1366, 768));
        app.Click("zoom-actual");
        Assert.Equal(1, app.Zoom, 3);
        app.Click("zoom-in");
        Assert.True(app.Zoom > 1.2);
        app.Click("zoom-out");
        app.Click("zoom-out");
        Assert.True(app.Zoom < 0.9);
        app.Shot("zoom-buttons");
        app.Click("zoom-fit");
        Assert.True(app.Zoom > 0.9);
    }
}
