using System.Text.RegularExpressions;
using System.Windows.Automation;
using Mnemosyne.Core;

namespace Mnemosyne.UiTests;

/// <summary>File > Export: the size you see is the size you get, and your own work is not touched.</summary>
public class ExportTests
{
    static string Size(Driver app)
    {
        Driver.Wait(() => app.Find("dialog-export...").Current.IsEnabled, "the export to be ready", 15);
        return app.Find("export-size").Current.Name;
    }

    [UiFact]
    public void Kinds_quality_size_and_file()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(600, 400);
        app.Press("B");
        app.Drag([(60, 60), (300, 200), (500, 100)]);
        app.Press("Ctrl+Shift+E");
        app.Click("export-webp");
        app.Click("export-jpeg");
        app.Set("export-quality", "95");
        string big = Size(app);
        app.Shot("export-jpeg");
        app.Set("export-quality", "10");
        Driver.Wait(() => Size(app) != big, "another size");
        app.Set("export-width", "300");
        Assert.Equal("200", app.Text("export-height"));
        Assert.Equal("50", app.Text("export-scale"));
        app.Set("export-height", "0");
        Driver.Wait(() => !app.Find("dialog-export...").Current.IsEnabled, "Export to be off for a wrong number");
        app.Shot("export-wrong");
        app.Set("export-height", "100");
        string size = Size(app);
        app.Click("dialog-export...");
        string file = Path.Combine(app.Folder, "to share.jpg");
        app.FileDialog(file);
        app.WaitStatus("Exported to share.jpg (150 x 100, " + size + ")");
        byte[] bytes = File.ReadAllBytes(file);
        Assert.Equal(size, ExportSettings.SizeText(bytes.Length));
        var back = ImageFiles.Decode(bytes);
        Assert.Equal((150, 100), (back.Width, back.Height));
        Assert.Equal("Not saved", app.Find("document-state").Current.Name); // it was only a copy

        // Next time it starts with the same choices.
        app.Press("Ctrl+Shift+E");
        Size(app);
        Assert.Equal("10", app.Text("export-quality"));
        Assert.Equal("600", app.Text("export-width"));
        app.Press("Esc");
    }

    [UiFact]
    public void See_through_pictures_ask_what_goes_behind()
    {
        using var app = new Driver(size: (900, 600));
        app.NewImage(400, 300, "Transparent");
        app.Press("U");
        app.Drag([(50, 50), (150, 120)]);
        app.Press("Ctrl+Shift+E");
        app.Click("export-png");
        Size(app);
        app.Shot("export-png-small-window");
        app.Click("dialog-export...");
        string file = Path.Combine(app.Folder, "logo.png");
        app.FileDialog(file);
        app.WaitStatus("Exported logo.png");
        Assert.Equal(0, ImageFiles.Decode(File.ReadAllBytes(file)).Data[3]);
    }
}
