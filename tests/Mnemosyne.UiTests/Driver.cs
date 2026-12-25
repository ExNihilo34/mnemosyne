using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // there is only one mouse

namespace Mnemosyne.UiTests;

/// <summary>Only runs when asked to, because it takes over the mouse and keyboard.</summary>
public class UiFactAttribute : FactAttribute
{
    public UiFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MNEMOSYNE_UI_TESTS") != "1") Skip = "Set MNEMOSYNE_UI_TESTS=1 to let these tests use the mouse and keyboard.";
    }
}

/// <summary>
/// Runs the real Mnemosyne with a data folder of its own and uses it like a person would.
/// Before every click and key it checks that Mnemosyne is what gets it, so other programs are never touched.
/// </summary>
public sealed class Driver : IDisposable
{
    public Process Process { get; }
    public string Folder { get; }
    public nint Window { get; private set; }
    public AutomationElement Root { get; private set; }
    public static readonly string Shots = Environment.GetEnvironmentVariable("MNEMOSYNE_SHOTS") ?? Path.Combine(Path.GetTempPath(), "mnemosyne-shots");
    readonly bool keepFolder;

    /// <summary>The program to test: the one just built, or another one named in MNEMOSYNE_EXE (such as the finished app folder).</summary>
    public static string Exe { get; } = Environment.GetEnvironmentVariable("MNEMOSYNE_EXE") is { Length: > 0 } other ? Path.GetFullPath(other) : Path.Combine(AppContext.BaseDirectory, "Mnemosyne.exe");

