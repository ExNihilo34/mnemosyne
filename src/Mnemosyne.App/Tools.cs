using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Mnemosyne.Core;
using SkiaSharp;

namespace Mnemosyne.App;

/// <summary>What the tools need from the window around them.</summary>
public interface IShell
{
    Editor Editor { get; }
    CanvasView View { get; }
    Palette Palette { get; }
    ToolSettings Settings { get; }
    void Status(string text, bool problem = false);
    /// <summary>Runs a command and shows any problem in the status bar. Null when it failed.</summary>
    Task<JsonObject?> Run(string command, JsonObject? args = null);
    /// <summary>The picture is open and not being worked on; otherwise says why not.</summary>
    bool Ready();
    void RefreshOptions();
    /// <summary>Shows the current values in the bar above the picture again.</summary>
    void UpdateOptions();
}

/// <summary>One of the tools in the bar on the left.</summary>
public abstract class Tool(IShell shell, string id, string name, Key key, string hint)
{
    protected IShell Shell => shell;
    protected Editor Editor => shell.Editor;
    protected ImageDocument Doc => shell.Editor.Doc!;
    protected CanvasView View => shell.View;

    public string Id => id;
    public string Name => name;
    public Key Key => key;
    public string Hint => hint;
    public virtual Cursor Cursor => Cursors.Cross;
    public virtual IReadOnlyList<Option> Options => [];
    /// <summary>The brush whose size the [ and ] keys change.</summary>
    public virtual BrushOptions? Brush => null;
    /// <summary>It works on the mask of a layer when you are working on that.</summary>
    public virtual bool PaintsOnMask => false;
    /// <summary>The dashed line around the selection would be in the way.</summary>
    public virtual bool HidesSelection => false;

    public virtual void Down(Pointer p) { }
    public virtual void Move(Pointer p) { }
    public virtual void Up(Pointer p) { }
    public virtual void Hover(Pointer p) { }
    /// <summary>Gives up what is being dragged.</summary>
    public virtual void Cancel() { }
    /// <summary>Another tool was picked.</summary>
    public virtual void Leave() { }
    /// <summary>Returns true when the tool used the key.</summary>
    public virtual bool KeyDown(Key key, ModifierKeys modifiers) => false;
    /// <summary>Draws on top of the picture, in screen pixels.</summary>
    public virtual void DrawOverlay(DrawingContext dc) { }

    /// <summary>The layer to work on, or null (with a message) when it can't be used now.</summary>
    protected Layer? LayerToUse()
    {
        if (!shell.Ready()) return null;
        var layer = Doc.ActiveLayer;
        if (layer.Adjustment is not null && !(PaintsOnMask && Doc.MaskActive))
        {
            shell.Status(layer.Mask is null && PaintsOnMask ? $"\"{layer.Name}\" changes the whole picture. Give it a mask (the button with the dot) to paint where it works." : $"\"{layer.Name}\" is an adjustment layer. Click a layer with a picture first.", problem: true);
            return null;
        }
        if (layer.Visible) return layer;
        shell.Status("The active layer is hidden. Show it (click its eye) to work on it.", problem: true);
        return null;
    }

    static readonly Pen white = MakePen(Brushes.White, 0), black = MakePen(Brushes.Black, 4), thinWhite = Frozen(new Pen(Brushes.White, 1)), thinBlack = Frozen(new Pen(Brushes.Black, 1));

    static Pen MakePen(Brush brush, double offset) => Frozen(new Pen(brush, 1) { DashStyle = new DashStyle([4, 4], offset), DashCap = PenLineCap.Flat });

    protected static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    /// <summary>A black and white dashed line, visible on any picture.</summary>
    protected static void Dashed(DrawingContext dc, Geometry g)
    {
        dc.DrawGeometry(null, white, g);
        dc.DrawGeometry(null, black, g);
    }

    protected void DrawBrush(DrawingContext dc, double size)
    {
        if (View.Mouse is not { } m || View.SpaceHeld) return;
        double r = Math.Max(1, size / 2 * View.Zoom);
        dc.DrawEllipse(null, thinBlack, m, r, r);
        dc.DrawEllipse(null, thinWhite, m, r + 1, r + 1);
        if (r > 60) // a small cross marks the middle of a big brush
        {
            dc.DrawLine(thinBlack, new Point(m.X - 4, m.Y + 1), new Point(m.X + 4, m.Y + 1));
            dc.DrawLine(thinWhite, new Point(m.X - 4, m.Y), new Point(m.X + 4, m.Y));
            dc.DrawLine(thinWhite, new Point(m.X, m.Y - 4), new Point(m.X, m.Y + 4));
        }
    }

    protected Rect ScreenRect(double x, double y, double w, double h)
    {
        var a = View.ToScreen(x, y);
        return new Rect(Math.Round(a.X) + 0.5, Math.Round(a.Y) + 0.5, Math.Max(0, Math.Round(w * View.Zoom)), Math.Max(0, Math.Round(h * View.Zoom)));
    }

