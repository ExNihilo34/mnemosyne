namespace Mnemosyne.UiTests;

/// <summary>The bar that comes up when something is selected.</summary>
public class SelectionBarTests
{
    [UiFact]
    public void Remove_a_thing_and_hide_the_bar()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(600, 400);
        Assert.False(app.Has("bar-edit.remove"), "nothing is selected yet");
        app.Press("B");
        app.Drag([(300, 100), (300, 160), (302, 160)]);
        Assert.NotEqual("#ffffff", app.Export().At(300, 130));
        app.Press("M");
        app.Drag([(240, 60), (360, 200)]);
        app.Shot("selection-bar");
        app.Click("bar-edit.remove");
        Driver.Wait(() => app.LastStep == "Remove", "the thing to go");
        Assert.Equal("#ffffff", app.Export().At(300, 130));
        app.Press("Ctrl+Z");
        Assert.NotEqual("#ffffff", app.Export().At(300, 130));
        app.Press("Shift+Delete");
        Driver.Wait(() => app.LastStep == "Remove", "the thing to go again");
        app.Click("bar-select.none");
        Driver.Wait(() => !app.Has("bar-edit.remove"), "the bar to go with the selection");
        // Only the picture shows nothing else, and closing the bar is remembered.
        app.Press("Ctrl+A");
        Driver.Wait(() => app.Has("bar-edit.remove"), "the bar");
        app.Press("F");
        Driver.Wait(() => !app.Has("bar-edit.remove"), "the bar to make room");
        app.Press("F");
        app.Click("bar-close");
        app.WaitStatus("View > Selection Bar");
        app.Press("Ctrl+D");
        app.Press("Ctrl+A");
        Assert.False(app.Has("bar-edit.remove"), "it was hidden");
        app.Menu("view", "view.selectionBar");
        Driver.Wait(() => app.Has("bar-edit.remove"), "the bar to be back");
    }

    [UiFact]
    public void Move_the_edge_and_select_what_is_on_a_layer()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(600, 400);
        app.Press("Ctrl+Shift+N");
        app.Press("U");
        app.Drag([(100, 100), (200, 180)]);
        app.Press("V");
        string row = app.Rows()[0].FindAll(System.Windows.Automation.TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition).Cast<System.Windows.Automation.AutomationElement>().First(e => e.Current.AutomationId.StartsWith("thumb-")).Current.AutomationId[6..];
        app.Hold(["Ctrl"], () => app.Click("thumb-" + row));
        Driver.Wait(() => app.LastStep == "Select Layer Pixels", "the shape to be selected");
        app.Click("bar-select.edge");
        app.Set("field-grow", "20");
        app.Settle();
        app.Shot("selection-edge");
        app.Click("dialog-ok");
        Driver.Wait(() => app.LastStep == "Selection Edge", "the edge to move");
        app.Press("Alt+Backspace");
        Driver.Wait(() => app.LastStep != "Selection Edge", "the color");
        var seen = app.Export();
        Assert.NotEqual("#ffffff", seen.At(84, 140));
        Assert.Equal("#ffffff", seen.At(76, 140));
        Assert.Equal("#ffffff", seen.At(82, 82)); // the corners are round

        // Cancel leaves the selection as it was.
        app.Press("Ctrl+Alt+R");
        app.Set("field-grow", "-40");
        app.Settle();
        app.Click("dialog-cancel");
        Assert.NotEqual("Selection Edge", app.LastStep);
    }
}