    public Driver(string? folder = null, string? file = null, (int W, int H)? size = null, Dictionary<string, string>? env = null, string? exe = null)
    {
        if (!Hidden) CheckNobodyIsHere(first: true);
        hands = Hidden ? new Hands() : null;
        keepFolder = folder is not null;
        Folder = folder ?? Path.Combine(Path.GetTempPath(), "mnemosyne-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Folder);
        string settings = Path.Combine(Folder, "settings-v2.json");
        // The same tests in other colors, or with bigger text.
        string look = Environment.GetEnvironmentVariable("MNEMOSYNE_TEST_LOOK") is { Length: > 0 } l ? l : "night", bigger = Environment.GetEnvironmentVariable("MNEMOSYNE_TEST_BIGGER") is { Length: > 0 } b ? b : "100";
        if ((look, bigger) != ("night", "100") && !File.Exists(settings)) File.WriteAllText(settings, $"{{\"look\":\"{look}\",\"size\":{bigger}}}");
        Process = Start(Folder, file, env, exe, hands);
        Root = null!;
        Wait(() =>
        {
            Window = OwnWindow(Process.Id);
            return Window != 0;
        }, "the window to open", 20);
        Root = AutomationElement.FromHandle(Window);
        if (!Hidden) SetWindowPos(Window, -1, 0, 0, 0, 0, 0x13); // stay on top of other windows, without moving
        if (Environment.GetEnvironmentVariable("MNEMOSYNE_TEST_SIZE")?.Split('x') is [var wide, var high]) Resize(int.Parse(wide, CultureInfo.InvariantCulture), int.Parse(high, CultureInfo.InvariantCulture)); // the same tests on another screen size
        else if (size is { } s) Resize(s.W, s.H);
        Process.WaitForInputIdle(10000); // on a busy computer the window is there before it listens
        Thread.Sleep(300);
        Front();
    }

    /// <summary>
    /// The window of Mnemosyne itself. Windows gives programs small helper windows (such as the one for the input language),
    /// and "the main window of the process" is sometimes one of those, so this looks at the title.
    /// </summary>
    public static nint OwnWindow(int process)
    {
        nint found = 0;
        EnumWindows((w, _) =>
        {
            GetWindowThreadProcessId(w, out int pid);
            if (pid != process || !IsWindowVisible(w)) return true;
            var title = new System.Text.StringBuilder(300);
            _ = GetWindowTextW(w, title, title.Capacity);
            if (!title.ToString().Contains("Mnemosyne")) return true;
            found = w;
            return false;
        }, 0);
        return found;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(nint w, System.Text.StringBuilder text, int size);

    public static Process Start(string folder, string? file = null, Dictionary<string, string>? env = null, string? exe = null) => Start(folder, file, env, exe, null);

    static Process Start(string folder, string? file, Dictionary<string, string>? env, string? exe, Hands? hands)
    {
        var start = new ProcessStartInfo(exe ?? Exe) { UseShellExecute = false };
        if (file is not null) start.ArgumentList.Add(file);
        start.Environment["MNEMOSYNE_DATA"] = folder;
        start.Environment["MNEMOSYNE_CLAUDE_CONFIG"] = Path.Combine(folder, "claude", "config.json"); // never the real one
        if (hands is not null) (start.Environment["MNEMOSYNE_TEST_HANDS"], start.Environment["DOTNET_STARTUP_HOOKS"]) = (hands.Name, Path.Combine(AppContext.BaseDirectory, "Mnemosyne.TestHands.dll"));
        foreach (var (k, v) in env ?? []) start.Environment[k] = v;
        return Process.Start(start)!;
    }

    public void Resize(int w, int h)
    {
        ShowWindow(Window, 1);
        // On the hidden desktop nothing else can be in front. Raising the window there could put it over a question that is already open.
        SetWindowPos(Window, -1, w > 3000 ? 0 : 40, w > 3000 ? 0 : 40, w, h, Hidden ? 0x14u : 0);
        Thread.Sleep(400);
    }

    public void Maximize()
    {
        ShowWindow(Window, 3);
        Thread.Sleep(600);
    }

    /// <summary>Makes sure the keyboard belongs to Mnemosyne.</summary>
    public void Front()
    {
        if (Hidden) return;
        for (int i = 0; i < 20 && !Mine(GetForegroundWindow()); i++)
        {
            keybd_event(0x87, 0, 0, 0); // Windows only lets a program that just got input change the front window (F24 does nothing)
            keybd_event(0x87, 0, 2, 0);
            SetForegroundWindow(Window);
            Thread.Sleep(100);
        }
    }

    bool Mine(nint window)
    {
        GetWindowThreadProcessId(window, out int pid);
        return pid == Process.Id;
    }

    /// <summary>What a failed test should tell about the window: other programs on the same screen can get in the way.</summary>
    public string Situation => $"[{(Process.HasExited ? "closed" : IsIconic(Window) ? "minimized" : "open")}, {(Mine(GetForegroundWindow()) ? "in front" : "another window is in front")}, step: {(Process.HasExited ? "" : Find("status").Current.ItemStatus)}]";

    /// <summary>On the hidden desktop no window is "in front"; there, the window that gets the keys must be Mnemosyne's.</summary>
    public bool InFront => Hidden ? KeyWindow() == Window : Mine(GetForegroundWindow());

    /// <summary>True when the tests run on a desktop of their own (scripts/test.ps1 does that), without the real mouse and keyboard.</summary>
    static readonly bool Hidden = Environment.GetEnvironmentVariable("MNEMOSYNE_HIDDEN") == "1";
    readonly Hands? hands;

    /// <summary>The pretend mouse and keyboard, shared with StartupHook in Mnemosyne.TestHands.</summary>
    sealed class Hands : IDisposable
    {
        public string Name { get; } = "mnemosyne-hands-" + Guid.NewGuid().ToString("N");
        readonly MemoryMappedFile map;
        readonly MemoryMappedViewAccessor view;
        readonly EventWaitHandle ask, done;
        public int X, Y;

        public Hands()
        {
            map = MemoryMappedFile.CreateNew(Name, 264);
            view = map.CreateViewAccessor();
            (ask, done) = (new(false, EventResetMode.AutoReset, Name + "-ask"), new(false, EventResetMode.AutoReset, Name + "-done"));
        }

        public void Move(int x, int y)
        {
            (X, Y) = (x, y);
            view.Write(0, x);
            view.Write(4, y);
        }

        public void Key(int code, bool down)
        {
            view.Write(8 + code, (byte)(down ? 1 : 0));
            // Windows also keeps "left Ctrl" apart from "Ctrl", and the same for Shift and Alt.
            if (code is >= 0x10 and <= 0x12) view.Write(8 + 0xA0 + (code - 0x10) * 2, (byte)(down ? 1 : 0));
        }

        public bool Down(int code) => view.ReadByte(8 + code) != 0;

        /// <summary>Asks for "picture" with a file name, or "drop" with the files to drop at the mouse.</summary>
        public void Ask(params string[] wish) => Assert.True(Ask(wish, () => false), "no answer to: " + wish[0]);

        public bool Ask(string[] wish, Func<bool> closed)
        {
            string note = Path.Combine(Path.GetTempPath(), Name + ".txt");
            File.WriteAllLines(note, wish);
            ask.Set();
            bool answered = false;
            for (int i = 0; i < 200 && !answered && !closed(); i++) answered = done.WaitOne(100);
            File.Delete(note);
            return answered;
        }

        public void Dispose()
        {
            ask.Dispose();
            done.Dispose();
            view.Dispose();
            map.Dispose();
        }
    }

    /// <summary>
    /// Waits until the program has handled everything it got so far, as a person does before the next click.
    /// Otherwise a key could reach a window that is just closing when the computer is busy.
    /// </summary>
    public void Settle()
    {
        if (hands is null || Process.HasExited) return;
        if (!hands.Ask(["settle"], () => Process.HasExited) && !Process.HasExited) throw new TimeoutException("Mnemosyne didn't react for 20 seconds.");
    }

    nint KeyWindow()
    {
        var g = new GuiThread { Size = Marshal.SizeOf<GuiThread>() };
        GetGUIThreadInfo(GetWindowThreadProcessId(Window, out int _), ref g);
        return g.Focus != 0 ? g.Focus : g.Active != 0 ? g.Active : Window;
    }

    /// <summary>The window that would get the mouse: the one that holds on to it during a drag, or the one under it.</summary>
    nint MouseWindow()
    {
        var g = new GuiThread { Size = Marshal.SizeOf<GuiThread>() };
        GetGUIThreadInfo(GetWindowThreadProcessId(Window, out int _), ref g);
        return g.Capture != 0 ? g.Capture : WindowFromPoint(new Pt { X = hands!.X, Y = hands.Y });
    }

    void PostMouse(int message, int high = 0, bool screen = false)
    {
        nint w = MouseWindow();
        if (w == 0 || !Mine(w)) throw new InvalidOperationException($"Nothing of Mnemosyne is at {hands!.X}, {hands.Y}");
        var p = new Pt { X = hands!.X, Y = hands.Y };
        if (!screen) ScreenToClient(w, ref p);
        int buttons = (hands.Down(1) ? 1 : 0) | (hands.Down(2) ? 2 : 0) | (hands.Down(0x10) ? 4 : 0) | (hands.Down(0x11) ? 8 : 0);
        PostMessage(w, message, (nint)((uint)high << 16 | (uint)buttons), (nint)((uint)(p.Y & 0xFFFF) << 16 | (uint)(p.X & 0xFFFF)));
    }

    void PostKey(ushort code, bool down)
    {
        hands!.Key(code, down);
        bool alt = code == 0x12 || (hands.Down(0x12) && !hands.Down(0x11));
        long more = 1 | (long)MapVirtualKey(code, 0) << 16 | (code is >= 33 and <= 46 ? 1L << 24 : 0) | (alt && code != 0x12 ? 1L << 29 : 0) | (down ? 0 : 3L << 30);
        PostMessage(KeyWindow(), (down ? 0x100 : 0x101) + (alt ? 4 : 0), code, (nint)more);
    }

    // ---------- the person at the computer ----------

    static uint ownInput; // when these tests last used the real mouse or keyboard

    static uint LastInput()
    {
        var l = new LastInputInfo { Size = 8 };
        GetLastInputInfo(ref l);
        return l.Time;
    }

    /// <summary>With the real mouse and keyboard: stops as soon as somebody else uses them, and never starts while somebody is there.</summary>
    static void CheckNobodyIsHere(bool first = false)
    {
        uint last = LastInput();
        if (last == ownInput) return;
        if (first && ownInput == 0 && (uint)Environment.TickCount - last > 120_000) return;
        if (!first && last - ownInput < 60) return; // our own, still arriving
        throw new InvalidOperationException("Somebody is using this computer. Run these tests on the hidden desktop: scripts\\test.ps1 -Window");
    }

    public static void Wait(Func<bool> done, string what, double seconds = 8)
    {
        var limit = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                if (done()) return;
            }
            catch (ElementNotAvailableException) { }
            if (limit.Elapsed.TotalSeconds > seconds) throw new TimeoutException("Waited too long for " + what);
            Thread.Sleep(30);
        }
    }

