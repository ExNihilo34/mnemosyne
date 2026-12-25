namespace Mnemosyne.UiTests;

/// <summary>A layer that shows only on the layer below it.</summary>
public class ClippingTests
{
    static void Color(Driver app, string hex)
    {
        app.Click("swatch-fg");
        app.Set("color-hex", hex);
        app.Click("dialog-ok");
    }

    static void Pick(Driver app, int row)
    {
        var r = app.Rows()[row].Current.BoundingRectangle;
        app.ClickAt(r.X + 140, r.Y + r.Height / 2);
    }

    [UiFact]
    public void Colors_inside_words()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(600, 300);
        app.Press("T");
        app.Set("option-size", "200");
        app.Press("Enter");
        app.ClickImage(60, 30);
        app.Type("Sea");
        app.Press("Ctrl+Enter");
        app.Click("layer-add");
        Color(app, "#0a84ff");
        app.Press("Alt+Backspace");
        Assert.Equal("#0a84ff", app.Export().At(5, 5));
        app.Press("Ctrl+Alt+G");
        Driver.Wait(() => app.LastStep == "Clip to Layer Below", "the layer to be clipped");
        Assert.Contains("(clipped)", app.Rows()[0].Current.Name);
        app.Shot("clipped");
        var p = app.Export();
        Assert.Equal("#ffffff", p.At(5, 5));
        Assert.True(p.Count(c => c == "#0a84ff") > 2000, "the words are not blue");
        Assert.Equal(0, p.Count(c => c == "#000000"));

        // Still so while the words are being turned and moved, and afterwards.
        Pick(app, 1);
        app.Press("Ctrl+T");
        app.Set("option-turn", "20");
        app.Press("Tab");
        app.Shot("clipped-turning");
        app.Press("Enter");
        app.Press("Enter");
        Driver.Wait(() => app.LastStep.Contains("Transform"), "the words to be turned");
        p = app.Export();
        Assert.True(p.Count(c => c == "#0a84ff") > 2000, "the words are not blue after turning");
        Assert.Equal("#ffffff", p.At(5, 5));

        Pick(app, 0);
        app.Menu("layer", "layer.clip");
        Driver.Wait(() => app.LastStep == "Release from Layer Below", "the layer to be released");
        Assert.Equal("#0a84ff", app.Export().At(5, 5));
    }
}
