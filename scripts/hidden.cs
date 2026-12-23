// Runs a program on a Windows desktop of its own: windows nobody sees, and no real mouse or keyboard. Used by test.ps1,
// so tests never get in the way of the person at the computer. (A "window station" of its own would also bring a
// separate clipboard, but Windows Presentation Foundation shows no windows there. See Mnemosyne.TestHands for that.)
// Usage: hidden.exe <name> <program> <arguments...>     Waits for the program and passes on its exit code.
using System;
using System.Runtime.InteropServices;
using System.Text;

static class Hidden
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Startup { public int Size; public string R1, Desktop, Title; public int X, Y, W, H, Cx, Cy, Fill, Flags; public short Show, R2; public IntPtr R3, In, Out, Error; }

    [StructLayout(LayoutKind.Sequential)]
    struct Info { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string program, StringBuilder line, IntPtr a, IntPtr b, bool inherit, int flags, IntPtr environment, string folder, ref Startup startup, out Info info);
    [DllImport("kernel32.dll")] static extern int WaitForSingleObject(IntPtr handle, int milliseconds);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr security, string name);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int what, byte[] info, int size);
    [DllImport("kernel32.dll")] static extern int ResumeThread(IntPtr thread);

    static int Fail(string what)
    {
        Console.WriteLine(what + " failed: Windows error " + Marshal.GetLastWin32Error());
        return 99;
    }

    static int Main(string[] args)
    {
        if (CreateDesktop(args[0], IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero) == IntPtr.Zero) return Fail("CreateDesktop");

        // Everything started here ends together with this program.
        IntPtr job = CreateJobObject(IntPtr.Zero, null);
        var limits = new byte[144];
        BitConverter.GetBytes(0x2000).CopyTo(limits, 16);
        SetInformationJobObject(job, 9, limits, limits.Length);

        var startup = new Startup { Desktop = "winsta0\\" + args[0], Flags = 0x100, In = GetStdHandle(-10), Out = GetStdHandle(-11), Error = GetStdHandle(-12) };
        startup.Size = Marshal.SizeOf(typeof(Startup));
        var line = new StringBuilder();
        for (int i = 1; i < args.Length; i++) line.Append(args[i].IndexOfAny(new[] { ' ', '|', '&', ';' }) < 0 ? args[i] : "\"" + args[i] + "\"").Append(' ');
        Info info;
        if (!CreateProcess(null, line, IntPtr.Zero, IntPtr.Zero, true, 4, IntPtr.Zero, null, ref startup, out info)) return Fail("CreateProcess");
        AssignProcessToJobObject(job, info.Process);
        ResumeThread(info.Thread);
        WaitForSingleObject(info.Process, -1);
        int code;
        GetExitCodeProcess(info.Process, out code);
        return code;
    }
}
