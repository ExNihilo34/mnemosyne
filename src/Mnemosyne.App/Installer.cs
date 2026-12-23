using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace Mnemosyne.App;

/// <summary>
/// Puts Mnemosyne in the Start menu and on the desktop, for this Windows user only (no administrator needed).
/// The setup file is the program itself: when its name contains "Setup" it first copies itself to a permanent place.
/// </summary>
public static class Installer
{
    /// <summary>Tests install into a folder of their own instead of the real places.</summary>
    static readonly string? test = Environment.GetEnvironmentVariable("MNEMOSYNE_INSTALL_TEST") is { Length: > 0 } t ? Path.GetFullPath(t) : null;

    static readonly string registry = test is null ? @"Software\" : $@"Software\MnemosyneTest\{Path.GetFileName(test)}\";
    static string Classes => registry + @"Classes\";
    static string UninstallKey => registry + @"Microsoft\Windows\CurrentVersion\Uninstall\MnemosyneNative";

    static string Place(Environment.SpecialFolder real, string name) => test is null ? Environment.GetFolderPath(real) : Directory.CreateDirectory(Path.Combine(test, name)).FullName;

    static string StartMenuLink => Path.Combine(Place(Environment.SpecialFolder.Programs, "StartMenu"), "Mnemosyne.lnk");
    static string DesktopLink => Path.Combine(Place(Environment.SpecialFolder.DesktopDirectory, "Desktop"), "Mnemosyne.lnk");

    /// <summary>Where the setup file puts the program. Version 1 used "Mnemosyne", so this is a different folder.</summary>
    public static string InstallFolder => Path.Combine(Place(Environment.SpecialFolder.LocalApplicationData, "Local"), "Programs", "Mnemosyne 2");

    public static bool IsSetupFile => Path.GetFileName(Environment.ProcessPath!).Contains("Setup", StringComparison.OrdinalIgnoreCase);

    /// <summary>Installs and returns the program that the icons open.</summary>
    public static string Install(string version, bool desktop, bool projects)
    {
        string program = Environment.ProcessPath!;
        if (IsSetupFile)
        {
            string target = Path.Combine(InstallFolder, "Mnemosyne.exe");
            Directory.CreateDirectory(InstallFolder);
            File.Copy(program, target, overwrite: true);
            program = target;
            using var k = Registry.CurrentUser.CreateSubKey(UninstallKey);
            k.SetValue("DisplayName", "Mnemosyne");
            k.SetValue("DisplayVersion", version);
            k.SetValue("DisplayIcon", program);
            k.SetValue("Publisher", "Mnemosyne contributors");
            k.SetValue("InstallLocation", InstallFolder);
            k.SetValue("UninstallString", $"\"{program}\" --uninstall");
            k.SetValue("QuietUninstallString", $"\"{program}\" --uninstall --quiet");
            k.SetValue("EstimatedSize", (int)(new FileInfo(program).Length / 1024));
            k.SetValue("NoModify", 1);
            k.SetValue("NoRepair", 1);
        }
        MakeLink(StartMenuLink, program);
        if (desktop) MakeLink(DesktopLink, program);
        // "Open with" lists Mnemosyne for pictures, without taking over the program you normally use for them.
        Set($@"Applications\Mnemosyne.exe\shell\open\command", $"\"{program}\" \"%1\"");
        foreach (string x in Core.ImageFiles.OpenExtensions) Set($@"Applications\Mnemosyne.exe\SupportedTypes", "", x);
        if (projects)
        {
            Set("Mnemosyne.Project", "Mnemosyne project");
            Set(@"Mnemosyne.Project\DefaultIcon", $"\"{program}\",0");
            Set(@"Mnemosyne.Project\shell\open\command", $"\"{program}\" \"%1\"");
            Set(".mnem", "Mnemosyne.Project");
        }
        TellWindows();
        return program;
    }

    static void Set(string key, string value, string? name = null)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Classes + key);
        k.SetValue(name, value);
    }

    static void MakeLink(string file, string program)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
        dynamic link = shell.CreateShortcut(file);
        link.TargetPath = program;
        link.Arguments = "";
        link.WorkingDirectory = Path.GetDirectoryName(program);
        link.IconLocation = program + ",0";
        link.Description = "Mnemosyne image editor";
        link.Save();
    }

    static string? TargetOf(string file)
    {
        if (!File.Exists(file)) return null;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
        return (string)shell.CreateShortcut(file).TargetPath;
    }

    /// <summary>Removes what Install made. Pictures, projects and settings stay.</summary>
    public static void Uninstall()
    {
        string program = Environment.ProcessPath!;
        foreach (string link in new[] { StartMenuLink, DesktopLink })
            if (string.Equals(TargetOf(link), program, StringComparison.OrdinalIgnoreCase)) File.Delete(link);
        using (var k = Registry.CurrentUser.OpenSubKey(Classes + @"Mnemosyne.Project\shell\open\command"))
            if ((k?.GetValue(null) as string)?.Contains(program, StringComparison.OrdinalIgnoreCase) == true)
            {
                Registry.CurrentUser.DeleteSubKeyTree(Classes + "Mnemosyne.Project", false);
                using var ext = Registry.CurrentUser.OpenSubKey(Classes + ".mnem", true);
                if (ext?.GetValue(null) as string == "Mnemosyne.Project") ext.DeleteValue("");
            }
        Registry.CurrentUser.DeleteSubKeyTree(Classes + @"Applications\Mnemosyne.exe", false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        TellWindows();
        if (!string.Equals(Path.GetDirectoryName(program), InstallFolder, StringComparison.OrdinalIgnoreCase)) return;
        // A running program can't delete its own file, so a hidden command does it a moment later. It removes only this file, and the folder if that is then empty.
        Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c ping -n 3 127.0.0.1 >nul & del \"{program}\" & rmdir \"{InstallFolder}\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() })?.Dispose();
    }

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int what, uint flags, nint a, nint b);

    static void TellWindows() => SHChangeNotify(0x08000000, 0, 0, 0); // file kinds changed
}

public partial class MainWindow
{
    /// <summary>A program to start once this window has closed.</summary>
    public string? StartAfterwards { get; private set; }

    /// <summary>Help > Add to Start Menu and Desktop, and the first thing the setup file shows.</summary>
    void InstallDialog()
    {
        bool setup = Installer.IsSetupFile;
        var form = new Form(this, setup ? "Install Mnemosyne" : "Add to Start Menu and Desktop",
        [
            new NoteField(setup ? $"This puts Mnemosyne {Version} on your computer and in the Start menu, for you only. Your pictures, projects and settings stay as they are." : "This puts Mnemosyne in the Start menu, so you can open it like any other program."),
            new CheckField("desktop", "Also put an icon on the desktop", true),
            new CheckField("projects", "Open Mnemosyne projects (.mnem) with a double-click", true),
        ], setup ? "Install" : "Add", 420);
        if (form.Ask() is not { } v) return;
        try
        {
            string program = Installer.Install(Version, v["desktop"]!.GetValue<bool>(), v["projects"]!.GetValue<bool>());
            if (!setup)
            {
                Status("Done. Mnemosyne is in the Start menu now.");
                return;
            }
            StartAfterwards = program;
            Close();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or System.Security.SecurityException)
        {
            Ask.Show(this, "Not finished", "Windows did not allow a part of this.", $"{e.Message}\n\nIf Mnemosyne is already open, close it and try again.", "OK");
        }
    }
}
