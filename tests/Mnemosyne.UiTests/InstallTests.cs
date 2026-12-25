using System.Diagnostics;
using Microsoft.Win32;

namespace Mnemosyne.UiTests;

/// <summary>The real setup file and the Start menu icons, in a test folder instead of the real places.</summary>
public sealed class InstallTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("mnemosyne-install-").FullName;
    string Key => $@"Software\MnemosyneTest\{Path.GetFileName(folder)}";
    Dictionary<string, string> Env => new() { ["MNEMOSYNE_INSTALL_TEST"] = folder };

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(Key, false);
        Driver.Wait(() =>
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }, "the test folder to be free");
    }

    static string Target(string link)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        return (string)shell.CreateShortcut(link).TargetPath;
    }

    string? Value(string key) => Registry.GetValue($@"HKEY_CURRENT_USER\{Key}\{key}", "", null) as string;

    [UiFact]
    public void Add_icons_for_the_program_where_it_is()
    {
        using var app = new Driver(size: (1366, 768), env: Env);
        app.Menu("help", "help.install");
        app.Shot("dialog-icons");
        app.Click("field-desktop");
        app.Click("dialog-add");
        app.WaitStatus("Done. Mnemosyne is in the Start menu now.");
        Assert.Equal(Driver.Exe, Target(Path.Combine(folder, "StartMenu", "Mnemosyne.lnk")), ignoreCase: true);
        Assert.False(File.Exists(Path.Combine(folder, "Desktop", "Mnemosyne.lnk")));
        Assert.Equal($"\"{Driver.Exe}\" \"%1\"", Value(@"Classes\Mnemosyne.Project\shell\open\command"), ignoreCase: true);
        Assert.Equal("Mnemosyne.Project", Value(@"Classes\.mnem"));
    }

    [UiFact]
    public void Setup_file_installs_starts_and_uninstalls()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")), version = File.ReadAllText(Path.Combine(root, "VERSION")).Trim();
        string setup = Path.Combine(root, "dist", $"Mnemosyne-Setup-{version}.exe"), data = Path.Combine(folder, "data"), program = Path.Combine(folder, "Local", "Programs", "Mnemosyne 2", "Mnemosyne.exe");
        Assert.True(File.Exists(setup), "Run scripts\\build.ps1 -Setup first.");
        using (var app = new Driver(data, size: (1366, 768), env: Env, exe: setup))
        {
            app.Shot("setup");
            app.Click("dialog-install");
            Assert.True(app.Process.WaitForExit(15000));
        }
        Assert.Equal(new FileInfo(setup).Length, new FileInfo(program).Length);
        Assert.Equal(program, Target(Path.Combine(folder, "StartMenu", "Mnemosyne.lnk")), ignoreCase: true);
        Assert.Equal(program, Target(Path.Combine(folder, "Desktop", "Mnemosyne.lnk")), ignoreCase: true);
        // The setup file starts the installed program by itself.
        Process? started = null;
        bool IsIt(Process p)
        {
            try
            {
                return string.Equals(p.MainModule?.FileName, program, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; } // just starting or just gone
        }
        Driver.Wait(() => (started = Process.GetProcessesByName("Mnemosyne").FirstOrDefault(IsIt)) is { } p && Driver.OwnWindow(p.Id) != 0, "the installed program", 45); // Windows checks a new program file before it runs for the first time
        nint window = Driver.OwnWindow(started!.Id);
        bool asked = Driver.AskToClose(started.Id);
        if (!started.WaitForExit(8000))
        {
            started.Refresh();
            Assert.Fail($"The installed program is still open: close sent {asked} to window {window}, now {Driver.OwnWindow(started.Id)} \"{started.MainWindowTitle}\", answers {started.Responding}, processor time {started.TotalProcessorTime.TotalSeconds:0.0} s");
        }
        var remove = new ProcessStartInfo(program, "--uninstall --quiet") { UseShellExecute = false };
        remove.Environment["MNEMOSYNE_INSTALL_TEST"] = folder;
        Process.Start(remove)!.WaitForExit(15000);
        Driver.Wait(() => !File.Exists(program), "the program to be removed", 12);
        Assert.Empty(Directory.GetFiles(Path.Combine(folder, "StartMenu")));
        Assert.Empty(Directory.GetFiles(Path.Combine(folder, "Desktop")));
        Assert.Null(Value(@"Classes\Mnemosyne.Project"));
        Assert.True(Directory.Exists(data)); // settings and pictures stay
    }
}
