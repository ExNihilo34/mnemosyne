using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Mnemosyne.UiTests;

/// <summary>A 24-megapixel picture: the window must keep answering while it works.</summary>
public class BigPictureTests
{
    [DllImport("user32.dll")]
    static extern nint SendMessageTimeoutW(nint window, uint message, nint w, nint l, uint flags, uint milliseconds, out nint result);

    /// <summary>Asks the window for a sign of life every few milliseconds and gives the longest wait for one.</summary>
    static double LongestSilence(Driver app, Func<bool> done, double seconds)
    {
        double longest = 0;
        var all = Stopwatch.StartNew();
        while (!done() && all.Elapsed.TotalSeconds < seconds)
        {
            var one = Stopwatch.StartNew();
            Assert.True(SendMessageTimeoutW(app.Window, 0, 0, 0, 0, 5000, out _) != 0, "the window did not answer for 5 seconds");
            longest = Math.Max(longest, one.Elapsed.TotalMilliseconds);
            Thread.Sleep(5);
        }
        return longest;
    }

    [UiFact]
    public void Window_keeps_answering_on_a_24_megapixel_picture()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(6000, 4000);
        app.Click("swatch-fg");
        app.Set("color-hex", "#c03020");
        app.Click("dialog-ok");
        app.Press("G");
        app.Drag([(0, 0), (5999, 3999)]);
        var report = new List<string>();
        void Time(string what, Action start, string status, double limit)
        {
            Assert.False(app.LastStep.StartsWith(status));
            var w = Stopwatch.StartNew();
            start();
            double quiet = LongestSilence(app, () => app.LastStep.StartsWith(status), limit);
            report.Add($"{what}: {w.ElapsedMilliseconds} ms, longest silence {quiet:0} ms");
            if (w.Elapsed.TotalSeconds >= limit) app.Shot("failed-big-" + what.Replace('/', '-'));
            Assert.True(w.Elapsed.TotalSeconds < limit, app.Situation + " " + string.Join("; ", report));
            Assert.True(quiet < 400, string.Join("; ", report));
        }
        void Dialog(string label, string menu, string id, string field, string value) => Time(label, () =>
        {
            app.Menu(menu, id);
            app.Set("field-" + field, value);
            app.Press("Enter");
        }, label, 12);
        Dialog("Gaussian Blur", "filter", "filter.blur", "radius", "10");
        Dialog("Hue/Saturation", "image", "adjust.hueSaturation", "hue", "40");
        Dialog("Levels", "image", "adjust.levels", "black", "30");
        Time("Adjustment layer", () => app.Menu("layer", "adjust-layer.adjust_light_color"), "Add Light", 12);
        Time("Adjustment slider", () => app.Set("adjust-exposure", "40"), "Change Light", 6);
        Time("Merge Down", () => app.Press("Ctrl+E"), "Merge Down", 12);
        Time("Find Edges", () => app.Menu("filter", "filter.edges"), "Find Edges", 12);
        Time("Rotate", () => app.Menu("image", "image.rotate90"), "Rotate", 12);
        Time("Free Transform", () =>
        {
            app.Press("Ctrl+T");
            app.Set("option-turn", "10");
            app.Press("Enter");
            app.Press("Ctrl+0");
            app.Drag([(2000, 3000), (1900, 2800), (2300, 3100)]);
            app.Press("Enter");
        }, "Free Transform", 15);
        // Painting must follow the mouse.
        app.Press("B");
        app.Press("Ctrl+0");
        var stroke = Stopwatch.StartNew();
        app.Drag([(500, 500), (3500, 2500), (500, 4500)]);
        report.Add($"Brush stroke: {stroke.ElapsedMilliseconds} ms with the mouse's own time");
        string file = Path.Combine(app.Folder, "big.mnem");
        var save = Stopwatch.StartNew();
        app.Press("Ctrl+S");
        app.FileDialog(file);
        double silence = LongestSilence(app, () => app.Status.StartsWith("Saved"), 25);
        report.Add($"Save: {save.ElapsedMilliseconds} ms, longest silence {silence:0} ms, {new FileInfo(file).Length / 1048576} MB");
        Assert.True(silence < 400, string.Join("; ", report));
        if (Environment.GetEnvironmentVariable("MNEMOSYNE_SHOTS") is { } shots) File.WriteAllLines(Path.Combine(Directory.CreateDirectory(shots).FullName, "big-picture.txt"), report);
    }
}
