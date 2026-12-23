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
/// Foundation's questions "where is the mouse?" and "is Ctrl down?". Like in Windows itself, the answers follow the
/// messages the program has already taken, so a program that is busy for a moment still sees Ctrl+S as Ctrl+S.
/// Shared memory holds x, y (two ints) for dropping files. It also takes pictures of the program's own windows.
/// </summary>
internal static unsafe class StartupHook
{
    static int* shared;
    static readonly byte[] keys = new byte[256];
    static int mouseX, mouseY;

    public static void Initialize()
    {
        if (Environment.GetEnvironmentVariable("MNEMOSYNE_TEST_HANDS") is not { Length: > 0 } name) return;
        Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", null); // not for programs started from here
        var view = MemoryMappedFile.OpenExisting(name).CreateViewAccessor();
        byte* p = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
        shared = (int*)p;
        SetWindowsHookExW(3, (nint)(delegate* unmanaged<int, nint, Message*, nint>)&Follow, 0, GetCurrentThreadId()); // sees every message taken, also by Windows' own file windows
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
        Answer(ole, "RegisterDragDrop", (nint)(delegate* unmanaged<nint, nint, int>)&RegisterDragDrop);
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; // the graphics card doesn't draw on a hidden desktop
        new Thread(() => Listen(name)) { IsBackground = true }.Start();
    }

    /// <summary>Remembers what each message says about the keys and the mouse, before the program handles it.</summary>
    [UnmanagedCallersOnly]
    static nint Follow(int code, nint removed, Message* m)
    {
        if (code != 0 || removed == 0) return CallNextHookEx(0, code, removed, (nint)m);
        int key = (int)m->Key & 255;
        switch (m->Kind)
        {
            case 0x100 or 0x104 or 0x101 or 0x105:
                byte down = (byte)(m->Kind is 0x100 or 0x104 ? 1 : 0);
                keys[key] = down;
                if (key is >= 0x10 and <= 0x12) keys[0xA0 + (key - 0x10) * 2] = down; // left Shift, left Ctrl, left Alt
                break;
            case >= 0x200 and <= 0x205:
                if (m->Kind is 0x201 or 0x202) keys[1] = (byte)(m->Kind == 0x201 ? 1 : 0);
                if (m->Kind is 0x204 or 0x205) keys[2] = (byte)(m->Kind == 0x204 ? 1 : 0);
                var at = (X: (int)(short)(m->More & 0xFFFF), Y: (int)(short)(m->More >> 16 & 0xFFFF));
                ClientToScreen(m->Window, &at);
                (mouseX, mouseY) = at;
                break;
        }
        return CallNextHookEx(0, code, removed, (nint)m);
    }

    [DllImport("user32.dll")]
    static extern nint SetWindowsHookExW(int kind, nint function, nint module, uint thread);

    [DllImport("user32.dll")]
    static extern nint CallNextHookEx(nint hook, int code, nint a, nint b);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    static extern int ClientToScreen(nint window, void* point);

    [UnmanagedCallersOnly]
    static int GetCursorPos(int* p)
    {
        (p[0], p[1]) = (mouseX, mouseY);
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

    // Dropping files: keeps what the window gave Windows for this, and calls it the way File Explorer's drag does.

    static readonly Dictionary<nint, nint> dropTargets = [];

    [UnmanagedCallersOnly]
    static int RegisterDragDrop(nint window, nint target)
    {
        Marshal.AddRef(target);
        dropTargets[window] = target;
        return 0;
    }

    static void DropFiles(string[] files)
    {
        long at = (uint)shared[0] | (long)shared[1] << 32;
        nint target = dropTargets[new WindowInteropHelper(Application.Current.MainWindow).Handle];
        nint data = Marshal.GetComInterfaceForObject<DataObject, System.Runtime.InteropServices.ComTypes.IDataObject>(new DataObject(DataFormats.FileDrop, files));
        void** does = *(void***)target;
        uint effect = 1 | 2 | 4; // copy, move and link are allowed
        ((delegate* unmanaged<nint, nint, uint, long, uint*, int>)does[3])(target, data, 1, at, &effect);
        effect = 7;
        ((delegate* unmanaged<nint, uint, long, uint*, int>)does[4])(target, 1, at, &effect);
        if (effect == 0) ((delegate* unmanaged<nint, int>)does[5])(target); // not welcome here
        else ((delegate* unmanaged<nint, nint, uint, long, uint*, int>)does[6])(target, data, 0, at, &effect);
        Marshal.Release(data);
    }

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

    /// <summary>The tests write what they want and raise a signal; it is done when the second signal comes.</summary>
    static void Listen(string name)
    {
        using var ask = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-ask");
        using var done = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-done");
        while (true)
        {
            ask.WaitOne();
            var wish = File.ReadAllLines(Path.Combine(Path.GetTempPath(), name + ".txt"));
            string file = wish[^1];
            try
            {
                if (wish[0] == "settle") Application.Current?.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle); // comes after everything that waits
                else if (wish[0] == "drop") Application.Current!.Dispatcher.Invoke(() => DropFiles(wish[1..]));
                else Application.Current!.Dispatcher.Invoke(() => Draw(file), DispatcherPriority.ContextIdle);
            }
            catch (Exception) when (wish[0] == "settle")
            {
                // It is closing.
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
