using System.Windows.Automation;

namespace Mnemosyne.UiTests;

/// <summary>Finding commands and tools by typing what you want to do.</summary>
public class SearchTests
{
    [UiFact]
    public void Finds_and_does_it()
    {
        using var app = new Driver(size: (1366, 768));
        app.Shot("search-button");
        app.Press("Ctrl+F");
        app.Find("found-file.open");
        app.Shot("search-start");
        app.Type("blur");
        Assert.False(app.Find("found-filter.blur").Current.IsEnabled); // there is no picture yet
        Assert.Equal("Open a picture first", app.Find("found-filter.blur").Current.HelpText);
        app.Shot("search-greyed");
        app.Press("Esc");

        app.NewImage(300, 200);
        app.Press("Ctrl+F");
        app.Type("negativ"); // another word for Invert
        Assert.Equal("Invert", app.Find("search-box").Current.ItemStatus);
        app.Shot("search-found");
        app.Press("Enter");
        app.WaitStatus("Invert");
        Assert.Equal("#000000", app.Export().At(5, 5));

        app.Click("search"); // the button in the title bar
        app.Type("straighten");
        app.Press("Enter");
        Driver.Wait(() => app.Text("options-tool").Contains("Crop"), "the Crop Tool");

        app.Press("Ctrl+F"); // what was used last comes first
        Assert.Equal("Crop Tool", app.Find("search-box").Current.ItemStatus);
        app.Find("found-adjust.invert");
        app.Press("Down");
        Assert.Equal("Save As", app.Find("search-box").Current.ItemStatus);
        app.Press("Up");
        app.Click("found-tool-crop");
        Driver.Wait(() => app.TryFind("search-box") is null, "the search to close");

        app.Press("Ctrl+F");
        app.Type("draw a red balloon");
        app.Find("found-ask-ai");
        app.Shot("search-ask");
        app.Press("Enter");
        Driver.Wait(() => app.Text("ai-input") == "draw a red balloon", "the words in the AI Assistant");
        app.Shot("search-asked");
    }
}
