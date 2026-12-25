using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;

namespace Mnemosyne.App;

/// <summary>How long things take to appear. Nothing moves when Windows is set to show no animations.</summary>
public static class Motion
{
    public static readonly bool On = SystemParameters.ClientAreaAnimation;
    public static readonly Duration Fast = new(TimeSpan.FromMilliseconds(On ? 90 : 0)), Slow = new(TimeSpan.FromMilliseconds(On ? 220 : 0));

    /// <summary>Lets something fade in. It can be used from the first moment.</summary>
    public static void FadeIn(UIElement e)
    {
        if (On) e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Slow) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
}

/// <summary>The colors: "night", "day", or "windows" for whichever Windows itself uses.</summary>
public static class Look
{
    /// <summary>How big text and buttons should be: 1 is normal, 1.5 is half as big again.</summary>
    public static double Size { get; set; } = 1;

    /// <summary>The wanted size, or less when what needs this much room would not fit any more.</summary>
    public static double Fit(double width, double height, double needWidth, double needHeight) =>
        Math.Max(1, Math.Min(Size, Math.Floor(Math.Min(width / needWidth, height / needHeight) * 20) / 20));

    /// <summary>True when the light colors are in use.</summary>
    public static bool Day { get; private set; }

    /// <summary>Loads the colors and then the styles made with them. Once, before the first window.</summary>
    public static void Load(Application app, string choice)
    {
        Day = choice == "day" || (choice == "windows" && WindowsIsLight());
        foreach (string file in new[] { Day ? "Day.xaml" : "Night.xaml", "Theme.xaml" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/" + file) });
    }

    static bool WindowsIsLight() => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is 1;
}

/// <summary>The frame all windows share: no title bar from Windows, but still its shadow, round corners, edges to pull and Snap.</summary>
public static class Chrome
{
    [StructLayout(LayoutKind.Sequential)]
    struct Box
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int what, uint dpi);
    [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref Track t);

    [StructLayout(LayoutKind.Sequential)]
    struct Track
    {
        public int Size, What;
        public nint Window;
        public int Time;
    }

    static readonly Geometry minimize = Line("M0,5 H10"), maximize = Line("M1.5,0.5 H8.5 A1,1 0 0 1 9.5,1.5 V8.5 A1,1 0 0 1 8.5,9.5 H1.5 A1,1 0 0 1 0.5,8.5 V1.5 A1,1 0 0 1 1.5,0.5 Z"),
        restore = Line("M2.5,2.5 V1.5 A1,1 0 0 1 3.5,0.5 H8.5 A1,1 0 0 1 9.5,1.5 V6.5 A1,1 0 0 1 8.5,7.5 H7.5 M1.5,2.5 H6.5 A1,1 0 0 1 7.5,3.5 V8.5 A1,1 0 0 1 6.5,9.5 H1.5 A1,1 0 0 1 0.5,8.5 V3.5 A1,1 0 0 1 1.5,2.5 Z"), close = Line("M0.5,0.5 L9.5,9.5 M9.5,0.5 L0.5,9.5");

    static Geometry Line(string path)
    {
        var g = Geometry.Parse(path);
        g.Freeze();
        return g;
    }

    static Button WindowButton(string id, string name, Geometry shape, Action click, string style = "WindowBtn")
    {
        var sign = new System.Windows.Shapes.Path { Data = shape, StrokeThickness = 1, Width = 10, Height = 10, SnapsToDevicePixels = true };
        var b = new Button { Style = Ui.Style(style), Content = sign }.Named(id, name).On(click);
        sign.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { Source = b });
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        return b;
    }

    public static Button CloseButton(Window w, string id) => WindowButton(id, "Close", close, w.Close, "CloseBtn");

    /// <summary>Takes away the title bar of Windows. The top part of the window, this high, moves it.</summary>
    public static WindowChrome Apply(Window w, double titleHeight, bool resize)
    {
        var chrome = new WindowChrome { CaptionHeight = titleHeight, GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = default, ResizeBorderThickness = resize ? new Thickness(6) : default, UseAeroCaptionButtons = false };
        WindowChrome.SetWindowChrome(w, chrome);
        return chrome;
    }

