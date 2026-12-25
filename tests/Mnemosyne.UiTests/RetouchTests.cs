namespace Mnemosyne.UiTests;

/// <summary>The Retouch Brush: only what you paint over changes.</summary>
public class RetouchTests
{
    [UiFact]
    public void Lighten_darken_and_the_rest()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(600, 400);
        app.Press("U"); // something with a color to work on
        app.Click("swatch-fg");
        app.Set("color-hex", "#806040");
        app.Press("Enter");
        app.Drag([(0, 0), (600, 400)]);
        app.Press("O");
        Assert.Contains("Retouch", app.Text("options-tool"));
        app.Set("option-strength", "100");
        app.Press("Enter");
        app.Drag([(100, 100), (250, 100)]);
        Driver.Wait(() => app.LastStep == "Lighten", "the first stroke");
        app.Choose("option-effect", "Darken");
        app.Drag([(350, 100), (500, 100)]);
        Driver.Wait(() => app.LastStep == "Darken", "the second stroke");
        app.Choose("option-effect", "Less color");
        app.Drag([(100, 300), (250, 300)]);
        app.Choose("option-effect", "More color");
        app.Drag([(350, 300), (500, 300)]);
        app.Shot("retouch");
        app.Press("Ctrl+Z");
        app.Press("Ctrl+Shift+Z");
        var p = app.Export();
        static int[] Parts(string hex) => [Convert.ToInt32(hex[1..3], 16), Convert.ToInt32(hex[3..5], 16), Convert.ToInt32(hex[5..7], 16)];
        Assert.True(Parts(p.At(180, 100))[0] > 0x90, p.At(180, 100));
        Assert.True(Parts(p.At(430, 100))[0] < 0x70, p.At(430, 100));
        Assert.True(Parts(p.At(180, 300)) is var gray && gray.Max() - gray.Min() < 12, p.At(180, 300));
        Assert.True(Parts(p.At(430, 300)) is var vivid && vivid.Max() - vivid.Min() > 0x50, p.At(430, 300));
        Assert.Equal("#806040", p.At(300, 200));
    }
}