    /// <summary>The nearest direction in steps of 45 degrees.</summary>
    protected static Point Snap45(Point a, Point b)
    {
        double angle = Math.Round(Math.Atan2(b.Y - a.Y, b.X - a.X) / (Math.PI / 4)) * (Math.PI / 4);
        double length = (b - a).Length;
        return new Point(a.X + Math.Cos(angle) * length, a.Y + Math.Sin(angle) * length);
    }

    /// <summary>The box between two points; square keeps both sides equal.</summary>
    protected static Rect Box(Point a, Point b, bool square)
    {
        double w = b.X - a.X, h = b.Y - a.Y;
        if (square)
        {
            double s = Math.Max(Math.Abs(w), Math.Abs(h));
            (w, h) = (w < 0 ? -s : s, h < 0 ? -s : s);
        }
        double x1 = Math.Round(Math.Min(a.X, a.X + w)), y1 = Math.Round(Math.Min(a.Y, a.Y + h));
        return new Rect(x1, y1, Math.Round(Math.Abs(w)), Math.Round(Math.Abs(h)));
    }
}

public sealed class HandTool(IShell s) : Tool(s, "hand", "Hand Tool", Key.H, "Drag to move around the image. Tip: hold Space with any tool.")
{
    public override Cursor Cursor => Cursors.Hand;
}

public sealed class ZoomTool(IShell s) : Tool(s, "zoom", "Zoom Tool", Key.Z, "Click to zoom in, Alt+click to zoom out. Ctrl+mouse wheel also zooms.")
{
    public override IReadOnlyList<Option> Options => [new ButtonOption("Fit on Screen", () => View.Fit()), new ButtonOption("100%", View.ActualPixels)];

    public override void Down(Pointer p)
    {
        var at = View.ToScreen(p.X, p.Y);
        if (p.Alt) View.ZoomOut(at);
        else View.ZoomIn(at);
    }
}

// ---------- painting ----------

public sealed class BrushTool(IShell s, StrokeKind kind) : Tool(s,
    kind switch { StrokeKind.Paint => "brush", StrokeKind.Erase => "eraser", _ => "clone" },
    kind switch { StrokeKind.Paint => "Brush Tool", StrokeKind.Erase => "Eraser Tool", _ => "Clone Stamp Tool" },
    kind switch { StrokeKind.Paint => Key.B, StrokeKind.Erase => Key.E, _ => Key.S },
    kind switch
    {
        StrokeKind.Clone => "Alt+click the spot to copy from, then paint to copy it somewhere else.",
        StrokeKind.Paint => "[ and ] change the size. Shift+click draws a straight line. Alt+click picks a color.",
        _ => "[ and ] change the size. Shift+click erases in a straight line.",
    })
{
    Point? last; // the end of the last stroke, for Shift+click lines
    ImageDocument? lastDoc;
    Point? source; // Clone Stamp: where to copy from
    (int X, int Y)? offset;
    bool picking;

    public override bool PaintsOnMask => true;
    public override BrushOptions Brush => kind switch { StrokeKind.Paint => Shell.Settings.Brush, StrokeKind.Erase => Shell.Settings.Eraser, _ => Shell.Settings.Clone };
    public override IReadOnlyList<Option> Options => Brush.List();
    public override Cursor Cursor => Cursors.Cross;

    void Forget()
    {
        if (lastDoc == Editor.Doc) return;
        (last, source, offset, lastDoc) = (null, null, null, Editor.Doc);
    }

    public override void Down(Pointer p)
    {
        picking = false;
        if (LayerToUse() is not { } layer) return;
        Forget();
        if (p.Alt && kind == StrokeKind.Paint)
        {
            picking = true;
            EyedropperTool.Pick(Shell, p with { Alt = false });
            return;
        }
        if (kind == StrokeKind.Clone)
        {
            if (p.Alt)
            {
                if (!Doc.Bounds.Contains(p.X, p.Y)) return;
                (source, offset) = (new Point(p.X, p.Y), null);
                Shell.Status("Now paint where the copy should go.");
                return;
            }
            if (source is null)
            {
                Shell.Status("Hold Alt and click the spot to copy from first.", problem: true);
                return;
            }
            offset ??= ((int)Math.Round(source.Value.X - p.X), (int)Math.Round(source.Value.Y - p.Y));
        }
        // Paint on a text layer gets a layer of its own, or the words could never be edited again.
        bool own = kind == StrokeKind.Paint && layer.Text is not null && !Doc.MaskActive;
        if (own) Shell.Status("Painting on a new layer, so your words can still be edited.");
        Editor.BeginStroke(own ? layer : Doc.PaintLayer, new StrokeSettings
        {
            Kind = kind, Size = Brush.Size, Hardness = Brush.Hardness, Opacity = Brush.Opacity, Color = CssColor.Parse(Shell.Palette.Foreground),
            OffsetX = offset?.X ?? 0, OffsetY = offset?.Y ?? 0,
        }, onNewLayer: own);
        if (p.Shift && last is { } from) Editor.AddToStroke(from.X, from.Y);
        Move(p);
    }

    public override void Move(Pointer p)
    {
        if (picking) EyedropperTool.Pick(Shell, p with { Alt = false });
        if (!Editor.InStroke) return;
        Editor.AddToStroke(p.X, p.Y);
        last = new Point(p.X, p.Y);
    }

    public override void Up(Pointer p)
    {
        picking = false;
        if (!Editor.InStroke) return;
        Editor.EndStroke(kind switch { StrokeKind.Paint => "Brush", StrokeKind.Erase => "Eraser", _ => "Clone Stamp" });
    }

    public override void Cancel() => Editor.CancelStroke();

    public override void DrawOverlay(DrawingContext dc)
    {
        DrawBrush(dc, Brush.Size);
        if (kind != StrokeKind.Clone || source is not { } s || lastDoc != Editor.Doc) return;
        // A cross shows where the copy comes from.
        var at = offset is { } o && View.Mouse is { } m ? View.ToScreen(View.ToImage(m).X + o.X, View.ToImage(m).Y + o.Y) : View.ToScreen(s.X, s.Y);
        var cross = new StreamGeometry();
        using (var g = cross.Open())
        {
            g.BeginFigure(new Point(at.X - 8, at.Y), false, false);
            g.LineTo(new Point(at.X + 8, at.Y), true, false);
            g.BeginFigure(new Point(at.X, at.Y - 8), false, false);
            g.LineTo(new Point(at.X, at.Y + 8), true, false);
        }
        dc.DrawGeometry(null, Frozen(new Pen(Brushes.Black, 3)), cross);
        dc.DrawGeometry(null, Frozen(new Pen(Brushes.White, 1)), cross);
    }
}

