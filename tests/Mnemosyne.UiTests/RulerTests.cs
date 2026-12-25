using System.Windows;

namespace Mnemosyne.UiTests;

/// <summary>Rulers around the picture, and guide lines pulled out of them.</summary>
public class RulerTests
{
    static Point Middle(Driver app, string id)
    {
        var r = app.Find(id).Current.BoundingRectangle;
        return new(r.X + r.Width / 2, r.Y + r.Height / 2);
    }

    [UiFact]
    public void Pull_a_guide_out_move_it_and_snap_to_it()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(600, 400);
        Assert.False(app.Has("ruler-top"), "rulers are off at first");
        app.Press("Ctrl+R");
        Driver.Wait(() => app.Has("ruler-top") && app.Has("ruler-left"), "the rulers");
        app.Settle();
        app.DragScreen(Middle(app, "ruler-left"), app.OnScreen(150, 120), app.OnScreen(200, 130));
        Driver.Wait(() => app.LastStep == "Guides", "the upright guide");
        app.DragScreen(Middle(app, "ruler-top"), app.OnScreen(320, 60), app.OnScreen(330, 100));
        app.Settle();
        app.Shot("rulers");

        // A square on its own layer goes next to the guides: 4 pixels away is close enough.
        app.Press("Ctrl+Shift+N");
        app.Press("U");
        app.Drag([(300, 200), (350, 250)]);
        app.Press("V");
        app.Drag([(325, 225), (260, 150), (229, 129)]);
        Driver.Wait(() => app.LastStep == "Move", "the square to move");
        var seen = app.Export();
        Assert.Equal("#ffffff", seen.At(198, 120)); // the guide itself is not in the picture either
        Assert.NotEqual("#ffffff", seen.At(202, 102));
        Assert.Equal("#ffffff", seen.At(220, 98));

        // The Move tool takes a guide to another place, and off the picture to get rid of it.
        app.Drag([(200, 300), (300, 300), (400, 300)]);
        Driver.Wait(() => app.LastStep == "Guides", "the guide to move");
        app.DragScreen(app.OnScreen(400, 300), app.OnScreen(300, 300), Middle(app, "ruler-left"));
        app.Settle();
        app.Shot("rulers-one-left");
        string last = app.LastStep;
        app.DragHolding(() => app.Press("Esc"), Middle(app, "ruler-top"), app.OnScreen(100, 200)); // Esc gives up
        Assert.Equal(last, app.LastStep);
        app.Press("F");
        Driver.Wait(() => !app.Has("ruler-top"), "the rulers to make room for the picture");
        app.Press("F");
        Driver.Wait(() => app.Has("ruler-top"), "the rulers to come back");
        app.Press("Ctrl+R");
        Driver.Wait(() => !app.Has("ruler-top"), "the rulers to go");
    }
}
