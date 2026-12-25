using System.Runtime.InteropServices;

namespace Mnemosyne.UiTests;

/// <summary>Mnemosyne draws its own title bar, so what Windows did there before must be checked here.</summary>
public class TitleBarTests
{
    [DllImport("user32.dll")] static extern nint SendMessageW(nint window, int message, nint a, nint b);
    [DllImport("user32.dll")] static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint window, int how);

    /// <summary>What Windows is told about this spot: 1 = the content, 2 = the title bar, 9 = the maximize button.</summary>
    static nint Spot(Driver app, double x, double y) => SendMessageW(app.Window, 0x84, 0, Place(x, y));

    static nint Place(double x, double y) => (nint)((int)y << 16 | (int)x & 0xFFFF);

    [UiFact]
    public void Title_bar_shows_the_document_and_its_buttons_work()
    {
        using var app = new Driver(size: (1366, 768));
        app.NewImage(300, 200);
        Assert.Equal("Untitled", app.Text("document-name"));
        app.Press("Ctrl+I");
        Driver.Wait(() => app.Has("document-state") && app.Text("document-state") == "Not saved", "\"Not saved\" next to the name");

        string file = Path.Combine(app.Folder, "A picture with quite a long name, as people give them when they want to find it again.mnem");
        app.Press("Ctrl+S");
        app.FileDialog(file);
        Driver.Wait(() => app.Text("document-name").StartsWith("A picture with quite a long name"), "the new name");
        Driver.Wait(() => !app.Has("document-state") || app.Text("document-state") == "", "\"Not saved\" to go");
        app.Shot("title-long-name");

        // The name is part of the title bar, so the window can be moved there. The menus and buttons are not.
        var name = app.Find("document-name").Current.BoundingRectangle;
        Assert.Equal(2, Spot(app, name.X + name.Width / 2, name.Y + name.Height / 2));
        var menu = app.Find("menu-file").Current.BoundingRectangle;
        Assert.Equal(1, Spot(app, menu.X + menu.Width / 2, menu.Y + menu.Height / 2));

        // The middle button tells Windows that it maximizes, so Windows 11 can offer its Snap choices. Its clicks then come this way.
        for (int i = 0; i < 2; i++)
        {
            var middle = app.Find("window-maximize").Current.BoundingRectangle;
            double x = middle.X + middle.Width / 2, y = middle.Y + middle.Height / 2;
            Assert.Equal(9, Spot(app, x, y));
            SendMessageW(app.Window, 0xA1, 9, Place(x, y));
            SendMessageW(app.Window, 0xA2, 9, Place(x, y));
            Driver.Wait(() => IsZoomed(app.Window) == (i == 0), i == 0 ? "the maximized window" : "the normal window");
            Assert.Equal(i == 0 ? "Restore" : "Maximize", app.Find("window-maximize").Current.Name);
            Thread.Sleep(300);
            if (i == 0) app.Shot("title-maximized");
        }

        app.Click("window-minimize");
        Driver.Wait(() => IsIconic(app.Window), "the minimized window");
        ShowWindow(app.Window, 9);
        Driver.Wait(() => !IsIconic(app.Window), "the window to come back");

        app.Click("window-close");
        Assert.True(app.Process.WaitForExit(8000), "The close button should close Mnemosyne");
    }
}
