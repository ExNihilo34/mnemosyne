namespace Mnemosyne.UiTests;

/// <summary>Layer masks with the mouse: hiding parts, bringing them back, turning the mask off, and saving it.</summary>
public class MaskTests
{
    /// <summary>A white 800 x 600 picture with a layer that is all red above it.</summary>
    static Driver Start()
    {
        var app = new Driver(size: (1366, 768));
        app.NewImage(800, 600);
        app.Press("Ctrl+1"); // at 100% the mouse can point at every pixel
        app.Click("layer-add");
        app.Click("swatch-fg");
        app.Set("color-hex", "#ff0000");
        app.Click("dialog-ok");
        app.Press("Alt+Backspace");
        return app;
    }

    static string Id(Driver app, int row) => app.Rows()[row].FindAll(System.Windows.Automation.TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition)
        .Cast<System.Windows.Automation.AutomationElement>().First(e => e.Current.AutomationId.StartsWith("thumb-")).Current.AutomationId[6..];

    [UiFact]
    public void Hide_bring_back_turn_off_and_save()
    {
        using var app = Start();
        app.Click("layer-mask");
        app.WaitStatus("Paint with black to hide");
        app.Set("option-size", "60");
        app.Press("Enter");
        app.Drag([(200, 300), (600, 300)]);
        app.Shot("mask-hidden");
        app.Press("X"); // now white
        app.Drag([(380, 300), (420, 300)]);
        app.Shot("mask-back");
        var p = app.Export();
        Assert.Equal(("#ffffff", "#ff0000", "#ff0000"), (p.At(250, 300), p.At(400, 300), p.At(250, 200)));

        // Shift+click on the mask turns it off, and on again.
        string top = Id(app, 0);
        app.Hold(["Shift"], () => app.Click("mask-" + top));
        app.WaitStatus("Turn Mask Off");
        app.Shot("mask-off");
        Assert.Equal("#ff0000", app.Export().At(250, 300));
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: Turn Mask Off");

        // Back to the layer's own picture: the red color is back, and painting changes the layer.
        app.Click("thumb-" + top);
        Assert.Equal("#ff0000", app.Find("swatch-fg").Current.HelpText);
        app.Press("Ctrl+Z"); // the white stroke
        Assert.Equal("#ffffff", app.Export().At(400, 300));

        string file = Path.Combine(app.Folder, "mask.mnem");
        app.Press("Ctrl+Shift+S");
        app.FileDialog(file);
        app.WaitStatus("Saved");
        app.Press("Ctrl+N");
        app.Click("dialog-create");
        app.WaitStatus("New image");
        app.Press("Ctrl+O");
        app.FileDialog(file);
        app.WaitStatus("Opened mask.mnem");
        p = app.Export();
        Assert.Equal(("#ffffff", "#ff0000"), (p.At(400, 300), p.At(400, 200)));
        app.Menu("layer", "mask.delete");
        app.WaitStatus("Delete Mask");
        Assert.Equal("#ff0000", app.Export().At(400, 300));
    }

    [UiFact]
    public void A_selection_becomes_the_mask_and_moves_along()
    {
        using var app = Start();
        app.Press("M");
        app.Drag([(200, 200), (400, 400)]);
        app.Click("layer-mask");
        app.WaitStatus("hidden, not erased");
        app.Shot("mask-selection");
        app.Press("V");
        app.Drag([(300, 300), (500, 300)]); // moves the layer with its mask
        app.WaitStatus("Ready");
        var p = app.Export();
        Assert.Equal(("#ffffff", "#ff0000", "#ffffff"), (p.At(300, 300), p.At(500, 300), p.At(700, 300)));
        app.Menu("layer", "mask.invert");
        app.WaitStatus("Invert Mask");
        app.Menu("filter", "filter.blur"); // a preview under a mask
        app.Set("field-radius", "20");
        app.Shot("mask-preview");
        app.Click("dialog-cancel");
        app.Menu("layer", "mask.apply");
        app.WaitStatus("Apply Mask");
        app.Shot("mask-applied");
        p = app.Export();
        Assert.Equal(("#ff0000", "#ffffff", "#ff0000"), (p.At(300, 300), p.At(500, 300), p.At(700, 300)));
    }

    [UiFact]
    public void Remove_background_as_a_mask()
    {
        using var app = Start();
        app.Press("Ctrl+Z"); // no red
        app.Press("M");
        app.Drag([(200, 200), (400, 400)]);
        app.Press("Alt+Backspace"); // a red square on an empty layer
        app.Press("Ctrl+D");
        app.Press("Ctrl+E"); // together with the white background
        app.Menu("image", "image.removeBackground");
        app.Click("field-as_mask");
        app.Click("dialog-ok");
        app.WaitStatus("Remove Background");
        app.Shot("mask-background");
        Assert.True(app.Has("mask-" + Id(app, 0)));
        app.Click("layer-mask");
        app.Press("X");
        app.Set("option-size", "100");
        app.Press("Enter");
        app.ClickImage(600, 300); // brings back a white dot
        var p = app.Export();
        Assert.Equal(("#ff0000", "#ffffff"), (p.At(300, 300), p.At(600, 300)));
    }
}
