namespace Mnemosyne.UiTests;

/// <summary>The Move tool: snapping, lining up with buttons, and picking a layer in the picture.</summary>
public class MoveTests
{
    /// <summary>A 600 x 400 picture with a red box, 100 x 60, at 60, 50 on a layer of its own.</summary>
    static Driver Start()
    {
        var app = new Driver(size: (1366, 768));
        app.NewImage(600, 400);
        app.Press("Ctrl+1");
        app.Press("Ctrl+Shift+N");
        app.Click("swatch-fg");
        app.Set("color-hex", "#ff0000");
        app.Click("dialog-ok");
        app.Press("U");
        app.Drag([(60, 50), (160, 110)]);
        app.Press("V");
        return app;
    }

    static (int X, int Y) Corner(Driver app)
    {
        var p = app.Export();
        for (int y = 0; y < 400; y++)
            for (int x = 0; x < 600; x++)
                if (p.At(x, y) == "#ff0000") return (x, y);
        return (-1, -1);
    }

    [UiFact]
    public void Snaps_into_line_and_lets_go_with_Ctrl()
    {
        using var app = Start();
        app.Shot("move-tool");
        app.DragHolding(() => app.Shot("move-guides"), app.OnScreen(100, 80), app.OnScreen(200, 130), app.OnScreen(287, 197)); // 3 px short of the middle, both ways
        Assert.Equal((250, 170), Corner(app));
        app.Drag([(300, 200), (200, 130), (113, 67)], "Ctrl"); // the same way back, but free
        Assert.Equal((63, 37), Corner(app));
        app.Click("option-snap");
        app.Drag([(100, 60), (50, 40), (40, 26)]);
        Assert.Equal((3, 3), Corner(app));
        app.Click("option-snap");
        app.Press("Ctrl+T");
        app.Drag([(50, 30), (140, 120), (297, 197)]); // snapping works in Free Transform too
        app.Press("Enter");
        app.WaitStatus("Free Transform done");
        Assert.Equal((250, 170), Corner(app));
    }

    [UiFact]
    public void Align_buttons_and_picking_by_clicking()
    {
        using var app = Start();
        app.Click("option-align-right");
        app.Click("option-align-bottom");
        Assert.Equal((500, 340), Corner(app));
        app.Click("option-center-across");
        app.Click("option-center-down");
        Assert.Equal((250, 170), Corner(app));
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Align");
        // Click the other layer in the list, then take the box by clicking it in the picture.
        var row = app.Rows()[1].Current.BoundingRectangle;
        app.ClickAt(row.X + row.Width * 0.6, row.Y + row.Height / 2);
        app.Click("option-pick-by-clicking");
        app.Drag([(300, 370), (300, 300), (300, 250)]);
        Assert.Equal((250, 220), Corner(app));
        Assert.Equal("#ffffff", app.Export().At(5, 395)); // the background stayed
    }

    [UiFact]
    public void Everything_can_be_reached_in_the_smallest_window()
    {
        using var app = new Driver();
        app.Resize(900, 600); // also when all tests run on a wide screen
        app.NewImage(600, 400);
        app.Shot("small-move");
        app.Press("Ctrl+Shift+N");
        app.Press("B");
        app.Shot("small-brush");
        app.Drag([(100, 100), (200, 150)]);
        app.Click("tab-adjust");
        app.Shot("small-adjust");
        // The last tools of the bar and the last buttons of the longest row of options are all inside the window.
        var window = app.Root.Current.BoundingRectangle;
        foreach (string tool in new[] { "bucket", "text", "shape", "hand", "zoom", "move" })
        {
            app.Click("tool-" + tool);
            Assert.True(app.Find("tool-" + tool).Current.BoundingRectangle.Bottom < app.Find("swap-colors").Current.BoundingRectangle.Top, tool + " is covered");
        }
        app.Click("option-resize-or-turn...");
        app.Shot("small-transform");
        Assert.True(app.Find("option-apply").Current.BoundingRectangle.Right < window.Right - 10);
        app.Click("option-cancel");
    }
}
