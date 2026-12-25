using System.Diagnostics;

namespace Mnemosyne.UiTests;

/// <summary>Opening, saving, closing and coming back after a crash.</summary>
public sealed class FileTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("mnemosyne-files-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    static int LayersIn(string project) => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(project))!["layers"]!.AsArray().Count;

    [UiFact]
    public void Layers_are_not_lost_after_saving_a_picture()
    {
        using var app = new Driver();
        string project = Path.Combine(app.Folder, "work.mnem"), copy = Path.Combine(app.Folder, "copy.png"), late = Path.Combine(app.Folder, "late.mnem");
        app.NewImage(300, 200);
        app.Press("Ctrl+Shift+N");
        app.Press("Ctrl+S");
        app.FileDialog(project);
        app.WaitStatus("Saved work.mnem");
        app.Press("Ctrl+Shift+S");
        app.FileDialog(copy);
        app.WaitStatus("layers combined");
        app.Press("Ctrl+Shift+N"); // the window still works on the project, so Ctrl+S needs no question
        app.Press("Ctrl+S");
        app.WaitStatus("Saved work.mnem");
        Assert.Equal(3, LayersIn(project));

        app.NewImage(300, 200); // nothing to ask: all is saved
        app.Press("Ctrl+Shift+N");
        app.Press("Ctrl+S");
        app.FileDialog(copy);
        app.ReplaceFile();
        app.WaitStatus("layers combined");
        app.AskToClose();
        app.Find("dialog-save-project");
        app.Shot("only-the-picture-is-saved");
        app.Click("dialog-save-project");
        app.FileDialog(late);
        Assert.True(app.Process.WaitForExit(8000), "Mnemosyne should have closed");
        Assert.Equal(2, LayersIn(late));
    }

    [UiFact]
    public void Photoshop_files()
    {
        string original = Path.Combine(folder, "design.psd"), project = Path.Combine(folder, "design.mnem");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "photoshop", "layers-8bit.psd"), original);
        var before = File.ReadAllBytes(original);
        using var app = new Driver(size: (1366, 768));
        app.Press("Ctrl+O");
        app.FileDialog(original);
        app.WaitStatus("Opened design.psd (64 x 48, 3 layers)");
        app.Shot("photoshop");
        // Ctrl+S must ask for a place, and never write over the Photoshop file.
        app.Press("Ctrl+S");
        app.FileDialog(project);
        app.WaitStatus("Saved design.mnem");
        Assert.Equal(before, File.ReadAllBytes(original));
        Assert.StartsWith("{\"format\":\"mnemosyne-project\"", File.ReadAllText(project));
        var picture = app.Export();
        Assert.Equal("#336699", picture.At(1, 1));
        Assert.Equal("#ff0000", picture.At(10, 10));
        // Into an open picture it comes as one layer.
        app.NewImage(200, 100);
        app.Menu("file", "file.place");
        app.FileDialog(original);
        app.WaitStatus("Placed design.psd as a new layer");
        Assert.Equal("#ff0000", app.Export().At(68 + 10, 26 + 10));
        File.WriteAllBytes(original, before[..500]);
        app.Press("Ctrl+O");
        app.FileDialog(original);
        app.WaitStatus("Couldn't open design.psd");
    }

    [UiFact]
    public void Saving_as_a_photoshop_file()
    {
        string file = Path.Combine(folder, "work.psd"), project = Path.Combine(folder, "work.mnem"), foreign = Path.Combine(folder, "theirs.psd");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "photoshop", "layers-8bit.psd"), foreign);
        var before = File.ReadAllBytes(foreign);
        using var app = new Driver(size: (1366, 768));
        app.NewImage(300, 200);
        app.Click("layer-add");
        app.Press("Alt+Backspace");
        app.Press("Ctrl+Shift+S");
        app.FileDialog(file);
        app.WaitStatus("Saved work.psd");
        Assert.False(app.Has("notice-next"), "nothing is lost, so there is nothing to say");
        // Words can't be taken along as words. It says so, and offers a project.
        app.Press("T");
        app.ClickImage(40, 60);
        app.Type("Hello");
        app.Press("Ctrl+Enter");
        app.Press("Ctrl+S");
        app.WaitStatus("Now part of the picture there: words");
        app.Shot("saved-as-photoshop");
        app.Click("notice-next");
        app.FileDialog(project);
        app.WaitStatus("Saved work.mnem");
        Assert.False(app.Has("notice-next"));
        // Never over a Photoshop file that some other program made.
        app.Press("Ctrl+Shift+S");
        app.FileDialog(foreign);
        app.ReplaceFile();
        app.WaitStatus("made by another program");
        Assert.Equal(before, File.ReadAllBytes(foreign));
        // Opened again it has its layers.
        app.Press("Ctrl+O");
        app.FileDialog(file);
        app.WaitStatus("Opened work.psd (300 x 200, 3 layers)");
    }

    [UiFact]
    public void Save_close_and_open_again()
    {
        string data = Path.Combine(folder, "data"), project = Path.Combine(folder, "My picture.mnem"), jpeg = Path.Combine(folder, "for sharing.jpg");
        double width;
        using (var app = new Driver(data, size: (1366, 768)))
        {
            width = app.Root.Current.BoundingRectangle.Width;
            app.NewImage(400, 300, "Transparent");
            app.Press("T");
            app.ClickImage(50, 100);
            app.Type("Keep me");
            app.Press("Ctrl+S"); // finishes the text and asks where
            app.FileDialog(project);
            app.WaitStatus("Saved My picture.mnem");
            app.Press("Ctrl+Shift+N"); // painting on the words themselves would turn them into paint
            app.Press("B");
            app.Drag([(50, 250), (350, 250)]);
            app.Press("Ctrl+S"); // no question the second time
            app.WaitStatus("Saved My picture.mnem");
            app.Press("Ctrl+Shift+S");
            app.FileDialog(jpeg);
            app.WaitStatus("layers combined");
            Assert.Equal("#000000", new Picture(File.ReadAllBytes(jpeg)).At(200, 250));
            app.Close();
        }
        using (var app = new Driver(data, project))
        {
            app.WaitStatus("Opened My picture.mnem");
            Assert.InRange(app.Root.Current.BoundingRectangle.Width, width - 3, width + 3); // the window remembers its size
            app.Press("T");
            app.ClickImage(80, 110);
            Assert.Equal("Keep me", app.Text("typing-box"));
            app.Press("Esc");
            // Starting it again with another file uses the same window.
            using (var second = Driver.Start(data, jpeg))
            {
                Assert.True(second.WaitForExit(8000));
                Assert.Equal(0, second.ExitCode);
            }
            app.WaitStatus("Opened for sharing.jpg");
            app.Close();
        }
        using (var app = new Driver(data))
        {
            Driver.Wait(() => app.Find("recent-0").Current.ItemStatus == "With picture", "the small picture of the photo on the first screen");
            Driver.Wait(() => app.Find("recent-1").Current is { ItemStatus: "With picture", Name: "My picture.mnem" }, "the small picture of the project");
            Thread.Sleep(300); // it fades in
            app.Shot("welcome-recent");
            app.Click("recent-0");
            app.WaitStatus("Opened for sharing.jpg");
            app.Press("Ctrl+O");
            app.FileDialog(project);
            app.WaitStatus("Opened My picture.mnem");
        }
    }

    [UiFact]
    public void Unsaved_work_is_never_lost_without_a_question()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(300, 200);
        app.Press("Ctrl+I");
        app.Press("Ctrl+N");
        app.Click("dialog-create");
        app.Shot("unsaved-question");
        app.Click("dialog-cancel");
        Assert.StartsWith("300 x 200", app.Text("status-size"));
        app.Press("Alt+F4");
        app.Click("dialog-cancel");
        Assert.False(app.Process.HasExited);
        app.Press("Alt+F4");
        app.Click("dialog-save");
        string file = Path.Combine(folder, "saved.png");
        app.FileDialog(file);
        Assert.True(app.Process.WaitForExit(8000));
        Assert.Equal("#000000", new Picture(File.ReadAllBytes(file)).At(5, 5));
    }

    [UiFact]
    public void Problems_with_files_are_explained()
    {
        string bad = Path.Combine(folder, "broken.mnem"), text = Path.Combine(folder, "notes.png"), gone = Path.Combine(folder, "gone.png");
        File.WriteAllText(bad, """{"format":"mnemosyne-project","version":1,"wid""");
        File.WriteAllText(text, "not a picture");
        string data = Path.Combine(folder, "data");
        using var app = new Driver(data, gone, size: (1366, 768));
        app.WaitStatus("gone.png");
        app.Shot("missing-file");
        foreach (string f in new[] { bad, text })
        {
            Driver.Start(data, f).WaitForExit(8000);
            app.WaitStatus(Path.GetFileName(f));
            app.Shot("problem-" + Path.GetFileNameWithoutExtension(f));
        }
        app.NewImage(100, 100);
        // A file that can't be written: it is locked by another program.
        string locked = Path.Combine(folder, "locked.png");
        File.WriteAllText(locked, "in use");
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            app.Press("Ctrl+Shift+S");
            app.FileDialog(locked);
            app.ReplaceFile();
            app.WaitStatus("Not saved");
            app.Shot("not-saved");
        }
        Assert.Equal("in use", File.ReadAllText(locked));
    }

    [UiFact]
    public void After_a_crash_the_work_comes_back()
    {
        string data = Path.Combine(folder, "data");
        var env = new Dictionary<string, string> { ["MNEMOSYNE_AUTOSAVE_SECONDS"] = "1" };
        using (var app = new Driver(data, size: (1366, 768), env: env))
        {
            app.NewImage(300, 200);
            app.Press("Ctrl+I");
            Driver.Wait(() => File.Exists(Path.Combine(data, "recovery.json")), "the recovery copy");
            app.Kill();
        }
        using (var app = new Driver(data, env: env))
        {
            app.Shot("recovery");
            Assert.Contains("Untitled", app.Text("recovery-text"));
            app.NewImage(50, 50); // something new first: the kept copy must survive that
            app.Press("Ctrl+I");
            Driver.Wait(() => File.Exists(Path.Combine(data, "recovery.json")), "the recovery copy");
            app.Close("don't-save");
            Assert.False(File.Exists(Path.Combine(data, "recovery.json")));
        }
        using (var app = new Driver(data, env: env))
        {
            app.Click("recovery-restore");
            app.WaitStatus("Your work is back");
            Assert.StartsWith("300 x 200", app.Text("status-size"));
            var p = app.Export();
            Assert.Equal("#000000", p.At(100, 100));
            app.Close();
        }
        Assert.Empty(Directory.GetFiles(data, "recovery*"));
    }
}