/// <summary>Makes parts of a photo lighter, darker, more or less colorful, softer or sharper, only where you paint.</summary>
public sealed class RetouchTool(IShell s) : Tool(s, "retouch", "Retouch Brush Tool", Key.O, "Paint over a part to change only that. Go over it again for more. [ and ] change the size.")
{
    static readonly (string Id, string Name)[] effects = [("lighten", "Lighten"), ("darken", "Darken"), ("vivid", "More color"), ("fade", "Less color"), ("soften", "Soften"), ("sharpen", "Sharpen")];

    Point? last; // the end of the last stroke, for Shift+click lines
    ImageDocument? lastDoc;

    public override BrushOptions Brush => Shell.Settings.Retouch;
    public override Cursor Cursor => Cursors.Cross;

    public override IReadOnlyList<Option> Options =>
    [
        new ChoiceOption("Effect", effects, () => Shell.Settings.RetouchEffect, v => Shell.Settings.RetouchEffect = v, 118),
        Brush.SizeOption,
        new SliderOption("Strength", 0.05, 1, 0.01, () => Brush.Opacity, v => Brush.Opacity = v, v => $"{v * 100:0}%", Home: 0.4),
        Brush.HardnessOption,
    ];

    public override void Down(Pointer p)
    {
        if (LayerToUse() is not { } layer) return;
        if (layer.Text is not null)
        {
            Shell.Status("The Retouch Brush is for pictures, not for words. Click the layer with the picture first.", problem: true);
            return;
        }
        if (lastDoc != Editor.Doc) (last, lastDoc) = (null, Editor.Doc);
        Editor.BeginStroke(layer, new StrokeSettings { Kind = StrokeKind.Retouch, Retouch = Enum.Parse<RetouchKind>(Shell.Settings.RetouchEffect, ignoreCase: true), Size = Brush.Size, Hardness = Brush.Hardness, Opacity = Brush.Opacity });
        if (p.Shift && last is { } from) Editor.AddToStroke(from.X, from.Y);
        Move(p);
    }

    public override void Move(Pointer p)
    {
        if (!Editor.InStroke) return;
        Editor.AddToStroke(p.X, p.Y);
        last = new Point(p.X, p.Y);
    }

    public override void Up(Pointer p)
    {
        if (Editor.InStroke) Editor.EndStroke(effects.First(e => e.Id == Shell.Settings.RetouchEffect).Name);
    }

    public override void Cancel() => Editor.CancelStroke();
    public override void DrawOverlay(DrawingContext dc) => DrawBrush(dc, Brush.Size);
}

public sealed class EyedropperTool(IShell s) : Tool(s, "eyedropper", "Eyedropper Tool", Key.I, "Click to pick a color. Alt+click picks the background color.")
{
    public override void Down(Pointer p) => Pick(Shell, p);
    public override void Move(Pointer p) => Pick(Shell, p);

