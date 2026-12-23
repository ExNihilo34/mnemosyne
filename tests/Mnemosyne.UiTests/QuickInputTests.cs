namespace Mnemosyne.UiTests;

public class QuickInputTests
{
    /// <summary>A click or key right after a dialog closes must not get lost.</summary>
    [UiFact]
    public void Nothing_is_lost_right_after_a_dialog()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(300, 200);
        for (int i = 0; i < 8; i++)
        {
            app.Click("swatch-fg");
            Assert.True(app.Find("color-hex", 2).Current.IsEnabled, $"round {i}");
            app.Click("dialog-ok");
            app.Press(i % 2 == 0 ? "B" : "M");
            Driver.Wait(() => app.Text("options-tool") == (i % 2 == 0 ? "Brush Tool" : "Marquee Tool"), "the tool key in round " + i, 2);
            app.Press("Ctrl+N");
            app.Find("dialog-create", 2);
            app.Click("dialog-create");
            if (app.Has("dialog-don't-save")) app.Click("dialog-don't-save");
        }
    }

    [UiFact]
    public void Closing_a_dialog_leaves_Mnemosyne_in_front()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(300, 200);
        var lost = new List<string>();
        for (int i = 0; i < 4; i++)
            foreach (var (how, close) in new (string, Action)[] { ("Enter", () => app.Press("Enter")), ("Esc", () => app.Press("Esc")), ("Cancel", () => app.Click("dialog-cancel")), ("OK", () => app.Click("dialog-ok")) })
            {
                app.Press("Ctrl+U");
                app.Find("dialog-ok");
                close();
                Driver.Wait(() => !app.Has("dialog-ok"), "the dialog to close");
                Thread.Sleep(150);
                if (!app.InFront) lost.Add(how);
            }
        Assert.Empty(lost);
    }
}