    /// <summary>
    /// Minimize, maximize and close for the main window, with the Snap choices of Windows 11 on the middle one.
    /// Call "listen" after every <see cref="Apply"/>: the one who asked last hears Windows first, and the frame would otherwise answer for the button.
    /// </summary>
    public static StackPanel Buttons(Window w, Func<bool> fullScreen, Action leaveFullScreen, out Action listen)
    {
        void Toggle()
        {
            if (fullScreen()) leaveFullScreen();
            else if (w.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(w);
            else SystemCommands.MaximizeWindow(w);
        }
        var middle = WindowButton("window-maximize", "Maximize", maximize, Toggle);
        w.StateChanged += (_, _) =>
        {
            bool big = w.WindowState == WindowState.Maximized;
            ((System.Windows.Shapes.Path)middle.Content).Data = big ? restore : maximize;
            AutomationProperties.SetName(middle, big ? "Restore" : "Maximize");
        };
        HwndSourceHook hook = Hook;
        listen = () =>
        {
            if (PresentationSource.FromVisual(w) is not HwndSource source) return;
            source.RemoveHook(hook);
            source.AddHook(hook);
        };
        return Ui.Line(WindowButton("window-minimize", "Minimize", minimize, () => SystemCommands.MinimizeWindow(w)), middle, CloseButton(w, "window-close"));

        // Windows shows the Snap choices only over something that says it is a maximize button. Then the clicks don't come by themselves any more.
        nint Hook(nint window, int message, nint a, nint b, ref bool handled)
        {
            const int hitTest = 0x84, move = 0xA0, down = 0xA1, up = 0xA2, leave = 0x2A2, isMaximize = 9;
            switch (message)
            {
                case hitTest when middle.IsVisible:
                    var at = middle.PointFromScreen(new Point((short)(b & 0xFFFF), (short)(b >> 16 & 0xFFFF)));
                    if (at.X < 0 || at.Y < 0 || at.X >= middle.ActualWidth || at.Y >= middle.ActualHeight) break;
                    handled = true;
                    return isMaximize;
                case move:
                    middle.Tag = a == isMaximize ? "lit" : null;
                    if (a != isMaximize) break;
                    var t = new Track { Size = Marshal.SizeOf<Track>(), What = 0x12, Window = window }; // tell me when the mouse leaves
                    TrackMouseEvent(ref t);
                    break;
                case leave:
                    middle.Tag = null;
                    break;
                case down when a == isMaximize:
                    handled = true;
                    break;
                case up when a == isMaximize:
                    handled = true;
                    middle.Tag = null;
                    Toggle();
                    break;
            }
            return 0;
        }
    }

    /// <summary>A maximized window is a little larger than the screen; this is how much must stay free at the edges.</summary>
    public static Thickness Overhang(Window w)
    {
        if (w.WindowState != WindowState.Maximized || WindowChrome.GetWindowChrome(w) is null) return default;
        double dpi = VisualTreeHelper.GetDpi(w).PixelsPerInchX;
        double edge = (GetSystemMetricsForDpi(32, (uint)dpi) + GetSystemMetricsForDpi(92, (uint)dpi)) * 96 / dpi;
        return new Thickness(edge);
    }
}

/// <summary>
/// Makes the corners of what lies under it look round, by drawing over them. That costs nothing, while really cutting
/// the corners off the picture area would slow down every movement of the picture.
/// </summary>
public sealed class RoundFrame : FrameworkElement
{
    const double Radius = 12;

    public RoundFrame() => IsHitTestVisible = false;

    protected override void OnRender(DrawingContext dc)
    {
        var all = new Rect(RenderSize);
        if (all.Width < Radius * 2 || all.Height < Radius * 2) return;
        dc.DrawGeometry(Ui.Brush("App"), null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(all, Radius, Radius)));
        all.Inflate(-0.5, -0.5);
        dc.DrawRoundedRectangle(null, new Pen(Ui.Brush("Line"), 1), all, Radius, Radius);
    }
}
