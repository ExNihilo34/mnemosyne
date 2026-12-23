using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

/// <summary>
/// Gives the tested program a mouse and keyboard of its own, so tests can run on a desktop nobody sees while the person
/// at the computer keeps the real ones. The tests post ordinary Windows messages; this answers Windows Presentation
/// Foundation's questions "where is the mouse?" and "is Ctrl down?" from a small piece of shared memory:
/// x, y (two ints), then 256 bytes, one for each key. It also takes pictures of the program's own windows.
/// </summary>
internal static unsafe class StartupHook
{
    static int* shared;
    static byte* keys;

    public static void Initialize()
    {
        if (Environment.GetEnvironmentVariable("MNEMOSYNE_TEST_HANDS") is not { Length: > 0 } name) return;
        Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", null); // not for programs started from here
        var view = MemoryMappedFile.OpenExisting(name).CreateViewAccessor();
        byte* p = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
        shared = (int*)p;
        keys = p + 8;
        nint user = NativeLibrary.Load("user32.dll");
        Answer(user, "GetCursorPos", (nint)(delegate* unmanaged<int*, int>)&GetCursorPos);
        Answer(user, "GetKeyState", (nint)(delegate* unmanaged<int, short>)&GetKeyState);
        Answer(user, "GetAsyncKeyState", (nint)(delegate* unmanaged<int, short>)&GetKeyState);
        Answer(user, "TrackMouseEvent", (nint)(delegate* unmanaged<nint, int>)&TrackMouseEvent);
        Answer(user, "TranslateMessage", (nint)(delegate* unmanaged<Message*, int>)&TranslateMessage);
        nint ole = NativeLibrary.Load("ole32.dll");
        Answer(ole, "OleSetClipboard", (nint)(delegate* unmanaged<nint, int>)&SetClipboard);
        Answer(ole, "OleGetClipboard", (nint)(delegate* unmanaged<nint*, int>)&GetClipboard);
        Answer(ole, "OleFlushClipboard", (nint)(delegate* unmanaged<int>)&FlushClipboard);
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; // the graphics card doesn't draw on a hidden desktop
        new Thread(() => TakePictures(name)) { IsBackground = true }.Start();
    }

    [UnmanagedCallersOnly]
    static int GetCursorPos(int* p)
    {
        (p[0], p[1]) = (shared[0], shared[1]);
        return 1;
    }

    [UnmanagedCallersOnly]
    static short GetKeyState(int key) => keys[key & 255] != 0 ? unchecked((short)0x8000) : (short)0;

    [UnmanagedCallersOnly]
    static int TrackMouseEvent(nint what) => 1; // the real mouse is always "outside", which would end every hover

    record struct Message(nint Window, uint Kind, nint Key, nint More);

    /// <summary>Windows would turn Ctrl+S into a typed "s", because its own keyboard has no Ctrl down.</summary>
    [UnmanagedCallersOnly]
    static int TranslateMessage(Message* m)
    {
        if (m->Kind != 0x100 || keys[0x11] != 0 || keys[0x12] != 0) return 0;
        int c = (int)m->Key;
        if (c is 8 or 9 or 13 or 27 or 32 or (>= '0' and <= '9')) PostMessageW(m->Window, 0x102, c, m->More);
        else if (c is >= 'A' and <= 'Z') PostMessageW(m->Window, 0x102, keys[0x10] != 0 ? c : c + 32, m->More);
        return 1;
    }

    [DllImport("user32.dll")]
    static extern int PostMessageW(nint window, uint kind, nint a, nint b);

    // A clipboard of its own: the person's clipboard is shared by all desktops and must stay as they left it.

    static nint copied;

    [UnmanagedCallersOnly]
    static int SetClipboard(nint data)
    {
        if (data != 0) Marshal.AddRef(data);
        if (copied != 0) Marshal.Release(copied);
        copied = data;
        return 0;
    }

    [UnmanagedCallersOnly]
    static int GetClipboard(nint* data)
    {
        *data = copied;
        if (copied == 0) return unchecked((int)0x800401D0); // "can't open the clipboard"
        Marshal.AddRef(copied);
        return 0;
    }

    [UnmanagedCallersOnly]
    static int FlushClipboard() => 0;

    [DllImport("kernel32.dll")]
    static extern bool VirtualProtect(nint at, nint size, uint how, out uint before);

    /// <summary>Lets our own function answer for one of Windows', in this process only.</summary>
    static void Answer(nint library, string function, nint ours)
    {
        byte* at = (byte*)NativeLibrary.GetExport(library, function);
        VirtualProtect((nint)at, 12, 0x40, out uint before);
        (at[0], at[1]) = (0x48, 0xB8); // mov rax, ours
        *(nint*)(at + 2) = ours;
        (at[10], at[11]) = (0xFF, 0xE0); // jmp rax
        VirtualProtect((nint)at, 12, before, out _);
    }

    /// <summary>The tests write a file name and raise a signal; the picture is there when the second signal comes.</summary>
    static void TakePictures(string name)
    {
        using var ask = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-ask");
        using var done = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-done");
        while (true)
        {
            ask.WaitOne();
            string file = File.ReadAllText(Path.Combine(Path.GetTempPath(), name + ".txt"));
            try
            {
                Application.Current.Dispatcher.Invoke(() => Draw(file), DispatcherPriority.ContextIdle);
            }
            catch (Exception e)
            {
                File.WriteAllText(file + ".error.txt", e.ToString());
            }
            done.Set();
        }
    }

    static void Draw(string file)
    {
        var parts = new List<(Rect Place, Visual Root)>();
        foreach (var s in PresentationSource.CurrentSources.OfType<HwndSource>())
            if (s.RootVisual is FrameworkElement { IsVisible: true, ActualWidth: > 0 } root)
            {
                var at = root.PointToScreen(new Point());
                double dpi = s.CompositionTarget.TransformToDevice.M11;
                parts.Add((new Rect(at.X, at.Y, root.ActualWidth * dpi, root.ActualHeight * dpi), root));
            }
        var all = parts.Select(p => p.Place).Aggregate(Rect.Union);
        var together = new DrawingVisual();
        using (var dc = together.RenderOpen())
            foreach (var (place, root) in parts)
            {
                var one = new RenderTargetBitmap((int)Math.Ceiling(place.Width), (int)Math.Ceiling(place.Height), 96 * place.Width / ((FrameworkElement)root).ActualWidth, 96 * place.Width / ((FrameworkElement)root).ActualWidth, PixelFormats.Pbgra32);
                one.Render(root);
                dc.DrawImage(one, new Rect(place.X - all.X, place.Y - all.Y, one.PixelWidth, one.PixelHeight));
            }
        var picture = new RenderTargetBitmap((int)Math.Ceiling(all.Width), (int)Math.Ceiling(all.Height), 96, 96, PixelFormats.Pbgra32);
        picture.Render(together);
        using var f = File.Create(file);
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } }.Save(f);
    }
}
