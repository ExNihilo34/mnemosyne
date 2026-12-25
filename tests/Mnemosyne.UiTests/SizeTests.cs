using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mnemosyne.UiTests;

/// <summary>Bigger text and buttons, without changing how the picture is shown.</summary>
public sealed class SizeTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("mnemosyne-size-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    static double High(Driver app, string id = "tool-brush") => app.Find(id).Current.BoundingRectangle.Height;

    static void Choose(Driver app, string size, string? shot = null)
    {
        app.Press("Ctrl+,");
        app.Choose("field-size", size);
        if (shot is not null) app.Shot(shot);
        app.Click("dialog-save");
        app.WaitStatus("Preferences saved");
    }

    [UiFact]
    public void Everything_grows_but_the_picture()
    {
        // Black and white lines of one pixel: the first thing to go gray when a picture is not shown exactly.
        var lines = new byte[400 * 300 * 4];
        for (int y = 0; y < 300; y++)
            for (int x = 0; x < 400; x++) lines.AsSpan((y * 400 + x) * 4, 4).Fill((byte)((y < 150 ? y : x) % 2 == 0 ? 0 : 255));
        for (int i = 3; i < lines.Length; i += 4) lines[i] = 255;
        string file = Path.Combine(folder, "lines.png");
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(400, 300, 96, 96, PixelFormats.Bgra32, null, lines, 1600)) } };
        using (var to = File.Create(file)) png.Save(to);

        using var app = new Driver(file: file, size: (1600, 1000));
        app.WaitStatus("lines");
        app.Press("H");
        app.Press("Ctrl+1");
        double tool = High(app);
        foreach (var (name, times) in new[] { ("A little bigger", 1.15), ("Bigger", 1.3), ("Biggest", 1.5) })
        {
            Choose(app, name);
            Assert.InRange(High(app) / tool, times - 0.05, times + 0.05); // at once, without starting again
            Assert.Equal(1, app.Zoom);
            app.MouseTo(app.OnScreen(-40, 0).X, app.OnScreen(-40, 0).Y);
            app.Shot("size-" + times.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var seen = new Picture(File.ReadAllBytes(Path.Combine(Driver.Shots, "size-" + times.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".png")));
            var corner = app.OnScreen(0, 0);
            var window = app.Root.Current.BoundingRectangle;
            int left = (int)(corner.X - window.X) + 20, top = (int)(corner.Y - window.Y) + 20, gray = 0;
            for (int y = top; y < top + 240; y++)
                for (int x = left; x < left + 340; x++)
                    if (seen.At(x, y) is not ("#000000" or "#ffffff")) gray++;
            Assert.True(gray == 0, $"{name}: {gray} blurred pixels");
        }
        app.Click("menu-filter");
        app.Shot("size-menu");
        app.Press("Esc");
        app.Press("Esc");
        Choose(app, "Normal", "size-preferences");
        Assert.Equal(tool, High(app));
    }

    [UiFact]
    public void A_small_window_stays_usable()
    {
        File.WriteAllText(Path.Combine(folder, "settings-v2.json"), """{"size":150}""");
        using var app = new Driver(folder);
        app.Resize(900, 600); // no room to grow, so nothing does
        app.NewImage(300, 200);
        app.Shot("size-smallest-window");
        double small = High(app);
        app.Resize(1366, 768);
        app.Shot("size-laptop");
        Assert.InRange(High(app) / small, 1.2, 1.3);
        Assert.True(app.Find("zoom-fit").Current.BoundingRectangle.Right <= app.Root.Current.BoundingRectangle.Right, "the status bar runs out of the window");
        Assert.True(app.Find("swatch-fg").Current.BoundingRectangle.Bottom <= app.Root.Current.BoundingRectangle.Bottom, "the tools run out of the window");
    }
}