    internal static void Pick(IShell shell, Pointer p)
    {
        if (!shell.Ready() || !shell.Editor.Doc!.Bounds.Contains(p.X, p.Y)) return;
        var c = shell.Editor.SampleColor((int)p.X, (int)p.Y);
        if (c.A == 0)
        {
            shell.Status("That spot is empty (see-through), so there is no color to pick.");
            return;
        }
        string hex = CssColor.ToHex(c.R, c.G, c.B);
        if (p.Alt) shell.Palette.Set(background: hex);
        else shell.Palette.Set(foreground: hex);
        shell.Status($"Picked {hex} as the {(p.Alt ? "background" : "foreground")} color");
    }
}

public sealed class BucketTool(IShell s) : Tool(s, "bucket", "Paint Bucket Tool", Key.K, "Click to fill an area of similar color with the foreground color.")
{
    public override bool PaintsOnMask => true;

    public override IReadOnlyList<Option> Options
    {
        get
        {
            var o = Shell.Settings;
            return
            [
                new SliderOption("Tolerance", 0, 255, 1, () => o.BucketTolerance, v => o.BucketTolerance = v, v => $"{v:0}"),
                new CheckOption("Contiguous", () => o.BucketContiguous, v => o.BucketContiguous = v),
                new CheckOption("Sample all layers", () => o.BucketAllLayers, v => o.BucketAllLayers = v),
            ];
        }
    }

    public override void Down(Pointer p)
    {
        if (LayerToUse() is null || !Doc.Bounds.Contains(p.X, p.Y)) return;
        var o = Shell.Settings;
        _ = Shell.Run("fill_area", new JsonObject
        {
            ["x"] = (int)p.X, ["y"] = (int)p.Y, ["color"] = Shell.Palette.Foreground, ["tolerance"] = o.BucketTolerance,
            ["contiguous"] = o.BucketContiguous, ["sample_all_layers"] = o.BucketAllLayers,
        });
    }
}

/// <summary>Paint over something, and it is replaced with what is around it.</summary>
public sealed class HealTool(IShell s) : Tool(s, "heal", "Healing Brush Tool", Key.J, "Paint over a spot, a wire or a small object to make it disappear. [ and ] change the size.")
{
    readonly List<Point> path = [];
    bool painting, working;

    public override BrushOptions Brush => Shell.Settings.Heal;
    public override IReadOnlyList<Option> Options => [Brush.SizeOption];

    public override void Down(Pointer p)
    {
        if (working || LayerToUse() is not { } layer) return;
        if (layer.Text is not null)
        {
            Shell.Status("The Healing Brush is for pictures, not for words. Click the layer with the picture first.", problem: true);
            return;
        }
        path.Clear();
        painting = true;
        Move(p);
    }

    public override void Move(Pointer p)
    {
        if (!painting) return;
        var at = new Point(p.X, p.Y);
        if (path.Count == 0 || (path[^1] - at).Length >= 1) path.Add(at);
    }

    public override async void Up(Pointer p)
    {
        if (!painting) return;
        (painting, working) = (false, true); // what was painted stays visible until the result is there
        try
        {
            await Shell.Run("heal_area", new JsonObject { ["points"] = new JsonArray([.. path.Select(q => new JsonArray(q.X, q.Y))]), ["size"] = Math.Max(2, Brush.Size) });
        }
        finally
        {
            working = false;
            path.Clear();
            View.Overlay.InvalidateVisual();
        }
    }

    public override void Cancel()
    {
        if (!painting) return;
        painting = false;
        path.Clear();
    }

    public override void DrawOverlay(DrawingContext dc)
    {
        if (path.Count > 0)
        {
            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                g.BeginFigure(View.ToScreen(path[0].X, path[0].Y), false, false);
                g.PolyLineTo([.. path.Skip(1).DefaultIfEmpty(path[0]).Select(q => View.ToScreen(q.X, q.Y))], true, true);
            }
            dc.PushOpacity(0.55);
            dc.DrawGeometry(null, Frozen(new Pen(Ui.Brush("Accent"), Math.Max(1, Brush.Size * View.Zoom)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }), line);
            dc.Pop();
        }
        DrawBrush(dc, Brush.Size);
    }
}

public sealed class GradientTool(IShell s) : Tool(s, "gradient", "Gradient Tool", Key.G, "Drag to paint a gradient from the foreground to the background color. Shift snaps to 45°.")
{
    (Point Start, Point End)? drag;

    public override bool PaintsOnMask => true;

    public override IReadOnlyList<Option> Options
    {
        get
        {
            var o = Shell.Settings;
            return
            [
                new ChoiceOption("Type", [("linear", "Linear"), ("radial", "Radial")], () => o.GradientType, v => o.GradientType = v),
                new CheckOption("Foreground to transparent", () => o.GradientToTransparent, v => o.GradientToTransparent = v),
            ];
        }
    }

