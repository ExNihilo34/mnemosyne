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
            ("image", "adjust.levels", "levels"), ("image", "adjust.curves", "curves"), ("image", "adjust.brightnessContrast", "brightness"), ("image", "adjust.hueSaturation", "hue"), ("image", "adjust.posterize", "posterize"), ("image", "adjust.threshold", "threshold"),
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
}
