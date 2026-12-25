using System.Diagnostics;
using System.IO;
using System.Windows.Automation;

namespace Mnemosyne.UiTests;

/// <summary>Only the picture, and comparing with how it was.</summary>
public class ViewTests
{
    static bool Shown(Driver app, string id) => app.TryFind(id) is { } e && !e.Current.IsOffscreen;

    [UiFact]
    public void Only_the_picture_and_back()
    {
        using var app = new Driver(size: (1366, 768));
        Assert.False(Shown(app, "compare")); // there is nothing to compare yet
        app.Press("F"); // without a picture nothing happens
        Assert.True(Shown(app, "tool-brush"));
        app.NewImage(600, 400);
        app.Press("F");
        Driver.Wait(() => app.TryFind("pill")?.Current.Name.Contains("Press F or Esc") == true, "the words over the picture");
        app.Shot("only-picture");
        Driver.Wait(() => !Shown(app, "tool-brush") && !Shown(app, "layer-list") && !Shown(app, "options-tool") && !Shown(app, "status"), "the panels to go");
        // Keys and the tool in hand still work.
        app.Press("B");
        app.Drag([(100, 100), (300, 200)]);
        app.Press("Ctrl+I");
        Driver.Wait(() => app.TryFind("pill")?.Current.Name.Contains("Invert") == true, "the message over the picture");
        app.Press("Esc");
        Driver.Wait(() => Shown(app, "tool-brush") && Shown(app, "layer-list") && Shown(app, "status"), "the panels to come back");
        app.Shot("only-picture-back");
        Assert.Equal("#000000", app.Export().At(5, 5)); // white became black
        app.Press("Ctrl+N"); // F in a box to type in is just a letter
        app.Click("field-width");
        app.Press("F");
        app.Press("Esc");
        Assert.True(Shown(app, "tool-brush"));
    }

    [UiFact]
    public void Light_colors_after_starting_again()
    {
        string folder = Path.Combine(Path.GetTempPath(), "mnemosyne-ui-look-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using (var app = new Driver(folder, size: (1366, 768)))
            {
                app.Menu("edit", "edit.preferences");
                app.Choose("field-look", "Day (light)");
                app.Click("dialog-save");
                app.Click("dialog-later"); // later
                app.WaitStatus("The new colors show the next time");
                app.Menu("edit", "edit.preferences");
                app.Choose("field-look", "Night (dark)");
                app.Click("dialog-save");
                app.Click("dialog-later");
                app.Menu("edit", "edit.preferences");
                app.Choose("field-look", "Day (light)");
                app.Click("dialog-save");
                app.Shot("look-question");
                app.Click("dialog-start-again"); // start again
                Assert.True(app.Process.WaitForExit(15000));
                using var next = Process.GetProcessById(Driver.RunningIn(folder));
                Assert.NotEqual(app.Process.Id, next.Id);
                Driver.Wait(() => Driver.OwnWindow(next.Id) != 0, "the new window", 20);
                Driver.AskToClose(next.Id);
                Assert.True(next.WaitForExit(15000));
            }
            using (var app = new Driver(folder, size: (1366, 768)))
            {
                app.Shot("day-start");
                app.NewImage(600, 400);
                app.Shot("day");
                if (app.Has("tab-adjust")) app.Click("tab-adjust"); // in a very wide window both panels are always there
                app.Shot("day-adjust");
                app.Menu("edit", "edit.preferences");
                app.Shot("day-preferences");
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [UiFact]
    public void Compare_shows_the_picture_as_it_was()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(600, 400);
        app.Press("Ctrl+I");
        app.Shot("compare-after");
        app.Menu("view", "view.compare");
        Driver.Wait(() => app.TryFind("pill")?.Current.Name.StartsWith("Before") == true, "the old picture");
        app.Shot("compare-before");
        app.Press("Ctrl+I"); // any change goes back to the real picture
        Driver.Wait(() => app.TryFind("pill") is null || !Shown(app, "pill"), "the real picture");
        var b = app.Find("compare").Current.BoundingRectangle;
        var at = new System.Windows.Point(b.X + b.Width / 2, b.Y + b.Height / 2);
        app.DragHolding(() => Assert.StartsWith("Before", app.Find("pill").Current.Name), at, at);
        Driver.Wait(() => !Shown(app, "pill"), "the button to let go");
        Assert.Equal("#ffffff", app.Export().At(5, 5));
    }
}