    public override void Down(Pointer p)
    {
        if (LayerToUse() is not null) drag = (new(p.X, p.Y), new(p.X, p.Y));
    }

    public override void Move(Pointer p)
    {
        if (drag is { } d) drag = (d.Start, p.Shift ? Snap45(d.Start, new(p.X, p.Y)) : new(p.X, p.Y));
    }

    public override void Up(Pointer p)
    {
        if (drag is not { } d) return;
        drag = null;
        if ((d.End - d.Start).Length < 2) return;
        var from = CssColor.Parse(Shell.Palette.Foreground);
        var args = new JsonObject
        {
            ["type"] = Shell.Settings.GradientType, ["start"] = new JsonArray(d.Start.X, d.Start.Y), ["end"] = new JsonArray(d.End.X, d.End.Y),
            ["stops"] = new JsonArray(
                new JsonObject { ["offset"] = 0, ["color"] = Shell.Palette.Foreground },
                new JsonObject { ["offset"] = 1, ["color"] = Shell.Settings.GradientToTransparent ? $"rgba({from.Red},{from.Green},{from.Blue},0)" : Shell.Palette.Background }),
        };
        _ = Shell.Run("draw_gradient", args);
    }

    public override void Cancel() => drag = null;

    public override void DrawOverlay(DrawingContext dc)
    {
        if (drag is not { } d) return;
        var (a, b) = (View.ToScreen(d.Start.X, d.Start.Y), View.ToScreen(d.End.X, d.End.Y));
        dc.DrawLine(Frozen(new Pen(Brushes.Black, 3)), a, b);
        dc.DrawLine(Frozen(new Pen(Brushes.White, 1)), a, b);
        foreach (var p in new[] { a, b }) dc.DrawRectangle(Brushes.White, Frozen(new Pen(Brushes.Black, 1)), new Rect(p.X - 3.5, p.Y - 3.5, 7, 7));
    }
}

// ---------- moving and cropping ----------

public sealed class MoveTool(IShell s, Action transform) : Tool(s, "move", "Move Tool", Key.V, "Drag to move the active layer. Arrow keys nudge by 1 pixel (Shift: 10). Hold Ctrl to move without snapping.")
{
    public override IReadOnlyList<Option> Options =>
    [
        new CheckOption("Snap", () => Shell.Settings.Snap, v => Shell.Settings.Snap = v, "Pulls the layer into line with the picture and with other layers. Hold Ctrl to move freely."),
        new CheckOption("Pick by clicking", () => Shell.Settings.PickLayer, v => Shell.Settings.PickLayer = v, "Takes the layer you click on in the picture, instead of the one chosen in the Layers panel"),
        Align("Align left", "left", null, Icons.AlignLeft), Align("Center across", "center", null, Icons.AlignCenter), Align("Align right", "right", null, Icons.AlignRight),
        Align("Align top", null, "top", Icons.AlignTop), Align("Center down", null, "middle", Icons.AlignMiddle), Align("Align bottom", null, "bottom", Icons.AlignBottom),
        new ButtonOption("Resize or turn...", transform, Tip: "Free Transform: resize, turn or mirror the active layer (Ctrl+T)"),
    ];

    ButtonOption Align(string name, string? across, string? down, Geometry icon) => new(name, () =>
    {
        if (LayerToUse() is not null) _ = Shell.Run("align_layer", new JsonObject { ["horizontal"] = across ?? "none", ["vertical"] = down ?? "none" });
    }, Tip: name + ": moves the layer inside the picture", Icon: icon);

    IReadOnlyList<Guide> guides = [];
    Snapping? snaps;
    IntRect box;

    public override void DrawOverlay(DrawingContext dc) => Handles.DrawGuides(dc, guides, View);

    sealed record Drag(Layer Layer, Pointer Start, Raster? Rest, Raster? Piece)
    {
        public int Dx, Dy;
    }

    Drag? drag;

    RulerLine? over; // the guide line under the mouse

    public override Cursor Cursor => over is { } l ? l.Upright ? Cursors.SizeWE : Cursors.SizeNS : Cursors.SizeAll;

    public override void Hover(Pointer p)
    {
        var now = View.Lines.At(View.ToScreen(p.X, p.Y));
        if (now == over) return;
        over = now;
        View.UpdateCursor();
    }

