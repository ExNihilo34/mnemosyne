namespace Mnemosyne.UiTests;

/// <summary>Every tool in the bar on the left, used with the mouse.</summary>
public class ToolTests
{
    static void Color(Driver app, string hex, bool background = false)
    {
        app.Click(background ? "swatch-bg" : "swatch-fg");
        app.Set("color-hex", hex);
        app.Click("dialog-ok");
    }

    [UiFact]
    public void Outline_and_shadow()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(800, 600);
        app.Menu("layer", "layer.effects");
        app.WaitStatus("fills the whole picture");
        app.Press("T");
        app.ClickImage(100, 200);
        app.Type("Hello");
        app.Click("option-outline-and-shadow..."); // finishes the words first
        app.Find("field-outline_width");
        app.Shot("effects-start");
        app.Set("field-outline_width", "8");
        app.Click("field-outline_color");
        app.Set("color-hex", "#ff0000");
        app.Click("dialog-ok");
        app.Shot("effects-outline");
        app.Click("dialog-ok");
        app.WaitStatus("Done: Outline and Shadow");
        app.Shot("effects-done");
        var with = app.Export();
        Assert.True(with.Count(c => c == "#ff0000") > 500);
        app.ClickImage(130, 230); // the words can still be changed, and the effects follow
        app.Press("End");
        app.Type(" you");
        app.Press("Ctrl+Enter");
        app.WaitStatus("Done");
        Assert.True(app.Export().Count(c => c == "#ff0000") > with.Count(c => c == "#ff0000") * 1.2);
        app.Shot("effects-longer");
        app.Menu("layer", "layer.effects");
        app.Set("field-outline_width", "30");
        app.Press("Esc"); // cancel puts everything back
        app.Menu("layer", "layer.noEffects");
        app.WaitStatus("Done: Remove Outline and Shadow");
        Assert.Equal(0, app.Export().Count(c => c == "#ff0000"));
        app.Press("Ctrl+Z");
        Assert.True(app.Export().Count(c => c == "#ff0000") > 500);
    }

    [UiFact]
    public void Fonts_show_what_they_look_like()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(800, 600);
        app.Press("T");
        app.OpenChoice("option-font");
        app.Shot("fonts");
        app.Press("Esc");
        app.Choose("option-font", "Georgia");
        app.ClickImage(100, 100);
        app.Type("Georgia");
        app.Press("Ctrl+Enter");
        app.WaitStatus("Done");
        app.Shot("font-chosen");
        app.Press("Ctrl+Shift+A");
        app.Shot("sliders");
        app.Set("field-warmth", "40");
        app.Click("slide-warmth", times: 2); // a double-click puts one slider back
        Driver.Wait(() => app.Text("field-warmth") == "0", "the slider to go back");
        app.Press("Esc");
        app.Click("layer-opacity-slider"); // 60 pixels from its left end
        app.WaitStatus("Done: Layer Opacity");
        Assert.InRange(int.Parse(app.Text("layer-opacity")), 30, 45);
        app.Click("layer-opacity-slider", times: 2);
        Driver.Wait(() => app.Text("layer-opacity") == "100", "the opacity to go back");
        app.Press("Ctrl+T");
        app.Set("option-turn", "30");
        app.Press("Enter");
        app.Click("option-turn-slider", times: 2);
        Driver.Wait(() => app.Text("option-turn").StartsWith("0"), "the angle to go back");
        app.Press("Esc");
    }

    [UiFact]
    public void Healing_brush()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(800, 600);
        app.Press("Ctrl+1");
        app.Press("G"); // a background with something to match
        app.Drag([(100, 100), (700, 500)]);
        app.WaitStatus("Done: Gradient");
        var clean = app.Export();
        app.Press("X");
        app.Press("U");
        app.Drag([(380, 280), (420, 320)]);
        app.Press("Ctrl+E"); // the white square is part of the picture now
        Assert.Equal("#ffffff", app.Export().At(400, 300));
        app.Press("J");
        app.Set("option-size", "30");
        app.Press("Enter");
        app.DragHolding(() => app.Shot("healing"), app.OnScreen(385, 285), app.OnScreen(420, 285), app.OnScreen(420, 300), app.OnScreen(380, 300), app.OnScreen(380, 318), app.OnScreen(420, 318));
        app.WaitStatus("Done: Healing Brush");
        app.Shot("healed");
        var healed = app.Export();
        foreach (var (x, y) in new[] { (385, 285), (400, 300), (418, 318), (400, 270) })
            Assert.InRange(Math.Abs(Convert.ToInt32(healed.At(x, y)[1..3], 16) - Convert.ToInt32(clean.At(x, y)[1..3], 16)), 0, 12);
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Healing Brush");
        Assert.Equal("#ffffff", app.Export().At(400, 300));
        app.Click("layer-add");
        app.ClickImage(400, 300);
        app.WaitStatus("nothing on the layer");
        app.Press("T");
        app.ClickImage(100, 100);
        app.Type("Hi");
        app.Press("Ctrl+Enter");
        app.Press("J");
        app.ClickImage(110, 110);
        app.WaitStatus("not for words");
    }

    [UiFact]
    public void Painting_tools()
    {
        using var app = new Driver(size: (1366, 768));
        app.Shot("welcome-laptop");
        app.NewImage(800, 600);
        app.Press("B");
        app.Shot("brush-laptop");
        app.Click("swatch-fg");
        app.Shot("color-dialog");
        app.Press("Esc");
        Color(app, "#cc2200");
        app.Drag([(100, 100), (400, 300)]);
        app.ClickImage(700, 100, "Shift"); // a straight line from where the last stroke ended
        app.Press("]");
        app.Press("]");
        Assert.Equal("30 px", app.Text("option-size"));
        app.Set("option-size", "60");
        app.Press("Enter");
        Assert.Equal("60 px", app.Text("option-size"));
        app.ClickImage(100, 500);
        app.Press("E"); // eraser
        app.Drag([(550, 200), (551, 201)]);
        app.Press("S"); // clone stamp without a source explains itself
        app.ClickImage(600, 500);
        app.WaitStatus("Hold Alt and click");
        app.ClickImage(100, 500, "Alt");
        app.ClickImage(600, 500);
        app.Shot("painted");
        app.Press("I");
        app.ClickImage(400, 300);
        app.WaitStatus("Picked #cc2200 as the foreground");
        app.ClickImage(10, 10, "Alt");
        app.WaitStatus("Picked #ffffff as the background");
        var p = app.Export();
        Assert.Equal("#cc2200", p.At(250, 200));
        Assert.Equal("#cc2200", p.At(450, 267)); // the Shift+click line
        Assert.Equal("#cc2200", p.At(100, 480));
        Assert.Equal("#cc2200", p.At(600, 488)); // the clone, with its own brush size
        Assert.Equal("clear", p.At(550, 200)); // the eraser went through
        for (int i = 0; i < 5; i++) app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Brush");
        app.Press("Ctrl+Z");
        app.WaitStatus("Nothing to undo");
        app.Press("Ctrl+Y");
        app.WaitStatus("Redid: Brush");
        app.Close("don't-save");
    }

    [UiFact]
    public void Fill_gradient_and_shapes()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(800, 600);
        Color(app, "0000ff");
        Color(app, "#ffee00", background: true);
        app.Press("G");
        app.Shot("gradient-options");
        app.Drag([(0, 300), (799, 300)]);
        app.Press("U");
        app.Shot("shape-options");
        app.Drag([(100, 100), (300, 200)]);
        app.Choose("option-shape", "Ellipse");
        app.Click("option-outline-background");
        app.Drag([(500, 100), (700, 200)], "Shift");
        app.Choose("option-shape", "Line");
        app.Drag([(100, 500), (700, 510)], "Shift");
        app.Choose("option-shape", "Rounded Rectangle");
        app.Drag([(350, 300), (450, 400)]);
        app.Shot("shapes");
        app.Press("K");
        Color(app, "#00aa00");
        app.ClickImage(200, 150); // the active layer is the last shape's, which is empty here
        var p = app.Export();
        Assert.Equal("#00aa00", p.At(200, 150));
        Assert.Equal("#0000ff", p.At(400, 350));
        app.WaitStatus("layers combined");
        app.Press("Ctrl+Z");
        app.Press("Ctrl+Z"); // a shape and its layer are one step
        p = app.Export();
        Assert.Equal("#0000ff", p.At(200, 150));
        Assert.Equal("#0000ff", p.At(400, 500)); // the straightened line
        Assert.NotEqual("#0000ff", p.At(400, 350));
        Assert.Equal("#0000ff", p.At(600, 200)); // Shift made a circle, so it reaches lower
    }

    [UiFact]
    public void Move_crop_hand_and_zoom()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(800, 600);
        app.Press("Ctrl+1"); // one screen pixel for each pixel of the picture, so the numbers are exact
        app.Press("Ctrl+Shift+N");
        app.Press("M");
        app.Drag([(100, 100), (200, 200)]);
        app.WaitStatus("Selected 100 x 100");
        app.Press("Alt+Backspace"); // fill with black
        app.Press("Ctrl+D");
        app.Press("V");
        app.Drag([(150, 150), (350, 250)]);
        app.Press("Right");
        app.Press("Shift+Down");
        var p = app.Export();
        Assert.Equal("#ffffff", p.At(150, 150));
        Assert.Equal("#000000", p.At(302, 212));
        Assert.Equal("#ffffff", p.At(300, 205));
        // With a selection, only that part moves.
        app.Press("M");
        app.Drag([(290, 200), (351, 320)]);
        app.WaitStatus("Selected 61 x 120");
        app.Press("V");
        app.Drag([(320, 260), (120, 260)]);
        app.Shot("moved-part");
        p = app.Export();
        Assert.Equal("#000000", p.At(110, 260));
        Assert.Equal("#ffffff", p.At(320, 260));
        Assert.Equal("#000000", p.At(380, 260));
        app.Press("Ctrl+D");
        app.Press("C");
        app.Click("option-crop");
        app.WaitStatus("Drag on the image to choose");
        app.Drag([(100, 100), (500, 400)]);
        app.WaitStatus("Crop area 400 x 300");
        app.Shot("crop");
        app.Press("Enter");
        app.WaitStatus("Cropped to 400 x 300");
        double before = app.Zoom;
        app.Press("Z");
        app.ClickImage(200, 150);
        Assert.True(app.Zoom > before);
        app.ClickImage(200, 150, "Alt");
        app.Press("Ctrl+1");
        Assert.Equal(1, app.Zoom);
        app.Press("H");
        var a = app.OnScreen(0, 0);
        app.Drag([(100, 100), (150, 180)]);
        var b = app.OnScreen(0, 0);
        Assert.Equal((50, 80), (Math.Round(b.X - a.X), Math.Round(b.Y - a.Y)));
        app.Press("B");
        app.Drag([(150, 150), (100, 100)], "Space"); // Space is the hand with any tool
        a = app.OnScreen(0, 0);
        Assert.Equal((0, 30), (Math.Round(a.X - b.X + 50), Math.Round(a.Y - b.Y + 80)));
        app.Hold(["Ctrl"], () => app.Wheel(1));
        Assert.True(app.Zoom > 1.2);
        app.Press("Ctrl+0");
        app.Press("Ctrl+=");
        app.Press("Ctrl+-");
        app.Press("F11");
        app.Shot("full-screen");
        app.Press("F11");
    }

    [UiFact]
    public void Selecting()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(800, 600);
        app.Press("Ctrl+1");
        app.Press("M");
        app.Drag([(100, 100), (300, 300)]);
        app.WaitStatus("Selected 200 x 200");
        app.Drag([(200, 200), (500, 400)], "Shift");
        app.WaitStatus("Selected 400 x 300");
        app.Drag([(90, 90), (310, 195)], "Alt");
        app.WaitStatus("Selected 400 x 205");
        app.Shot("selection");
        app.Press("Ctrl+Backspace");
        app.Press("Alt+Backspace");
        app.ClickImage(700, 500);
        app.WaitStatus("Nothing selected");
        app.Press("W");
        app.Shot("wand-options");
        app.ClickImage(450, 300);
        app.WaitStatus("Selected 400 x 205");
        app.Press("Ctrl+Shift+I");
        app.Press("Delete");
        var p = app.Export();
        Assert.Equal("clear", p.At(10, 10));
        Assert.Equal("#000000", p.At(450, 300));
        app.Press("L");
        app.Drag([(100, 450), (300, 450), (300, 550), (100, 550)]);
        app.WaitStatus("Selected 20");
        app.Click("option-feather");
        app.Set("option-feather", "10");
        app.Press("Enter");
        app.Press("M");
        app.Choose("option-shape", "Ellipse");
        app.Drag([(100, 100), (300, 250)], "Shift");
        app.WaitStatus("Selected");
        app.Press("Ctrl+A");
        app.Press("Ctrl+D");
        app.Press("Delete");
        app.WaitStatus("Select an area first");
    }

    [UiFact]
    public void Typing_on_the_picture()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(800, 600);
        app.Press("T");
        app.ClickImage(100, 150);
        app.Type("Hello BVX zmkd"); // tool letters must go into the text
        app.Shot("typing");
        app.Press("Ctrl+Enter");
        app.Shot("typed");
        Assert.True(app.Has("typing-box") is false);
        app.ClickImage(140, 160); // click the words to change them
        app.Press("End");
        app.Type("\nsecond line");
        app.Click("option-bold");
        app.Shot("typing-again");
        app.ClickImage(600, 500); // a click elsewhere finishes
        app.Shot("typed-again");
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Edit Text");
        app.ClickImage(140, 160);
        app.Press("Ctrl+A");
        app.Type("gone");
        app.Press("Esc");
        app.ClickImage(140, 160);
        Assert.Equal("Hello BVX zmkd", app.Text("typing-box"));
        app.Press("Ctrl+A");
        app.Press("Delete");
        app.Press("Ctrl+Enter"); // empty text removes its layer
        var p = app.Export();
        Assert.Equal(0, p.Count(c => c != "#ffffff"));
    }

    [UiFact]
    public void Painting_over_words_keeps_them_editable()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(800, 600);
        app.Press("T");
        app.ClickImage(100, 150);
        app.Type("Hello");
        app.Press("Ctrl+Enter");
        app.Press("B");
        app.Drag([(80, 300), (500, 300)]);
        Assert.Contains("Painting on a new layer", app.Status);
        Driver.Wait(() => app.LastStep == "Brush", "the stroke");
        app.Shot("painted-by-words");
        app.Press("Ctrl+Z"); // one step takes the paint and its layer away
        app.WaitStatus("Undid: Brush");
        app.Menu("image", "adjust.invert"); // this has to change the words themselves, so it says so
        app.WaitStatus("are now part of the picture");
        app.Shot("words-became-pixels");
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Invert");
        app.Press("T");
        app.ClickImage(130, 160);
        Assert.Equal("Hello", app.Text("typing-box"));
        app.Press("Esc");
        app.Close("don't-save");
    }
}
