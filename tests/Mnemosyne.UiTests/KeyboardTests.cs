using System.Windows.Automation;

namespace Mnemosyne.UiTests;

/// <summary>From a new picture to a finished file without touching the mouse.</summary>
public class KeyboardTests
{
    [UiFact]
    public void Everything_new_works_without_the_mouse()
    {
        using var app = new Driver(size: (1366, 768));
        app.Press("Ctrl+N");
        app.Find("field-width");
        app.Set("field-width", "300");
        app.Set("field-height", "200");
        app.Press("Enter");
        app.WaitStatus("New image, 300 x 200");
        app.Press("Ctrl+Shift+N");
        app.Press("Ctrl+A");
        app.Press("Alt+Backspace");

        // The search box finds what has no key of its own.
        app.Press("Ctrl+F");
        app.Type("new guide");
        app.Press("Enter");
        app.Find("field-at");
        app.Press("Tab");
        app.Press("Ctrl+A");
        app.Type("120");
        app.Press("Enter");
        Driver.Wait(() => app.LastStep == "Guides", "the guide");

        app.Press("Ctrl+D");
        app.Press("Ctrl+A");
        app.Press("Ctrl+Alt+R");
        app.Find("field-grow");
        app.Press("Tab"); // the slider
        app.Press("Tab");
        app.Press("Ctrl+A");
        app.Type("30");
        app.Press("Enter");
        Driver.Wait(() => app.LastStep == "Selection Edge", "the corners to get round");
        app.Press("Ctrl+D");
        var seen = app.Export();
        Assert.NotEqual("#ffffff", seen.At(150, 100));
    }

    [UiFact]
    public void Tab_reaches_the_panels_and_everything_it_reaches_has_a_name()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(300, 200);
        app.Press("Ctrl+R");
        var reached = new List<string>();
        for (int i = 0; i < 60; i++)
        {
            app.Press("Tab");
            if (AutomationElement.FromHandle(app.Window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.HasKeyboardFocusProperty, true)) is not { } e) continue;
            string id = e.Current.AutomationId;
            Assert.False(string.IsNullOrWhiteSpace(e.Current.Name), $"\"{id}\" ({e.Current.ControlType.ProgrammaticName}) has no name for a screen reader");
            if (reached.Count > 3 && id == reached[0]) break; // once around
            reached.Add(id);
        }
        string all = string.Join(", ", reached);
        // In a very wide window the Adjust and AI panels stand side by side, without tabs, and both must be reached.
        string[] panels = app.Has("tab-ai") ? ["tab-"] : ["look-", "ai-input"];
        foreach (string part in (string[])["layer-add", "layer-blend", "layer-opacity", "option-", .. panels])
            Assert.True(reached.Any(r => r.StartsWith(part, StringComparison.Ordinal)), $"Tab never got to {part}: {all}");
    }
}