    public override void Down(Pointer p)
    {
        if (View.Lines.At(View.ToScreen(p.X, p.Y)) is { } line)
        {
            if (Shell.Ready()) View.Lines.Start(line, line.Upright, View.ToScreen(p.X, p.Y));
            return;
        }
        if (Shell.Settings.PickLayer && Shell.Ready() && Doc.Selection is null && Editor.LayerAt((int)Math.Floor(p.X), (int)Math.Floor(p.Y)) is { } hit && hit != Doc.ActiveLayer)
            Editor.Execute("select_layer", new JsonObject { ["layer_id"] = hit.Id });
        if (LayerToUse() is not { } layer) return;
        Raster? rest = null, piece = null;
        if (Doc.Selection is { } sel)
        {
            piece = Selection.Cut(layer.Pixels, sel);
            rest = Selection.Cut(layer.Pixels, Selection.From(Selection.Invert(sel.Mask)));
        }
        drag = new Drag(layer, p, rest, piece);
        (snaps, box) = (null, piece?.Used() ?? Editor.SeenBox(layer));
    }

    public override void Move(Pointer p)
    {
        if (View.Lines.Dragging)
        {
            View.Lines.Move(View.ToScreen(p.X, p.Y));
            Shell.Status(View.Lines.Held is { } l ? $"Guide at {l.At} px" : "Let go here and the guide is gone");
            return;
        }
        if (drag is not { } d) return;
        int dx = (int)Math.Round(p.X - d.Start.X), dy = (int)Math.Round(p.Y - d.Start.Y);
        if (p.Shift) // Shift keeps the move straight
        {
            if (Math.Abs(dx) >= Math.Abs(dy)) dy = 0;
            else dx = 0;
        }
        guides = [];
        if (Shell.Settings.Snap && !p.Ctrl)
        {
            (double sx, double sy, guides) = Handles.Snap(snaps ??= Editor.SnapsFor(d.Layer), new IntRect(box.X + dx, box.Y + dy, box.W, box.H), dx, dy, p.Shift, View);
            (dx, dy) = ((int)sx, (int)sy);
        }
        if (dx == d.Dx && dy == d.Dy && View.Preview is not null) return;
        (d.Dx, d.Dy) = (dx, dy);
        int level = d.Rest is null ? View.MipLevel : 0;
        View.Preview = new LayerPreview(d.Layer.Id, d.Rest is null
            ? [new ScenePart(d.Layer.Mip(level), dx, dy, 1 << level)]
            : [new ScenePart(d.Rest, 0, 0, 1), new ScenePart(d.Piece!, dx, dy, 1)], UnderMask: d.Rest is not null, Bare: d.Rest is not null);
        Shell.Status($"Moving by {dx}, {dy} px");
    }

    public override async void Up(Pointer p)
    {
        if (View.Lines.Dragging)
        {
            over = null;
            if (View.Lines.End() is { } change) await Shell.Run("set_guides", change);
            Shell.Status("Ready");
            return;
        }
        if (drag is not { } d) return;
        drag = null;
        guides = [];
        if (d.Dx != 0 || d.Dy != 0) await Shell.Run("move_layer", new JsonObject { ["dx"] = d.Dx, ["dy"] = d.Dy, ["layer_id"] = d.Layer.Id });
        View.Preview = null;
        Shell.Status("Ready");
    }

    public override void Cancel()
    {
        (drag, guides, over) = (null, [], null);
        View.Lines.Cancel();
        View.Preview = null;
    }

    public override bool KeyDown(Key key, ModifierKeys modifiers)
    {
        if (key is not (Key.Left or Key.Right or Key.Up or Key.Down) || (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0 || Editor.Doc is null) return false;
        if (drag is not null || LayerToUse() is null) return true;
        int n = modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        _ = Shell.Run("move_layer", new JsonObject
        {
            ["dx"] = key == Key.Left ? -n : key == Key.Right ? n : 0, ["dy"] = key == Key.Up ? -n : key == Key.Down ? n : 0,
        });
        return true;
    }
}

// ---------- selecting ----------

public abstract class SelectTool(IShell s, string id, string name, Key key, string hint) : Tool(s, id, name, key, hint)
{
    /// <summary>Shift adds to the selection, Alt takes away, both keep only the overlap.</summary>
    protected static string ModeFor(Pointer p) => (p.Shift, p.Alt) switch { (true, true) => "intersect", (true, _) => "add", (_, true) => "subtract", _ => "replace" };

    protected SliderOption FeatherOption => new("Feather", 0, 100, 1, () => Shell.Settings.Feather, v => Shell.Settings.Feather = v, v => $"{v:0} px");

    protected async Task Select(string command, JsonObject args)
    {
        if (Shell.Settings.Feather > 0 && command != "deselect") args["feather"] = Shell.Settings.Feather;
        if (await Shell.Run(command, args) is null || Editor.Doc is null) return;
        Shell.Status(Doc.Selection is { } sel ? $"Selected {sel.Bounds.W} x {sel.Bounds.H} px" : "Nothing selected");
    }
}

public sealed class MarqueeTool(IShell s) : SelectTool(s, "marquee", "Marquee Tool", Key.M, "Drag to select. Shift adds, Alt subtracts. Click to deselect.")
{
    (Point Start, Point End, string Mode, bool Square)? drag;

