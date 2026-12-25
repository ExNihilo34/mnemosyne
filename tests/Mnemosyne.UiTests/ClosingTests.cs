using Mnemosyne.Core;

namespace Mnemosyne.UiTests;

/// <summary>Closing at a bad moment, Windows shutting down, the program being killed while it saves, and dropping files.</summary>
public sealed class ClosingTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("mnemosyne-closing-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    /// <summary>A big picture and a slow task on it that is still running afterwards.</summary>
    static void StartSomethingSlow(Driver app)
    {
        app.NewImage(9000, 9000);
        app.Click("swatch-fg");
        app.Set("color-hex", "#c03020");
        app.Click("dialog-ok");
        app.Press("G");
        app.Drag([(500, 500), (8000, 8000)]);
        Driver.Wait(() => app.LastStep == "Gradient", "the gradient", 20);
        app.Menu("filter", "filter.sharpen");
        app.Set("field-radius", "50");
        app.Press("Enter");
        Driver.Wait(() => app.Find("status").Current.ItemStatus.StartsWith("Working on"), "the slow task to start");
    }

    [UiFact]
    public void Closing_during_a_slow_task_waits_for_it_and_then_asks()
    {
        using var app = new Driver(folder, size: (1366, 768));
        StartSomethingSlow(app);
        app.AskToClose();
        app.WaitStatus("Mnemosyne closes as soon as this is done", 3);
        app.Shot("closing-soon");
        app.Find("dialog-don't-save", 30); // "Don't save"
        Assert.Equal("Unsharp Mask", app.LastStep);
        app.Click("dialog-don't-save");
        Assert.True(app.Process.WaitForExit(8000), "Mnemosyne should have closed");
    }

    [UiFact]
    public void When_Windows_shuts_down_unsaved_work_is_kept()
    {
        using (var app = new Driver(folder, size: (1366, 768)))
        {
            app.NewImage(600, 400);
            app.Press("B");
            app.Drag([(100, 100), (400, 300)]);
            app.WindowsShutsDown();
            Assert.True(app.Process.HasExited);
        }
        using (var app = new Driver(folder, size: (1366, 768)))
        {
            app.Shot("after-shutdown");
            app.Click("recovery-restore");
            Driver.Wait(() => !app.Has("recovery-restore"), "the work to come back");
            Assert.Equal("#000000", app.Export().At(250, 200)); // on the brush stroke
            app.Close(); // the export saved it, so nothing is asked
        }
    }

    [UiFact]
    public void Closing_right_after_starting()
    {
        for (int i = 0; i < 6; i++)
        {
            var start = new System.Diagnostics.ProcessStartInfo(Driver.Exe) { UseShellExecute = false };
            start.Environment["MNEMOSYNE_DATA"] = Path.Combine(folder, "start" + i);
            using var p = System.Diagnostics.Process.Start(start)!;
            try
            {
                Driver.Wait(() =>
                {
                    p.Refresh();
                    return Driver.OwnWindow(p.Id) != 0;
                }, "the window", 15);
                Thread.Sleep(i * 60);
                Assert.True(Driver.AskToClose(p.Id), $"Round {i}: the window takes no close");
                Assert.True(p.WaitForExit(8000), $"Round {i}: still open");
                Assert.Equal(0, p.ExitCode);
            }
            finally
            {
                if (!p.HasExited) p.Kill();
            }
        }
    }

    [UiFact]
    public void Killed_while_saving_the_file_on_disk_stays_whole()
    {
        string file = Path.Combine(folder, "big.mnem");
        using var app = new Driver(folder, size: (1366, 768));
        app.NewImage(6000, 6000);
        app.Press("Ctrl+S");
        app.FileDialog(file);
        app.WaitStatus("Saved", 30);
        app.Menu("filter", "filter.noise");
        app.Press("Enter");
        Driver.Wait(() => app.LastStep == "Add Noise", "the noise", 20); // noise makes a big file, so saving takes a while
        app.Press("Ctrl+S");
        // Kill it as soon as the new file is being written.
        Driver.Wait(() => Directory.GetFiles(folder, "big.mnem*").Any(f => f != file && new FileInfo(f).Length > 0) || app.Status.StartsWith("Saved big"), "saving to start", 30);
        app.Kill();
        var back = ProjectFile.Read(File.ReadAllBytes(file), "big.mnem");
        Assert.Equal((6000, 6000), (back.Width, back.Height));
    }

    [UiFact]
    public void Dropped_files_open_or_become_layers()
    {
        if (!Driver.CanDrop) return;
        string one = Path.Combine(folder, "first photo.png"), two = Path.Combine(folder, "second photo.png"), text = Path.Combine(folder, "notes.txt");
        File.WriteAllBytes(one, Picture(300, 200));
        File.WriteAllBytes(two, Picture(100, 80));
        File.WriteAllText(text, "just words");
        using var app = new Driver(folder, size: (1366, 768));
        app.DropFiles(one, two);
        app.WaitStatus("Placed second photo.png as a new layer");
        app.Shot("dropped");
        var picture = app.Export();
        Assert.Equal((300, 200), (picture.Width, picture.Height));
        app.DropFiles(text);
        app.WaitStatus("Couldn't open notes.txt");
        app.Close("only-the-picture"); // the export has both layers in one picture, so it asks about the project
    }

    static byte[] Picture(int w, int h)
    {
        using var b = new SkiaSharp.SKBitmap(w, h);
        b.Erase(new SkiaSharp.SKColor(30, 120, 200));
        using var data = b.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
