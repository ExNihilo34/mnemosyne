using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Mnemosyne.Core;

namespace Mnemosyne.App;

/// <summary>Choose what to keep of the picture. The frame can be resized, moved and turned until you press Enter.</summary>
public sealed class CropTool : Tool
{
    /// <summary>The frame: its middle, its size, and how far it is turned (degrees, clockwise).</summary>
    readonly record struct Frame(double X, double Y, double W, double H, double Angle)
    {
        public Point[] Corners()
        {
            var (sin, cos) = Math.SinCos(Angle * Math.PI / 180);
            var (x, y, w, h) = (X, Y, W / 2, H / 2);
            Point At(double a, double b) => new(x + a * cos - b * sin, y + a * sin + b * cos);
            return [At(-w, -h), At(w, -h), At(w, h), At(-w, h)];
        }
    }

    static readonly Brush shade = Frozen(new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)));
    static readonly Pen thirds = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), 1)), thirdsDark = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), 3));

    static readonly (string Id, string Name, double Ratio)[] shapes =
    [
        ("free", "Any shape", 0), ("same", "Same as the picture", -1), ("1:1", "Square (1:1)", 1), ("4:3", "Photo (4:3)", 4 / 3.0), ("3:2", "Photo (3:2)", 1.5), ("16:9", "Wide (16:9)", 16 / 9.0),
        ("3:4", "Upright (3:4)", 0.75), ("4:5", "Upright (4:5)", 0.8), ("2:3", "Upright (2:3)", 2 / 3.0), ("9:16", "Phone (9:16)", 9 / 16.0),
    ];

    Frame? area;
    (double W, double H) wanted; // the size before turning made it smaller
    (Frame Before, Pointer Start, Grip Grip)? drag;
    Point? fresh; // where a new frame starts
    string shape = "free";
    Cursor cursor = Cursors.Cross;

    public CropTool(IShell shell) : base(shell, "crop", "Crop Tool", Key.C, "Drag to choose the area to keep, then press Enter. Drag its handles to adjust it.")
    {
        Editor.Changed += (c, _) =>
        {
            if (area is not null && (c & (Change.Size | Change.Document)) != 0) Clear();
        };
    }

    public override Cursor Cursor => cursor;

    public override IReadOnlyList<Option> Options =>
    [
        new ChoiceOption("Shape", [.. shapes.Select(s => (s.Id, s.Name))], () => shape, PickShape),
        new SliderOption("Straighten", -45, 45, 0.1, () => area?.Angle ?? 0, Straighten, v => $"{Math.Round(v, 1):0.#}°", Home: 0),
        new ButtonOption("Cancel", GiveUp, Tip: "Keep the whole picture (Esc)"),
        new ButtonOption("Crop", Apply, Primary: true, Tip: "Keep only what is inside the frame (Enter)"),
    ];

    /// <summary>Width divided by height, or 0 for any shape.</summary>
    double Ratio => shapes.First(s => s.Id == shape).Ratio is var r && r < 0 ? Doc.Width / (double)Doc.Height : r;

    void PickShape(string id)
    {
        shape = id;
        if (Editor.Doc is null || id == "free" || !Shell.Ready()) return;
        // Show it right away: as big as fits, around the middle of the frame so far.
        var now = area ?? new Frame(Doc.Width / 2.0, Doc.Height / 2.0, 0, 0, 0);
        double r = Ratio, w = area is null ? Doc.Width : wanted.W, h = area is null ? Doc.Height : wanted.H;
        (w, h) = w / h > r ? (h * r, h) : (w, w / r);
        wanted = (w, h);
        Set(Shrink(now with { W = w, H = h }));
    }

    void Straighten(double angle)
    {
        if (Editor.Doc is null || !Shell.Ready()) return;
        if (area is null) PickWhole();
        Set(Shrink(area!.Value with { Angle = angle }));
    }

    void PickWhole()
    {
        double w = Doc.Width, h = Doc.Height, r = Ratio;
        if (r > 0) (w, h) = w / h > r ? (h * r, h) : (w, w / r);
        wanted = (w, h);
        area = new Frame(Doc.Width / 2.0, Doc.Height / 2.0, w, h, 0);
    }

    /// <summary>A turned frame gets as big as it can be without reaching past the picture, up to the size you chose.</summary>
    Frame Shrink(Frame f)
    {
        f = f with { W = wanted.W, H = wanted.H };
        double k = 1;
        foreach (var c in f.Corners())
        {
            double dx = c.X - f.X, dy = c.Y - f.Y;
            if (Math.Abs(dx) > 1e-9) k = Math.Min(k, (dx > 0 ? Doc.Width - f.X : f.X) / Math.Abs(dx));
            if (Math.Abs(dy) > 1e-9) k = Math.Min(k, (dy > 0 ? Doc.Height - f.Y : f.Y) / Math.Abs(dy));
        }
        return f with { W = f.W * k, H = f.H * k };
    }

    /// <summary>Goes from one frame (inside the picture) towards another, as far as the picture reaches.</summary>
    Frame Towards(Frame from, Frame to)
    {
        double t = 1;
        Point[] a = from.Corners(), b = to.Corners();
        for (int i = 0; i < 4; i++)
        {
            t = Math.Min(t, Math.Min(Share(a[i].X, b[i].X, Doc.Width), Share(a[i].Y, b[i].Y, Doc.Height)));
        }
        return new(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t, from.W + (to.W - from.W) * t, from.H + (to.H - from.H) * t, from.Angle);

        static double Share(double p, double q, double end) => q < 0 && q < p ? Math.Max(0, p) / (p - q) : q > end && q > p ? Math.Max(0, end - p) / (q - p) : 1;
    }

    /// <summary>A frame that is not turned lies on whole pixels.</summary>
    Frame Whole(Frame f)
    {
        if (f.Angle != 0) return f;
        double r = Ratio, w = Math.Clamp(Math.Round(f.W), 1, Doc.Width), h = Math.Clamp(Math.Round(r > 0 ? w / r : f.H), 1, Doc.Height);
        double x = Math.Clamp(Math.Round(f.X - f.W / 2), 0, Doc.Width - w), y = Math.Clamp(Math.Round(f.Y - f.H / 2), 0, Doc.Height - h);
        return new(x + w / 2, y + h / 2, w, h, 0);
    }

    void Set(Frame f)
    {
        area = Whole(f);
        View.Overlay.InvalidateVisual();
        Shell.UpdateOptions();
        Tell();
    }

    void Tell()
    {
        if (area is { } f) Shell.Status($"Crop area {f.W:0} x {f.H:0}{(f.Angle != 0 ? $", turned {f.Angle:0.#}°" : "")}. Press Enter to crop, Esc to cancel.");
    }

    void Clear()
    {
        (area, drag, fresh) = (null, null, null);
        if (cursor != Cursors.Cross)
        {
            cursor = Cursors.Cross;
            if (View.Tool == this) View.UpdateCursor();
        }
        View.Overlay.InvalidateVisual();
        if (View.Tool == this) Shell.UpdateOptions();
    }

    void GiveUp()
    {
        if (area is not null) Shell.Status("Crop cancelled");
        Clear();
    }

    public async void Apply()
    {
        if (area is not { } f)
        {
            Shell.Status("Drag on the image to choose the area to keep first.");
            return;
        }
        Clear();
        double w = Math.Max(1, Math.Floor(f.W + 0.001)), h = Math.Max(1, Math.Floor(f.H + 0.001)); // never past the edge of the picture
        var args = new JsonObject { ["x"] = f.X - w / 2, ["y"] = f.Y - h / 2, ["width"] = w, ["height"] = h };
        if (f.Angle != 0) args["angle"] = f.Angle;
        if (await Shell.Run("crop_image", args) is not null) Shell.Status($"Cropped to {w} x {h}");
    }

    // ---------- the mouse and the keyboard ----------

    Point[] Screen(Frame f) => [.. f.Corners().Select(p => View.ToScreen(p.X, p.Y))];

    public override void Hover(Pointer p)
    {
        var next = area is { } f && Editor.Doc is not null && Handles.Find(Screen(f), View.ToScreen(p.X, p.Y), View) is { } g ? Handles.CursorFor(Screen(f), g) : Cursors.Cross;
        if (next == cursor) return;
        cursor = next;
        View.UpdateCursor();
    }

    public override void Down(Pointer p)
    {
        if (!Shell.Ready()) return;
        if (area is { } f && Handles.Find(Screen(f), View.ToScreen(p.X, p.Y), View) is { } grip) drag = (f, p, grip);
        else (fresh, area) = (new(p.X, p.Y), null);
    }

    public override void Move(Pointer p)
    {
        if (fresh is { } a)
        {
            double r = p.Shift ? 1 : Ratio; // Shift: a square
            double ax = Math.Clamp(Math.Round(a.X), 0, Doc.Width), ay = Math.Clamp(Math.Round(a.Y), 0, Doc.Height), w = Math.Abs(p.X - ax), h = Math.Abs(p.Y - ay);
            if (r > 0) (w, h) = w / Math.Max(h, 1e-9) > r ? (w, w / r) : (h * r, h);
            double roomX = p.X < ax ? ax : Doc.Width - ax, roomY = p.Y < ay ? ay : Doc.Height - ay;
            if (r > 0)
            {
                double k = Math.Min(1, Math.Min(roomX / Math.Max(w, 1e-9), roomY / Math.Max(h, 1e-9)));
                (w, h) = (w * k, h * k);
            }
            (w, h) = (Math.Round(Math.Min(w, roomX)), Math.Round(Math.Min(h, roomY)));
            area = w < 1 || h < 1 ? null : new Frame(ax + (p.X < ax ? -w : w) / 2, ay + (p.Y < ay ? -h : h) / 2, w, h, 0);
            wanted = (w, h);
            Tell();
            return;
        }
        if (drag is not { } d) return;
        var b = d.Before;
        if (d.Grip.Turn)
        {
            double angle = Handles.Half(b.Angle + Handles.Angle(b.X, b.Y, p) - Handles.Angle(b.X, b.Y, d.Start));
            Set(Shrink(b with { Angle = Math.Clamp(p.Shift ? Math.Round(angle / 15) * 15 : Math.Round(angle, 1), -45, 45) }));
            return;
        }
        double mx = p.X - d.Start.X, my = p.Y - d.Start.Y;
        if (!d.Grip.Resize)
        {
            var moved = Towards(b, b with { X = b.X + mx }); // one direction at a time, so it slides along the edge
            Set(Towards(moved, moved with { Y = b.Y + my }));
            return;
        }
        var (sin, cos) = Math.SinCos(b.Angle * Math.PI / 180);
        double along = (mx * cos + my * sin) * d.Grip.X, down = (my * cos - mx * sin) * d.Grip.Y;
        double wide = Math.Max(2, b.W + along), high = Math.Max(2, b.H + down), ratio = p.Shift ? 1 : Ratio;
        Frame Sized(Frame from, double w, double h)
        {
            // The other side stays where it is.
            double ox = d.Grip.X * (w - from.W) / 2, oy = d.Grip.Y * (h - from.H) / 2;
            return new(from.X + ox * cos - oy * sin, from.Y + ox * sin + oy * cos, w, h, from.Angle);
        }
        Frame next;
        if (ratio > 0)
        {
            if (d.Grip.X == 0) wide = high * ratio;
            else if (d.Grip.Y == 0) high = wide / ratio;
            else (wide, high) = wide / high > ratio ? (wide, wide / ratio) : (high * ratio, high);
            next = Towards(b, Sized(b, wide, high));
        }
        else
        {
            next = Towards(b, Sized(b, wide, b.H));
            next = Towards(next, Sized(next, next.W, high));
        }
        wanted = (next.W, next.H);
        Set(next);
    }

    public override void Up(Pointer p)
    {
        (fresh, drag) = (null, null);
        if (area is { } r && (r.W < 2 || r.H < 2)) area = null;
        Tell();
        Hover(p);
    }

    public override void Cancel()
    {
        if (drag is { } d) (area, wanted) = (d.Before, (d.Before.W, d.Before.H));
        else area = null;
        (drag, fresh) = (null, null);
        View.Overlay.InvalidateVisual();
        Shell.UpdateOptions();
    }

    public override void Leave() => Clear();

    public override bool KeyDown(Key key, ModifierKeys modifiers)
    {
        if (drag is not null || fresh is not null) return false;
        if (area is not { } f)
        {
            if (key != Key.Enter || modifiers != ModifierKeys.None || Editor.Doc is null) return false;
            Apply(); // says what to do first
            return true;
        }
        if (key is Key.Left or Key.Right or Key.Up or Key.Down && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
        {
            int n = modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
            Set(Towards(f, f with { X = f.X + (key == Key.Left ? -n : key == Key.Right ? n : 0), Y = f.Y + (key == Key.Up ? -n : key == Key.Down ? n : 0) }));
            return true;
        }
        if (modifiers != ModifierKeys.None) return false;
        if (key == Key.Enter) Apply();
        else if (key == Key.Escape) GiveUp();
        else return false;
        return true;
    }

    public override void DrawOverlay(DrawingContext dc)
    {
        if (area is not { } a || Editor.Doc is null) return;
        var c = Screen(a);
        var all = ScreenRect(0, 0, Doc.Width, Doc.Height);
        dc.DrawGeometry(shade, null, Frozen(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), Handles.Outline(c))));
        static Point On(Point p, Point q, int i) => new(p.X + (q.X - p.X) * i / 3, p.Y + (q.Y - p.Y) * i / 3);
        foreach (var pen in new[] { thirdsDark, thirds }) // visible on dark and light pictures
            for (int i = 1; i < 3; i++)
            {
                dc.DrawLine(pen, On(c[0], c[1], i), On(c[3], c[2], i));
                dc.DrawLine(pen, On(c[0], c[3], i), On(c[1], c[2], i));
            }
        Handles.Draw(dc, c, View);
    }
}
