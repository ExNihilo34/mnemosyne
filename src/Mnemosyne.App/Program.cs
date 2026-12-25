using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Mnemosyne.Core.Services;

namespace Mnemosyne.App;

public partial class App : Application;

/// <summary>
/// Where the program starts. With --mcp it is only the bridge for the Claude desktop app and shows no window.
/// Otherwise one window runs at a time: a second start hands its file to the first one.
/// </summary>
public static class Program
{
    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int process);

    [STAThread]
    public static int Main(string[] args)
    {
        string folder = SettingsStore.DefaultFolder;
        if (args.Contains("--mcp"))
        {
            McpBridge.Main(folder, Environment.ProcessPath!).GetAwaiter().GetResult();
            return 0;
        }
        if (args.Contains("--uninstall"))
        {
            if (args.Contains("--quiet") || MessageBox.Show("Remove Mnemosyne from this computer?\n\nYour pictures, projects and settings stay.", "Mnemosyne", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) Installer.Uninstall();
            return 0;
        }
        string? file = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        if (file is not null) file = Path.GetFullPath(file);

        // Each data folder has its own single window, so tests never meet the real one.
        string name = "Mnemosyne-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(folder).ToLowerInvariant())))[..16];
        var only = new Mutex(true, name, out bool first);
        if (!first)
        {
            if (HandOver(name, file)) return 0;
            MessageBox.Show("Mnemosyne is already running but did not answer. Look for its window, or close it and start again.", "Mnemosyne", MessageBoxButton.OK, MessageBoxImage.Information);
            return 1;
        }

        var app = new App();
        app.InitializeComponent();
        var store = new SettingsStore(folder);
        Look.Load(app, store.Current.Look);
        var window = new MainWindow(store);
        app.DispatcherUnhandledException += (_, e) =>
        {
            window.Trouble(e.Exception);
            e.Handled = true;
        };
        app.SessionEnding += (_, _) => window.SessionEnding();
        _ = Listen(name, path => window.Dispatcher.BeginInvoke(() => window.Welcome(path)));
        if (file is not null) window.Loaded += async (_, _) => await window.OpenPath(file);
        else if (Installer.IsSetupFile) window.ContentRendered += (_, _) => window.Do("help.install");
        app.Run(window);
        only.Dispose(); // the next one may start now
        if (window.StartAfterwards is { } next) Process.Start(new ProcessStartInfo(next) { UseShellExecute = false })?.Dispose();
        else if (window.StartAgain) Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false })?.Dispose();
        return 0;
    }

    static bool HandOver(string name, string? file)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(5000);
            using var r = new BinaryReader(pipe, Encoding.UTF8, leaveOpen: true);
            AllowSetForegroundWindow(r.ReadInt32()); // only the program you just started may give the window the front place
            using var w = new BinaryWriter(pipe);
            w.Write(file ?? "");
            return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static async Task Listen(string name, Action<string> opened)
    {
        while (true)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                await pipe.WriteAsync(BitConverter.GetBytes(Environment.ProcessId)).ConfigureAwait(false);
                using var r = new BinaryReader(pipe, Encoding.UTF8, leaveOpen: true);
                opened(r.ReadString());
            }
            catch (Exception)
            {
                // Whatever went wrong with one visitor, keep listening for the next.
                await Task.Delay(200).ConfigureAwait(false);
            }
        }
    }
}