    public override IReadOnlyList<Option> Options =>
        [new ChoiceOption("Shape", [("rectangle", "Rectangle"), ("ellipse", "Ellipse")], () => Shell.Settings.SelectShape, v => Shell.Settings.SelectShape = v), FeatherOption];

    public override void Down(Pointer p)
    {
        if (Shell.Ready()) drag = (new(p.X, p.Y), new(p.X, p.Y), ModeFor(p), false);
    }

    public override void Move(Pointer p)
    {
        // Shift during a fresh drag makes a square or circle.
        if (drag is { } d) drag = (d.Start, new(p.X, p.Y), d.Mode, p.Shift && d.Mode == "replace");
    }

    public override void Up(Pointer p)
    {
        if (drag is not { } d) return;
        drag = null;
        var r = Box(d.Start, d.End, d.Square);
        if (r.Width < 1 || r.Height < 1)
        {
            if (d.Mode == "replace") _ = Select("deselect", []);
            return;
        }
        _ = Select(Shell.Settings.SelectShape == "ellipse" ? "select_ellipse" : "select_rectangle",
            new JsonObject { ["x"] = r.X, ["y"] = r.Y, ["width"] = r.Width, ["height"] = r.Height, ["mode"] = d.Mode });
    }

    public override void Cancel() => drag = null;

    public override void DrawOverlay(DrawingContext dc)
    {
        if (drag is not { } d) return;
        var b = Box(d.Start, d.End, d.Square);
        var r = ScreenRect(b.X, b.Y, b.Width, b.Height);
        Dashed(dc, Frozen<Geometry>(Shell.Settings.SelectShape == "ellipse" ? new EllipseGeometry(r) : new RectangleGeometry(r)));
    }
}

public sealed class LassoTool(IShell s) : SelectTool(s, "lasso", "Lasso Tool", Key.L, "Draw around an area to select it. Shift adds, Alt subtracts.")
{
    List<Point>? points;
    string mode = "replace";

    public override IReadOnlyList<Option> Options => [FeatherOption];

    public override void Down(Pointer p)
    {
        if (!Shell.Ready()) return;
        points = [new(p.X, p.Y)];
        mode = ModeFor(p);
    }

    public override void Move(Pointer p)
    {
        var q = new Point(p.X, p.Y);
        if (points is not null && (q - points[^1]).Length >= 1.5 / Math.Max(1, View.Zoom)) points.Add(q);
    }

    public override void Up(Pointer p)
    {
        if (points is not { } all) return;
        points = null;
        if (all.Count < 3)
        {
            if (mode == "replace") _ = Select("deselect", []);
            return;
        }
        if (all.Count > 20000)
        {
            int every = (int)Math.Ceiling(all.Count / 20000.0);
            all = all.Where((_, i) => i % every == 0).ToList();
        }
        _ = Select("select_polygon", new JsonObject
        {
            ["points"] = new JsonArray([.. all.Select(q => new JsonArray(Math.Round(q.X, 1), Math.Round(q.Y, 1)))]), ["mode"] = mode,
        });
    }

    public override void Cancel() => points = null;

    public override void DrawOverlay(DrawingContext dc)
    {
        if (points is not { Count: > 1 } all) return;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(View.ToScreen(all[0].X, all[0].Y), false, false);
            c.PolyLineTo([.. all.Skip(1).Select(q => View.ToScreen(q.X, q.Y))], true, false);
        }
        Dashed(dc, Frozen(g));
    }
}

public sealed class WandTool(IShell s) : SelectTool(s, "wand", "Magic Wand Tool", Key.W, "Click a color to select it. Shift adds, Alt subtracts.")
{
    public override IReadOnlyList<Option> Options
    {
        get
        {
            var o = Shell.Settings;
            return
            [
                new SliderOption("Tolerance", 0, 255, 1, () => o.WandTolerance, v => o.WandTolerance = v, v => $"{v:0}"),
                new CheckOption("Contiguous", () => o.WandContiguous, v => o.WandContiguous = v),
                new CheckOption("Sample all layers", () => o.WandAllLayers, v => o.WandAllLayers = v),
                FeatherOption,
            ];
        }
    }

    public override void Down(Pointer p)
    {
        if (!Shell.Ready() || !Doc.Bounds.Contains(p.X, p.Y)) return;
        var o = Shell.Settings;
        _ = Select("select_color", new JsonObject
        {
            ["x"] = (int)p.X, ["y"] = (int)p.Y, ["tolerance"] = o.WandTolerance, ["contiguous"] = o.WandContiguous, ["sample_all_layers"] = o.WandAllLayers, ["mode"] = ModeFor(p),
        });
    }
}

// ---------- shapes ----------

public sealed class ShapeTool(IShell s) : Tool(s, "shape", "Shape Tool", Key.U, "Drag to draw a shape on a new layer. Shift makes squares and circles.")
{
    (Point Start, Point End, bool Shift)? drag;