    // ---------- finding things ----------

    IEnumerable<AutomationElement> Roots()
    {
        // Dialogs and menus are windows of their own.
        foreach (AutomationElement e in AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, Process.Id))) yield return e;
    }

    public AutomationElement? TryFind(string id)
    {
        var by = new PropertyCondition(AutomationElement.AutomationIdProperty, id);
        foreach (var root in Roots())
            if (root.Current.AutomationId == id) return root;
            else if (root.FindFirst(TreeScope.Descendants, by) is { } e) return e;
        return null;
    }

    public AutomationElement Find(string id, double seconds = 5)
    {
        AutomationElement? e = null;
        try
        {
            Wait(() => (e = TryFind(id)) is not null, "\"" + id + "\"", seconds);
        }
        catch (TimeoutException)
        {
            Shot("failed-" + id);
            throw;
        }
        return e!;
    }

    public bool Has(string id) => TryFind(id) is not null;

    public string Text(string id)
    {
        var e = Find(id);
        return e.TryGetCurrentPattern(ValuePattern.Pattern, out var v) ? ((ValuePattern)v).Current.Value : e.Current.Name;
    }

    public string Status => Text("status");

    /// <summary>The last finished step, or "" while Mnemosyne is working on one.</summary>
    public string LastStep => Find("status").Current.ItemStatus is var s && s.StartsWith("Ready. Last step: ") ? s[18..] : "";

    public void WaitStatus(string part, double seconds = 10)
    {
        string last = "";
        try
        {
            Wait(() => (last = Status).Contains(part, StringComparison.OrdinalIgnoreCase), "status", seconds);
        }
        catch (TimeoutException)
        {
            Shot("failed-status");
            throw new TimeoutException($"The status should have said \"{part}\" but says \"{last}\"");
        }
    }

    // ---------- the mouse ----------

    public void MouseTo(double x, double y)
    {
        if (Hidden)
        {
            hands!.Move((int)Math.Round(x), (int)Math.Round(y));
            PostMouse(0x200);
        }
        else
        {
            CheckNobodyIsHere();
            SetCursorPos((int)Math.Round(x), (int)Math.Round(y));
            Send(new Input { Type = 0, Mouse = new MouseInput { Flags = 1 } }); // tells the window that the mouse moved
        }
        Thread.Sleep(12);
    }

    void Check()
    {
        if (Hidden) return;
        GetCursorPos(out var p);
        if (!Mine(GetAncestor(WindowFromPoint(p), 2))) throw new InvalidOperationException($"Something else is at {p.X}, {p.Y}; not clicking there.");
    }

    public void Button(bool down, bool right = false)
    {
        if (down) Check();
        if (Hidden)
        {
            hands!.Key(right ? 2 : 1, down);
            PostMouse(right ? (down ? 0x204 : 0x205) : (down ? 0x201 : 0x202));
        }
        else Send(new Input { Type = 0, Mouse = new MouseInput { Flags = right ? (down ? 8u : 16u) : (down ? 2u : 4u) } });
        Thread.Sleep(15);
    }

    public void ClickAt(double x, double y, int times = 1, bool right = false)
    {
        MouseTo(x, y);
        for (int i = 0; i < times; i++)
        {
            Button(true, right);
            Button(false, right);
        }
        Settle();
        Thread.Sleep(30);
    }

    public void Click(string id, int times = 1) => Click(Find(id), id, times);

    void Click(AutomationElement e, string id, int times = 1)
    {
        if (e.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var s)) ((ScrollItemPattern)s).ScrollIntoView();
        // A window that is just opening still moves to its place; aim when it stands still.
        var r = e.Current.BoundingRectangle;
        for (int i = 0; i < 20; i++)
        {
            Thread.Sleep(40);
            var now = e.Current.BoundingRectangle;
            if (now == r) break;
            r = now;
        }
        if (r.IsEmpty) throw new InvalidOperationException($"\"{id}\" is not on screen");
        ClickAt(r.X + Math.Min(r.Width / 2, 60), r.Y + r.Height / 2, times);
    }

    public void Wheel(int clicks)
    {
        Check();
        if (Hidden) PostMouse(0x20A, clicks * 120, screen: true);
        else Send(new Input { Type = 0, Mouse = new MouseInput { Flags = 0x800, Data = clicks * 120 } });
        Settle();
        Thread.Sleep(40);
    }

    /// <summary>Where a pixel of the picture is on the real screen.</summary>
    public Point OnScreen(double x, double y)
    {
        var e = Find("canvas");
        var r = e.Current.BoundingRectangle;
        var parts = e.Current.ItemStatus.Replace("% at ", " ").Replace(",", "").Split(' ').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray();
        return new Point(r.X + parts[1] + x * parts[0] / 100, r.Y + parts[2] + y * parts[0] / 100);
    }

    /// <summary>The rows of the Layers panel, from the top.</summary>
    public AutomationElement[] Rows() => [.. Find("layer-list").FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Cast<AutomationElement>()];

    public double Zoom => double.Parse(Find("canvas").Current.ItemStatus.Split('%')[0], CultureInfo.InvariantCulture) / 100;

    public void ClickImage(double x, double y, params string[] hold)
    {
        var p = OnScreen(x, y);
        Hold(hold, () => ClickAt(p.X, p.Y));
    }

    /// <summary>Drags over the picture through these points.</summary>
    public void Drag((double X, double Y)[] points, params string[] hold)
    {
        var screen = points.Select(p => OnScreen(p.X, p.Y)).ToArray();
        Hold(hold, () => DragScreen(screen));
    }

    public void DragScreen(params Point[] at) => DragHolding(null, at);

    /// <summary>Drags between places on the screen; "hold" happens at the end, with the button still down.</summary>
    public void DragHolding(Action? hold, params Point[] at)
    {
        MouseTo(at[0].X, at[0].Y);
        Button(true);
        for (int i = 1; i < at.Length; i++)
            for (int s = 1; s <= 8; s++) MouseTo(at[i - 1].X + (at[i].X - at[i - 1].X) * s / 8, at[i - 1].Y + (at[i].Y - at[i - 1].Y) * s / 8);
        hold?.Invoke();
        Button(false);
        Settle();
        Thread.Sleep(40);
    }

    // ---------- the keyboard ----------

    static readonly Dictionary<string, ushort> codes = new()
    {
        ["Ctrl"] = 0x11, ["Shift"] = 0x10, ["Alt"] = 0x12, ["Enter"] = 13, ["Esc"] = 27, ["Space"] = 32, ["Tab"] = 9, ["Delete"] = 0x2E, ["Backspace"] = 8, ["Left"] = 37, ["Up"] = 38, ["Right"] = 39, ["Down"] = 40, ["Home"] = 36, ["End"] = 35,
        ["["] = 0xDB, ["]"] = 0xDD, ["="] = 0xBB, ["-"] = 0xBD, [","] = 0xBC, ["/"] = 0xBF, ["PageUp"] = 33, ["Insert"] = 45,
    };

    static ushort Code(string key) => codes.TryGetValue(key, out ushort c) ? c : key.Length > 1 && key[0] == 'F' ? (ushort)(0x6F + int.Parse(key[1..])) : key[0];

    void KeyEvent(string key, bool down)
    {
        if (down) CheckFront();
        ushort c = Code(key);
        uint flags = down ? 0u : 2u;
        if (c is >= 33 and <= 46 and not 32) flags |= 1; // the arrow block
        if (Hidden) PostKey(c, down);
        else Send(new Input { Type = 1, Key = new KeyInput { Code = c, Scan = (ushort)MapVirtualKey(c, 0), Flags = flags } });
        Thread.Sleep(10);
    }

    void CheckFront()
    {
        if (Hidden) return;
        if (Mine(GetForegroundWindow())) return;
        Front();
        if (!Mine(GetForegroundWindow())) throw new InvalidOperationException("Mnemosyne is not in front; not typing.");
    }

    public void Hold(string[] keys, Action work)
    {
        foreach (string k in keys) KeyEvent(k, true);
        try
        {
            work();
        }
        finally
        {
            foreach (string k in keys.Reverse()) KeyEvent(k, false);
        }
    }

    /// <summary>Presses something like "Ctrl+Shift+S".</summary>
    public void Press(string keys)
    {
        var all = keys.Split('+');
        Hold(all[..^1], () =>
        {
            KeyEvent(all[^1], true);
            KeyEvent(all[^1], false);
        });
        Settle();
        Thread.Sleep(40);
    }

    public void Type(string text)
    {
        CheckFront();
        foreach (char c in text)
        {
            if (c == '\n')
            {
                Press("Enter");
                continue;
            }
            if (Hidden) PostMessage(KeyWindow(), 0x102, c, 1);
            else
            {
                Send(new Input { Type = 1, Key = new KeyInput { Scan = c, Flags = 4 } });
                Send(new Input { Type = 1, Key = new KeyInput { Scan = c, Flags = 6 } });
            }
            Thread.Sleep(4);
        }
        Settle();
        Thread.Sleep(30);
    }

    // ---------- controls ----------

    /// <summary>Picks a menu item by its id, by opening the menus with the mouse.</summary>
    public void Menu(string menu, string id)
    {
        ExpandCollapseState State() => ((ExpandCollapsePattern)Find("menu-" + menu).GetCurrentPattern(ExpandCollapsePattern.Pattern)).Current.ExpandCollapseState;
        Click("menu-" + menu);
        Wait(() => State() == ExpandCollapseState.Expanded, $"the {menu} menu to open");
        Thread.Sleep(60);
        if (TryFind("do-" + id) is null)
        {
            // It is in one of the menus inside this one.
            foreach (AutomationElement sub in Find("menu-" + menu).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem)))
                if (sub.Current.IsEnabled && sub.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out _))
                {
                    Click(sub, id);
                    Thread.Sleep(80);
                    if (TryFind("do-" + id) is not null) break;
                }
        }
        var item = Find("do-" + id);
        if (!item.Current.IsEnabled) throw new InvalidOperationException($"\"{id}\" is greyed out");
        Click(item, id);
        Wait(() => State() == ExpandCollapseState.Collapsed, "the menu to close");
        Thread.Sleep(120);
    }

    public void Set(string id, string text)
    {
        Click(id);
        // Real keys always arrive after the click before them. Posted ones could overtake it on a busy computer.
        var box = Find(id);
        Wait(() => box.Current.HasKeyboardFocus, $"\"{id}\" to get the keyboard");
        Press("Ctrl+A");
        Type(text);
    }

    public AutomationElement OpenChoice(string id)
    {
        var box = Find(id);
        ((ExpandCollapsePattern)box.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        Thread.Sleep(150);
        return box;
    }

    public void Choose(string id, string name)
    {
        var box = OpenChoice(id);
        AutomationElement? item = null;
        Wait(() => (item = box.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Cast<AutomationElement>()
            .FirstOrDefault(i => i.Current.Name.Contains(name) || i.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name)) is not null)) is not null, "the choice " + name);
        ((SelectionItemPattern)item!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        ((ExpandCollapsePattern)box.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();
        Thread.Sleep(100);
    }

    public void NewImage(int w, int h, string background = "White")
    {
        Press("Ctrl+N");
        Set("field-width", w.ToString());
        Set("field-height", h.ToString());
        if (background != "White") Choose("field-background", background);
        Click("dialog-create");
        WaitStatus($"New image, {w} x {h}");
    }

    /// <summary>Like Wait, with a picture and the state of things when it takes too long.</summary>
    void WaitOrShow(Func<bool> done, string what, double seconds = 8)
    {
        try
        {
            Wait(done, what, seconds);
        }
        catch (TimeoutException e)
        {
            Shot("failed-waiting-" + Guid.NewGuid().ToString("N")[..4]);
            throw new TimeoutException(e.Message + " " + Situation + " status: " + Status);
        }
    }

    /// <summary>Types a path into Windows' own Open or Save window.</summary>
    public void FileDialog(string path)
    {
        AutomationElement? dialog = null, box = null;
        WaitOrShow(() =>
        {
            dialog = Root.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "#32770"));
            box = dialog?.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)).Cast<AutomationElement>().FirstOrDefault(e => e.Current.AutomationId is "1001" or "1148");
            return box is not null;
        }, "the file window");
        Thread.Sleep(300);
        // The file window is Windows' own, so it gets Windows' own messages: these words, then a click on its button.
        SendMessageW(box!.Current.NativeWindowHandle, 0xC, 0, path);
        var ok = dialog!.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "1"));
        PostMessage(ok.Current.NativeWindowHandle, 0xF5, 0, 0);
        Thread.Sleep(300);
    }

    /// <summary>Says yes to Windows' question about replacing a file.</summary>
    public void ReplaceFile()
    {
        AutomationElement? Yes() => Root.FindFirst(TreeScope.Descendants, new OrCondition(new PropertyCondition(AutomationElement.AutomationIdProperty, "CommandButton_6"), new PropertyCondition(AutomationElement.AutomationIdProperty, "6")));
        Wait(() => Yes() is not null, "the question about replacing the file");
        // On a busy computer the question can be on the screen before it listens, so ask again until it is gone.
        Wait(() =>
        {
            try
            {
                if (Yes() is not { } yes) return true;
                // The button of Windows' own question; 6 means "Yes".
                nint question = GetAncestor(yes.Current.NativeWindowHandle, 2);
                if (question != 0) PostMessage(question, 0x111, 6, 0);
                else ((InvokePattern)yes.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException) { } // it closed just now
            Thread.Sleep(300);
            return Yes() is null;
        }, "the question about replacing the file to close");
        Thread.Sleep(200);
    }

    /// <summary>Saves a copy and reads it back, to check what is really in the picture.</summary>
    public Picture Export()
    {
        string file = Path.Combine(Folder, "export-" + Guid.NewGuid().ToString("N")[..6] + ".png");
        Press("Ctrl+Shift+S");
        FileDialog(file);
        WaitStatus("Saved " + Path.GetFileName(file));
        return new Picture(File.ReadAllBytes(file));
    }

    // ---------- pictures of the window ----------

    public void Shot(string name)
    {
        Directory.CreateDirectory(Shots);
        Thread.Sleep(250);
        if (Hidden)
        {
            hands!.Ask("picture", Path.Combine(Shots, name + ".png"));
            return;
        }
        // Only Mnemosyne's own windows are drawn, one over the other, never what other programs show on the screen.
        var mine = new List<(nint Window, Box Place)>();
        EnumWindows((w, _) =>
        {
            if (Mine(w) && IsWindowVisible(w) && !IsIconic(w) && GetWindowRect(w, out var at) && at.Right > at.Left && at.Bottom > at.Top) mine.Insert(0, (w, at));
            return true;
        }, 0);
        if (mine.Count == 0) return;
        DwmGetWindowAttribute(Window, 9, out var r, 16);
        foreach (var (w, _) in mine)
            if (DwmGetWindowAttribute(w, 9, out var seen, 16) == 0) r = new Box { Left = Math.Min(r.Left, seen.Left), Top = Math.Min(r.Top, seen.Top), Right = Math.Max(r.Right, seen.Right), Bottom = Math.Max(r.Bottom, seen.Bottom) };
        nint screen = GetDC(0), memory = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, r.Right - r.Left, r.Bottom - r.Top), old = SelectObject(memory, bitmap);
        foreach (var (w, at) in mine)
        {
            int wide = at.Right - at.Left, high = at.Bottom - at.Top;
            nint one = CreateCompatibleDC(screen), part = CreateCompatibleBitmap(screen, wide, high), before = SelectObject(one, part);
            PrintWindow(w, one, 2);
            DwmGetWindowAttribute(w, 9, out var seen, 16); // without the invisible border
            BitBlt(memory, seen.Left - r.Left, seen.Top - r.Top, seen.Right - seen.Left, seen.Bottom - seen.Top, one, seen.Left - at.Left, seen.Top - at.Top, 0x00CC0020);
            SelectObject(one, before);
            DeleteObject(part);
            DeleteDC(one);
        }
        SelectObject(memory, old);
        var image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        DeleteObject(bitmap);
        DeleteDC(memory);
        _ = ReleaseDC(0, screen);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        using var file = File.Create(Path.Combine(Shots, name + ".png"));
        png.Save(file);
    }

    /// <summary>Drops files on the middle of the window, like dragging them there from File Explorer.</summary>
    public void DropFiles(params string[] files)
    {
        if (!Hidden) throw new InvalidOperationException("Only on the hidden desktop: scripts\\test.ps1 -Window");
        var r = Find("canvas").Current.BoundingRectangle;
        hands!.Move((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
        hands.Ask(["drop", .. files]);
    }

    public static bool CanDrop => Hidden;

    /// <summary>What Windows does when the computer shuts down.</summary>
    public void WindowsShutsDown()
    {
        EnumWindows((w, _) =>
        {
            if (!Mine(w)) return true;
            if (SendMessageTimeoutW(w, 0x11, 0, 0, 0, 8000, out nint may) != 0) SendMessageTimeoutW(w, 0x16, may, 0, 0, 8000, out _);
            return true;
        }, 0);
        if (!Process.WaitForExit(3000)) Process.Kill(); // so does Windows
    }

    [DllImport("user32.dll")] static extern nint SendMessageTimeoutW(nint w, int msg, nint a, nint b, int flags, int milliseconds, out nint result);

    public void AskToClose() => PostMessage(Window, 0x10, 0, 0);

    /// <summary>Asks the window of this program to close, as its X does. False when there is no window or it takes no messages.</summary>
    public static bool AskToClose(int process) => OwnWindow(process) is var w and not 0 && PostMessage(w, 0x10, 0, 0);

    public void Close(string? answer = null)
    {
        PostMessage(Window, 0x10, 0, 0);
        if (answer is not null) Click("dialog-" + answer);
        Assert.True(Process.WaitForExit(8000), "Mnemosyne should have closed");
    }

    /// <summary>The process that has this data folder open, found the way a second start finds it.</summary>
    public static int RunningIn(string folder)
    {
        string name = "Mnemosyne-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(folder).ToLowerInvariant())))[..16];
        using var pipe = new System.IO.Pipes.NamedPipeClientStream(".", name, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.CurrentUserOnly);
        pipe.Connect(15000);
        using var r = new BinaryReader(pipe, System.Text.Encoding.UTF8, leaveOpen: true);
        int id = r.ReadInt32();
        using var w = new BinaryWriter(pipe);
        w.Write("");
        return id;
    }

    public void Kill()
    {
        Process.Kill();
        Process.WaitForExit();
    }

    public void Dispose()
    {
        if (!Process.HasExited) Kill();
        Process.Dispose();
        hands?.Dispose();
        for (int i = 0; i < 10 && !keepFolder && Directory.Exists(Folder); i++)
        {
            try
            {
                Directory.Delete(Folder, true);
            }
            catch (IOException)
            {
                Thread.Sleep(100);
            }
        }
    }

    // ---------- Windows ----------

    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MouseInput { public int X, Y, Data; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] struct KeyInput { public ushort Code, Scan; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Input
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(8)] public MouseInput Mouse;
        [FieldOffset(8)] public KeyInput Key;
    }

    static void Send(Input i)
    {
        CheckNobodyIsHere();
        SendInput(1, [i], 40);
        Thread.Sleep(2);
        ownInput = LastInput();
    }

    [StructLayout(LayoutKind.Sequential)] struct LastInputInfo { public uint Size, Time; }
    [StructLayout(LayoutKind.Sequential)] struct GuiThread { public int Size, Flags; public nint Active, Focus, Capture, Menu, MoveSize, Caret; public Box CaretPlace; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint SendMessageW(nint w, int msg, nint a, string b);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInputInfo l);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(int thread, ref GuiThread g);
    [DllImport("user32.dll")] static extern bool ScreenToClient(nint w, ref Pt p);

    [DllImport("user32.dll")] static extern uint SendInput(int n, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Pt p);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Pt p);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint w, int how);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(nint w, out int pid);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint w);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint w, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint w, int how);
    [DllImport("user32.dll")] static extern bool PostMessage(nint w, int msg, nint a, nint b);
    [DllImport("user32.dll")] static extern int MapVirtualKey(int code, int how);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
    [DllImport("user32.dll")] static extern nint GetDC(nint w);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint w, nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, uint how);
    delegate bool EachWindow(nint w, nint extra);
    [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow each, nint extra);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint w);
    [DllImport("user32.dll")] static extern bool IsIconic(nint w);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint w, out Box r);
    [DllImport("user32.dll")] static extern bool PrintWindow(nint w, nint dc, uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint w, int what, out Box value, int size);
}

/// <summary>A saved picture, to look at its pixels.</summary>
public sealed class Picture
{
    readonly byte[] data;
    public int Width { get; }
    public int Height { get; }

    public Picture(byte[] file)
    {
        var f = new FormatConvertedBitmap(BitmapDecoder.Create(new MemoryStream(file), BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
        (Width, Height) = (f.PixelWidth, f.PixelHeight);
        data = new byte[Width * Height * 4];
        f.CopyPixels(data, Width * 4, 0);
    }

    /// <summary>A pixel as "#rrggbb", or "clear".</summary>
    public string At(int x, int y)
    {
        int i = (y * Width + x) * 4;
        return data[i + 3] == 0 ? "clear" : $"#{data[i + 2]:x2}{data[i + 1]:x2}{data[i]:x2}";
    }

    public int Count(Func<string, bool> which)
    {
        int n = 0;
        for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++) if (which(At(x, y))) n++;
        return n;
    }
}
