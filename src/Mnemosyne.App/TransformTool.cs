using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Mnemosyne.Core;
using SkiaSharp;

namespace Mnemosyne.App;

/// <summary>
/// Free Transform (Ctrl+T): resize, turn, mirror and move what is on a layer. It is a tool without a button,
/// which is on until you apply or cancel. Until then only the view changes, not the layer.
/// </summary>
public sealed class TransformTool : Tool
{
    /// <summary>What a drag does: a side or corner (-1, 0 or 1 in each direction), turning, or moving.</summary>
    readonly record struct Grip(int X, int Y, bool Turn = false)
    {
        public bool Resize => X != 0 || Y != 0;
    }

    sealed record Work(Layer Layer, Layer Piece, IntRect Box, Raster? Rest);
    sealed record Drag(Placement Before, Pointer Start, Grip Grip);

    static readonly Grip[] grips = [new(-1, -1), new(1, -1), new(1, 1), new(-1, 1), new(0, -1), new(1, 0), new(0, 1), new(-1, 0)];
    static readonly Pen dark = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 3)), light = Frozen(new Pen(Brushes.White, 1)), rim = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x2F, 0x4F, 0xB8)), 1.5));

    readonly Action done;
    Work? work;
    Drag? drag;
    Placement how = Placement.None;
    bool keepShape = true;
    int level;
    Cursor cursor = Cursors.SizeAll;

    public TransformTool(IShell shell, Action done) : base(shell, "transform", "Free Transform", Key.None, "Drag a corner to resize, the round handle to turn, the inside to move. Enter applies, Esc cancels.")
    {
        this.done = done;
        Editor.Changed += (c, _) =>
        {
            if (work is null || (c & (Change.Pixels | Change.Layers | Change.Selection | Change.Document)) == 0) return;
            Drop();
            Shell.Status("Free Transform stopped, because the picture changed.");
            this.done();
        };
        View.ViewChanged += () =>
        {
            if (work is not null && LevelNow() != level) Show();
        };
    }

    public bool Active => work is not null;
    public override Cursor Cursor => cursor;
    public override bool HidesSelection => true;

    static double Tenth(double v) => Math.Round(v, 1);

    public override IReadOnlyList<Option> Options =>
    [
        new SliderOption("Width", 0.01, 10, 0.01, () => Math.Abs(how.ScaleX), v => Stretch(v, null), v => $"{Tenth(v * 100):0.#}%", Curved: true),
        new SliderOption("Height", 0.01, 10, 0.01, () => Math.Abs(how.ScaleY), v => Stretch(null, v), v => $"{Tenth(v * 100):0.#}%", Curved: true),
        new SliderOption("Turn", -180, 180, 1, () => how.Angle, v => Set(how with { Angle = v }), v => $"{Tenth(v):0.#}°"),
        new CheckOption("Keep shape", () => keepShape, v => keepShape = v),
        new ButtonOption("Flip H", () => Set(how with { ScaleX = -how.ScaleX }), Tip: "Mirror left to right"),
        new ButtonOption("Flip V", () => Set(how with { ScaleY = -how.ScaleY }), Tip: "Mirror top to bottom"),
        new ButtonOption("Cancel", GiveUp, Tip: "Leave the layer as it was (Esc)"),
        new ButtonOption("Apply", () => _ = Apply(), Primary: true, Tip: "Keep the change (Enter)"),
    ];

    /// <summary>Starts on the active layer. False (with a message) when there is nothing to change.</summary>
    public bool Begin()
    {
        if (LayerToUse() is not { } layer) return false;
        if (Editor.PieceToTransform(layer) is not var (piece, box))
        {
            Shell.Status(Doc.Selection is null ? $"\"{layer.Name}\" is empty. Click a layer with something on it first." : $"Nothing is selected on \"{layer.Name}\". Pick another layer, or press Ctrl+D to work on the whole layer.", problem: true);
            return false;
        }
        var rest = Doc.Selection is { } sel ? Selection.Cut(layer.Pixels, Selection.From(Selection.Invert(sel.Mask))) : null;
        (work, how, cursor) = (new Work(layer, new Layer("piece", piece), box, rest), Placement.None, Cursors.SizeAll);
        // Everything you can grab has to be on screen.
        var p = Screen();
        double edge = 14 * View.Dpi;
        if (p.Any(q => q.X < edge || q.Y < edge || q.X > View.ActualWidth * View.Dpi - edge || q.Y > View.ActualHeight * View.Dpi - edge)) View.Fit(allowEnlarge: false);
        Show();
        Shell.Status(layer.Text is not null && rest is null ? "Resizing keeps the words editable. Turning or stretching them makes them part of the picture." : "Enter applies the change, Esc cancels it.");
        return true;
    }

    // ---------- applying and giving up ----------

    JsonObject Command(Work w) => new()
    {
        ["scale_x"] = how.ScaleX, ["scale_y"] = how.ScaleY, ["angle"] = how.Angle, ["dx"] = how.Dx, ["dy"] = how.Dy, ["layer_id"] = w.Layer.Id,
    };

    async Task Apply()
    {
        if (work is not { } w) return;
        var args = Command(w);
        bool changed = how != Placement.None;
        (work, drag) = (null, null); // the view keeps showing the result until the layer has it
        if (changed && await Shell.Run("transform_layer", args) is not null) Shell.Status("Free Transform done");
        else if (!changed) Shell.Status("Ready");
        View.Preview = null;
        done();
    }

    /// <summary>Applies the change right now, because something else is about to happen.</summary>
    public void Finish()
    {
        if (work is not { } w) return;
        var args = Command(w);
        bool changed = how != Placement.None;
        Drop();
        if (!changed) return;
        try
        {
            Editor.Execute("transform_layer", args);
        }
        catch (CommandException e)
        {
            Shell.Status($"Free Transform was not applied: {e.Message.TrimEnd('.')}.", problem: true);
        }
    }

    void GiveUp()
    {
        if (work is null) return;
        Drop();
        Shell.Status("Free Transform cancelled");
        done();
    }

    /// <summary>Ctrl+Z: first back to how it was, then out of Free Transform.</summary>
    public void StepBack()
    {
        if (how == Placement.None) GiveUp();
        else
        {
            Set(Placement.None);
            Shell.Status("Back to how it was. Press Esc to stop.");
        }
    }

    void Drop()
    {
        (work, drag, how) = (null, null, Placement.None);
        View.Preview = null;
    }

    public override void Leave() => Finish();

    public override void Cancel()
    {
        if (drag is not { } d) return;
        drag = null;
        Set(d.Before);
    }

    // ---------- showing it ----------

    int LevelNow() => Math.Clamp((int)Math.Floor(Math.Log2(1 / (View.Zoom * Math.Max(Math.Abs(how.ScaleX), Math.Abs(how.ScaleY)))) + 0.001), 0, 6);

    void Show()
    {
        if (work is not { } w) return;
        level = LevelNow();
        var px = w.Piece.Mip(level);
        PreviewPart part;
        if (how.OnlyMoved && level == 0) part = new PreviewPart(px, w.Box.X + how.Dx, w.Box.Y + how.Dy, 1);
        else
        {
            var place = SKMatrix.Concat(how.Matrix(w.Box), SKMatrix.Concat(SKMatrix.CreateTranslation(w.Box.X, w.Box.Y), SKMatrix.CreateScale(w.Box.W / (float)px.Width, w.Box.H / (float)px.Height)));
            part = new PreviewPart(px, 0, 0, 1, place);
        }
        View.Preview = new LayerPreview(w.Layer.Id, w.Rest is { } rest ? [new PreviewPart(rest, 0, 0, 1), part] : [part]);
        View.Overlay.InvalidateVisual();
    }

    void Set(Placement next)
    {
        if (work is null) return;
        how = next;
        Show();
        Shell.UpdateOptions();
    }

    void Stretch(double? x, double? y)
    {
        double sx = x is { } a ? a * (how.ScaleX < 0 ? -1 : 1) : how.ScaleX, sy = y is { } b ? b * (how.ScaleY < 0 ? -1 : 1) : how.ScaleY;
        if (keepShape && x is not null) sy *= Math.Abs(sx / how.ScaleX);
        else if (keepShape) sx *= Math.Abs(sy / how.ScaleY);
        Set(how with { ScaleX = Limit(sx), ScaleY = Limit(sy) });
    }

    static double Limit(double s) => (s < 0 ? -1 : 1) * Math.Clamp(Math.Abs(s), 0.002, 100);

    // ---------- the box on screen ----------

    /// <summary>The corners on screen: top left, top right, bottom right, bottom left.</summary>
    Point[] Screen() => [.. how.Corners(work!.Box).Select(p => View.ToScreen(p.X, p.Y))];

    static Point Middle(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    static Point Spot(Point[] c, Grip g)
    {
        Point top = new(c[0].X + (c[1].X - c[0].X) * (g.X + 1) / 2, c[0].Y + (c[1].Y - c[0].Y) * (g.X + 1) / 2), bottom = new(c[3].X + (c[2].X - c[3].X) * (g.X + 1) / 2, c[3].Y + (c[2].Y - c[3].Y) * (g.X + 1) / 2);
        return new(top.X + (bottom.X - top.X) * (g.Y + 1) / 2, top.Y + (bottom.Y - top.Y) * (g.Y + 1) / 2);
    }

    /// <summary>The round handle for turning: above the box, or inside it when there is no room above.</summary>
    (Point From, Point At) Knob(Point[] c)
    {
        Point top = Middle(c[0], c[1]), center = Middle(c[0], c[2]);
        var up = top - center;
        if (up.Length < 1) up = new Vector(0, -1);
        up.Normalize();
        var at = top + up * 26 * View.Dpi;
        double edge = 10 * View.Dpi;
        if (at.X < edge || at.Y < edge || at.X > View.ActualWidth * View.Dpi - edge || at.Y > View.ActualHeight * View.Dpi - edge) at = top - up * 26 * View.Dpi;
        return (top, at);
    }

    Grip Find(Point m)
    {
        var c = Screen();
        double reach = 9 * View.Dpi;
        if ((Knob(c).At - m).Length <= reach + 2) return new(0, 0, Turn: true);
        foreach (var g in grips)
            if (Math.Abs(Spot(c, g).X - m.X) <= reach && Math.Abs(Spot(c, g).Y - m.Y) <= reach) return g;
        // Inside when the mouse is on the same side of all four edges.
        int sides = 0;
        for (int i = 0; i < 4; i++) sides += Math.Sign(Vector.CrossProduct(c[(i + 1) % 4] - c[i], m - c[i]));
        return Math.Abs(sides) == 4 ? default : new(0, 0, Turn: true);
    }

    Cursor CursorFor(Grip g)
    {
        if (g.Turn) return Cursors.Hand;
        if (!g.Resize) return Cursors.SizeAll;
        var c = Screen();
        var way = Spot(c, g) - Middle(c[0], c[2]);
        int eighth = ((int)Math.Round(Math.Atan2(way.Y, way.X) * 4 / Math.PI) + 8) % 4;
        return eighth switch { 0 => Cursors.SizeWE, 1 => Cursors.SizeNWSE, 2 => Cursors.SizeNS, _ => Cursors.SizeNESW };
    }

    public override void DrawOverlay(DrawingContext dc)
    {
        if (work is null) return;
        var c = Screen();
        var outline = new StreamGeometry();
        using (var s = outline.Open())
        {
            s.BeginFigure(c[0], false, true);
            s.PolyLineTo(c[1..], true, true);
        }
        outline.Freeze();
        var (from, knob) = Knob(c);
        foreach (var pen in new[] { dark, light })
        {
            dc.DrawGeometry(null, pen, outline);
            dc.DrawLine(pen, from, knob);
        }
        double r = Math.Round(4.5 * View.Dpi);
        foreach (var g in grips)
        {
            var p = Spot(c, g);
            dc.DrawRectangle(Brushes.White, rim, new Rect(Math.Round(p.X) - r + 0.5, Math.Round(p.Y) - r + 0.5, 2 * r, 2 * r));
        }
        dc.DrawEllipse(Brushes.White, rim, knob, r + 1.5, r + 1.5);
    }

    // ---------- the mouse and the keyboard ----------

    public override void Hover(Pointer p)
    {
        if (work is null) return;
        var next = CursorFor(Find(View.ToScreen(p.X, p.Y)));
        if (next == cursor) return;
        cursor = next;
        View.UpdateCursor();
    }

    public override void Down(Pointer p)
    {
        if (work is not null) drag = new Drag(how, p, Find(View.ToScreen(p.X, p.Y)));
    }

    public override void Up(Pointer p)
    {
        drag = null;
        Hover(p);
    }

    public override void Move(Pointer p)
    {
        if (drag is not { } d || work is not { } w) return;
        var b = d.Before;
        double cx = w.Box.X + w.Box.W / 2.0 + b.Dx, cy = w.Box.Y + w.Box.H / 2.0 + b.Dy; // the middle, before this drag
        if (d.Grip.Turn)
        {
            double turned = (Math.Atan2(p.Y - cy, p.X - cx) - Math.Atan2(d.Start.Y - cy, d.Start.X - cx)) * 180 / Math.PI;
            double angle = b.Angle + turned;
            angle = p.Shift ? Math.Round(angle / 15) * 15 : Math.Round(angle, 1); // Shift: steps of 15 degrees
            angle = ((angle + 180) % 360 + 360) % 360 - 180;
            Set(b with { Angle = angle });
            Shell.Status($"Turned {angle:0.#}°");
            return;
        }
        if (!d.Grip.Resize)
        {
            double dx = Math.Round(p.X - d.Start.X), dy = Math.Round(p.Y - d.Start.Y);
            if (p.Shift && Math.Abs(dx) >= Math.Abs(dy)) dy = 0; // Shift keeps the move straight
            else if (p.Shift) dx = 0;
            Set(b with { Dx = b.Dx + dx, Dy = b.Dy + dy });
            Shell.Status($"Moving by {b.Dx + dx:0}, {b.Dy + dy:0} px");
            return;
        }

        // Resizing is worked out as if the box were not turned.
        var (sin, cos) = Math.SinCos(b.Angle * Math.PI / 180);
        double mx = p.X - d.Start.X, my = p.Y - d.Start.Y, along = mx * cos + my * sin, down = my * cos - mx * sin;
        double width = w.Box.W * b.ScaleX, height = w.Box.H * b.ScaleY;
        double both = p.Alt ? 2 : 1; // Alt: around the middle, so both sides move
        double wide = width + d.Grip.X * along * both, high = height + d.Grip.Y * down * both;
        if (d.Grip.X != 0 && d.Grip.Y != 0 && keepShape != p.Shift)
        {
            // Keep the shape: follow the mouse along the diagonal.
            double k = (wide * width + high * height) / (width * width + height * height);
            (wide, high) = (width * k, height * k);
        }
        double sx = d.Grip.X == 0 && d.Grip.Y != 0 ? b.ScaleX : Limit(wide / w.Box.W), sy = d.Grip.Y == 0 && d.Grip.X != 0 ? b.ScaleY : Limit(high / w.Box.H);
        double ox = 0, oy = 0; // how far the middle moves, so that the other side stays where it is
        if (!p.Alt) (ox, oy) = (d.Grip.X * (sx * w.Box.W - width) / 2, d.Grip.Y * (sy * w.Box.H - height) / 2);
        Set(b with { ScaleX = sx, ScaleY = sy, Dx = b.Dx + ox * cos - oy * sin, Dy = b.Dy + ox * sin + oy * cos });
        Shell.Status($"{Math.Abs(sx) * w.Box.W:0} x {Math.Abs(sy) * w.Box.H:0} px ({Math.Abs(sx) * 100:0}% x {Math.Abs(sy) * 100:0}%)");
    }

    public override bool KeyDown(Key key, ModifierKeys modifiers)
    {
        if (work is null || drag is not null) return false;
        if (key == Key.Enter && modifiers == ModifierKeys.None) _ = Apply();
        else if (key == Key.Escape && modifiers == ModifierKeys.None) GiveUp();
        else if (key is Key.Left or Key.Right or Key.Up or Key.Down && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
        {
            int n = modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
            Set(how with { Dx = how.Dx + (key == Key.Left ? -n : key == Key.Right ? n : 0), Dy = how.Dy + (key == Key.Up ? -n : key == Key.Down ? n : 0) });
        }
        else return false;
        return true;
    }
}