    public override IReadOnlyList<Option> Options
    {
        get
        {
            var o = Shell.Settings;
            return
            [
                new ChoiceOption("Shape", [("rectangle", "Rectangle"), ("rounded", "Rounded Rectangle"), ("ellipse", "Ellipse"), ("line", "Line")], () => o.Shape, v =>
                {
                    o.Shape = v;
                    Shell.RefreshOptions();
                }),
                .. o.Shape == "line" ? Array.Empty<Option>() :
                [
                    new CheckOption("Fill (foreground)", () => o.Fill, v => o.Fill = v),
                    new CheckOption("Outline (background)", () => o.Stroke, v => o.Stroke = v),
                ],
                new SliderOption("Width", 1, 100, 1, () => o.StrokeWidth, v => o.StrokeWidth = v, v => $"{v:0} px"),
                .. o.Shape == "rounded" ? [new SliderOption("Corners", 0, 200, 1, () => o.Radius, v => o.Radius = v, v => $"{v:0} px")] : Array.Empty<Option>(),
            ];
        }
    }

    public override void Down(Pointer p)
    {
        if (Shell.Ready()) drag = (new(p.X, p.Y), new(p.X, p.Y), p.Shift);
    }

    public override void Move(Pointer p)
    {
        if (drag is { } d) drag = (d.Start, new(p.X, p.Y), p.Shift);
    }

    public override void Cancel() => drag = null;

    public override async void Up(Pointer p)
    {
        if (drag is not { } d) return;
        drag = null;
        var o = Shell.Settings;
        string name, command;
        JsonObject args;
        if (o.Shape == "line")
        {
            var end = d.Shift ? Snap45(d.Start, d.End) : d.End;
            if ((end - d.Start).Length < 2) return;
            (name, command) = ("Line", "draw_line");
            args = new JsonObject { ["points"] = new JsonArray(new JsonArray(d.Start.X, d.Start.Y), new JsonArray(end.X, end.Y)), ["color"] = Shell.Palette.Foreground, ["width"] = o.StrokeWidth };
        }
        else
        {
            var r = Box(d.Start, d.End, d.Shift);
            if (r.Width < 2 || r.Height < 2) return;
            if (!o.Fill && !o.Stroke)
            {
                Shell.Status("Turn on Fill or Outline first.", problem: true);
                return;
            }
            if (o.Shape == "ellipse")
            {
                (name, command) = ("Ellipse", "draw_ellipse");
                args = new JsonObject { ["center_x"] = r.X + r.Width / 2, ["center_y"] = r.Y + r.Height / 2, ["radius_x"] = r.Width / 2, ["radius_y"] = r.Height / 2 };
            }
            else
            {
                (name, command) = ("Rectangle", "draw_rectangle");
                args = new JsonObject { ["x"] = r.X, ["y"] = r.Y, ["width"] = r.Width, ["height"] = r.Height };
                if (o.Shape == "rounded") args["corner_radius"] = Math.Min(o.Radius, Math.Min(r.Width, r.Height) / 2);
            }
            if (o.Fill) args["fill"] = Shell.Palette.Foreground;
            if (o.Stroke)
            {
                args["stroke"] = Shell.Palette.Background;
                args["stroke_width"] = o.StrokeWidth;
            }
        }
        if (!Shell.Ready()) return;
        // The new layer and the shape are one undo step.
        int n = Doc.Layers.Count(l => l.Name.StartsWith(name + " ", StringComparison.Ordinal)) + 1;
        bool mine = Editor.History.BeginGroup(name);
        try
        {
            if (await Shell.Run("add_layer", new JsonObject { ["name"] = $"{name} {n}" }) is not { } added) return;
            args["layer_id"] = added["layer_id"]!.GetValue<string>();
            await Shell.Run(command, args);
        }
        finally
        {
            if (mine) Editor.History.EndGroup();
            Editor.Flush();
        }
    }

    public override void DrawOverlay(DrawingContext dc)
    {
        if (drag is not { } d) return;
        if (Shell.Settings.Shape == "line")
        {
            var end = d.Shift ? Snap45(d.Start, d.End) : d.End;
            Dashed(dc, Frozen(new LineGeometry(View.ToScreen(d.Start.X, d.Start.Y), View.ToScreen(end.X, end.Y))));
            return;
        }
        var b = Box(d.Start, d.End, d.Shift);
        var r = ScreenRect(b.X, b.Y, b.Width, b.Height);
        double radius = Shell.Settings.Shape == "rounded" ? Math.Min(Shell.Settings.Radius, Math.Min(b.Width, b.Height) / 2) * View.Zoom : 0;
        Dashed(dc, Frozen<Geometry>(Shell.Settings.Shape == "ellipse" ? new EllipseGeometry(r) : new RectangleGeometry(r, radius, radius)));
    }
}
