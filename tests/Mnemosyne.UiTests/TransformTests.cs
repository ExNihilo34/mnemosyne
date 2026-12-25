namespace Mnemosyne.UiTests;

/// <summary>Free Transform (Ctrl+T) with the mouse, the keyboard and typed numbers.</summary>
public class TransformTests
{
    /// <summary>A 800 x 600 picture with a red box, 200 x 100, at 300, 250 on a layer of its own (its middle is 400, 300).</summary>
    static Driver Start((int, int)? size = null)
    {
        var app = new Driver(size: size ?? (1366, 768));
        app.NewImage(800, 600);
        app.Press("Ctrl+1"); // at 100% the mouse can point at every pixel
        app.Click("swatch-fg");
        app.Set("color-hex", "#ff0000");
        app.Click("dialog-ok");
        app.Press("U");
        app.Drag([(300, 250), (500, 350)]);
        return app;
    }

    [UiFact]
    public void Resize_turn_and_move_with_the_mouse()
    {
        using var app = Start();
        app.Press("Ctrl+T");
        app.Shot("transform");
        app.Drag([(500, 350), (600, 400)]); // the bottom right corner; the top left stays
        app.WaitStatus("300 x 150 px (150% x 150%)");
        app.Drag([(450, 325), (400, 300)]); // the inside
        app.WaitStatus("Moving by"); // its middle is at 400, 300 again
        Assert.Equal("150%", app.Text("option-width"));
        // Outside the box turns it. From right of the middle to below it is a quarter turn.
        app.Drag([(700, 300), (612, 512), (400, 560)]);
        app.WaitStatus("Turned 90°");
        app.Shot("transform-turned");
        app.Press("Enter");
        app.WaitStatus("Free Transform done");
        var p = app.Export();
        Assert.Equal("#ff0000", p.At(400, 152)); // now 150 wide and 300 high
        Assert.Equal("#ff0000", p.At(328, 300));
        Assert.Equal("#ffffff", p.At(400, 146));
        Assert.Equal("#ffffff", p.At(320, 300));
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Free Transform");
        p = app.Export();
        Assert.Equal("#ff0000", p.At(302, 252));
        Assert.Equal("#ffffff", p.At(400, 200));
    }

    [UiFact]
    public void Outline_and_shadow_stay_in_sight()
    {
        using var app = Start();
        app.Menu("layer", "layer.effects");
        app.Set("field-outline_width", "12");
        app.Set("field-shadow_strength", "80");
        app.Shot("transform-effects-dialog");
        app.Press("Enter");
        app.Press("Ctrl+T");
        app.Drag([(500, 350), (600, 400)]);
        app.WaitStatus("300 x 150 px");
        Thread.Sleep(200);
        app.Shot("transform-effects");
        app.Press("Enter");
        app.WaitStatus("Free Transform done");
        app.Shot("transform-effects-after");
    }

    [UiFact]
    public void Typed_numbers_sides_keys_and_giving_up()
    {
        using var app = Start();
        app.Press("V");
        app.Click("option-resize-or-turn..."); // the button of the Move tool
        app.Set("option-width", "50");
        app.Press("Enter");
        Assert.Equal("50%", app.Text("option-height")); // keeps the shape
        app.Click("option-keep-shape");
        app.Set("option-height", "200");
        app.Press("Enter");
        Assert.Equal("50%", app.Text("option-width"));
        app.Set("option-turn", "-30");
        app.Press("Enter");
        Assert.Equal("-30°", app.Text("option-turn"));
        app.Shot("transform-typed");
        app.Press("Ctrl+Z"); // back to how it was, still in Free Transform
        Assert.Equal("100%", app.Text("option-width"));
        app.Drag([(500, 300), (550, 300)]); // the right side only
        app.WaitStatus("250 x 100 px (125% x 100%)");
        app.Press("Shift+Down");
        app.Press("Right");
        app.Click("option-apply");
        app.WaitStatus("Free Transform done");
        var p = app.Export();
        Assert.Equal(("#ffffff", "#ff0000", "#ff0000", "#ffffff"), (p.At(299, 300), p.At(302, 262), p.At(549, 358), p.At(552, 300)));

        // Esc leaves everything as it was, and so does Cancel.
        app.Press("Ctrl+T");
        app.Drag([(550, 360), (700, 500)]);
        app.Press("Esc");
        app.WaitStatus("Free Transform cancelled");
        app.Press("Ctrl+T");
        app.Click("option-flip-h");
        app.Click("option-cancel");
        Assert.Equal("Free Transform", app.LastStep); // only the one from before
        Assert.Equal("#ffffff", app.Export().At(600, 400));

        // Going on with something else applies it first.
        app.Press("Ctrl+T");
        app.Press("Shift+Up");
        app.Press("B");
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Free Transform");

        // An empty layer has nothing to change.
        app.Press("Ctrl+Shift+N");
        app.Press("Ctrl+T");
        app.WaitStatus("is empty. Click a layer with something on it first.");
    }

    [UiFact]
    public void Selected_part_and_words()
    {
        using var app = Start();
        app.Press("M");
        app.Drag([(300, 250), (350, 350)]);
        app.Press("Ctrl+T");
        app.Drag([(300, 300), (200, 300)]); // the left side of the selected part
        app.Shot("transform-part");
        app.Press("Enter");
        app.WaitStatus("Free Transform done");
        var p = app.Export();
        Assert.Equal(("#ff0000", "#ff0000", "#ff0000", "#ffffff"), (p.At(202, 300), p.At(320, 300), p.At(480, 300), p.At(198, 300)));
        app.Press("Ctrl+D");

        // Words that only get bigger can still be edited.
        app.Press("T");
        app.ClickImage(100, 100);
        app.Type("Hello");
        app.Press("Ctrl+Enter");
        app.Press("Ctrl+T");
        app.Set("option-width", "200");
        app.Press("Enter");
        app.Press("Enter");
        app.WaitStatus("Free Transform done");
        app.Press("T");
        app.ClickImage(150, 130);
        app.Find("typing-box");
        app.Shot("transform-words");
    }
}
