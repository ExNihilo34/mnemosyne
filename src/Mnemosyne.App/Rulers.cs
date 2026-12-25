using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mnemosyne.Core;

namespace Mnemosyne.App;

/// <summary>
/// The guide lines on screen: drawing them, finding the one under the mouse, and dragging one from a ruler or to another place.
/// A line that is dragged off the picture goes away.
/// </summary>
public sealed class GuideLines(CanvasView view, Editor editor)
{
    static readonly Brush shade = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), color = new SolidColorBrush(Color.FromRgb(0x2F, 0xD3, 0xF2));

    (RulerLine? From, bool Upright, int At)? drag;

    /// <summary>Set while there should be nothing but the picture.</summary>
    public bool Hidden { get; set; }
    public bool Dragging => drag is not null;
    /// <summary>Which line is being dragged, and where to. Null when it is off the picture.</summary>
    public RulerLine? Held => drag is { } d && editor.Doc is { } doc && new RulerLine(d.Upright, d.At) is var l && l.FitsIn(doc.Width, doc.Height) ? l : null;

    /// <summary>The line at a place on screen (at most 4 pixels away).</summary>
    public RulerLine? At(Point screen)
    {
        if (Hidden || editor.Doc is not { } d) return null;
        double Away(RulerLine l) => Math.Abs(l.Upright ? view.PanX + l.At * view.Zoom - screen.X : view.PanY + l.At * view.Zoom - screen.Y);
        var near = d.Lines.Where(l => Away(l) <= 4 * view.Dpi).OrderBy(Away).ToList();
        return near.Count > 0 ? near[0] : null;
    }

    public void Start(RulerLine? from, bool upright, Point screen)
    {
        drag = (from, upright, -1);
        Move(screen);
    }

    public void Move(Point screen)
    {
        if (drag is not { } d) return;
        var p = view.ToImage(screen);
        // Over a ruler, or outside of the view, it is on its way out, even if the picture goes on there.
        bool over = screen.X >= 0 && screen.Y >= 0 && screen.X <= view.ActualWidth * view.Dpi && screen.Y <= view.ActualHeight * view.Dpi;
        drag = d with { At = over ? (int)Math.Round(Math.Clamp(d.Upright ? p.X : p.Y, -1, ImageDocument.MaxSide + 1)) : -1 };
        view.Overlay.InvalidateVisual();
    }

    /// <summary>What the guides are after the drag, or null when nothing changed.</summary>
    public JsonObject? End()
    {
        if (drag is not { } d || editor.Doc is not { } doc) return null;
        var held = Held;
        Cancel();
        if (held == d.From) return null;
        var all = doc.Lines.Where(l => l != d.From && l.Upright == d.Upright).Select(l => l.At).ToList();
        if (held is { } h) all.Add(h.At);
        return new JsonObject { [d.Upright ? "vertical" : "horizontal"] = new JsonArray([.. all.Select(n => (JsonNode)n)]) };
    }

    public void Cancel()
    {
        drag = null;
        view.Overlay.InvalidateVisual();
    }

    /// <summary>Draws in screen pixels, over the whole view.</summary>
    public void Draw(DrawingContext dc)
    {
        if (Hidden || editor.Doc is not { } d) return;
        double thick = Math.Max(1, Math.Round(view.Dpi)), w = view.ActualWidth * view.Dpi, h = view.ActualHeight * view.Dpi;
        foreach (var l in d.Lines)
            if (l != drag?.From) One(l);
        if (Held is { } held) One(held);

        void One(RulerLine l)
        {
            double at = Math.Round(l.Upright ? view.PanX + l.At * view.Zoom : view.PanY + l.At * view.Zoom);
            if (at < 0 || at > (l.Upright ? w : h)) return;
            foreach (var (brush, more) in new[] { (shade, thick), (color, 0.0) })
                dc.DrawRectangle(brush, null, l.Upright ? new Rect(at - more, 0, thick + 2 * more, h) : new Rect(0, at - more, w, thick + 2 * more));
        }
    }
}

/// <summary>A ruler along the top or the left of the picture. It counts in image pixels and shows where the mouse is.</summary>
public sealed class Ruler : FrameworkElement
{
    public const double Thick = 22;

    readonly CanvasView view;
    readonly Editor editor;
    readonly bool upright; // it stands at the left, and measures from top to bottom
    DrawingGroup? marks;

    public Ruler(CanvasView view, Editor editor, bool upright)
    {
        (this.view, this.editor, this.upright) = (view, editor, upright);
        ClipToBounds = true;
        Cursor = upright ? Cursors.SizeWE : Cursors.SizeNS;
        view.ViewChanged += () =>
        {
            marks = null;
            InvalidateVisual();
        };
        view.CursorMoved += (_, _, _) => InvalidateVisual();
        view.MouseLeave += (_, _) => InvalidateVisual();
    }

    /// <summary>The smallest of 1, 2, 5, 10, 20, 50... that keeps the numbers far enough apart.</summary>
    /// <param name="scale">How many units on screen one image pixel takes.</param>
    public static int Step(double scale, double apart = 58)
    {
        for (int ten = 1; ; ten *= 10)
            foreach (int n in new[] { 1, 2, 5 })
                if (n * ten * scale >= apart || n * ten >= 50000) return n * ten;
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        marks = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Ui.Brush("Panel"), null, new Rect(RenderSize));
        if (editor.Doc is null) return;
        if (marks is null)
        {
            marks = new DrawingGroup();
            using var m = marks.Open();
            Mark(m);
        }
        dc.DrawDrawing(marks);
        if (view.Mouse is not { } at) return;
        double spot = (upright ? at.Y : at.X) / view.Dpi;
        dc.DrawRectangle(Ui.Brush("Link"), null, upright ? new Rect(0, spot, Thick, 1) : new Rect(spot, 0, 1, Thick));
    }

    void Mark(DrawingContext dc)
    {
        double scale = view.Zoom / view.Dpi, from = (upright ? view.PanY : view.PanX) / view.Dpi, length = upright ? ActualHeight : ActualWidth;
        int step = Step(scale), parts = step == 1 ? 1 : step.ToString(CultureInfo.InvariantCulture)[0] == '2' ? 4 : 5;
        if (step % parts != 0) parts = step; // 2 pixels can't be cut into four
        double small = step / (double)parts;
        var (line, words) = (Ui.Brush("Off"), Ui.Brush("Dim"));
        var face = new Typeface(Ui.Font("Words"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        for (long i = (long)Math.Floor(-from / scale / small); i * small * scale + from <= length; i++)
        {
            double at = Math.Round(i * small * scale + from);
            bool big = i % parts == 0;
            double tall = big ? Thick : 5;
            dc.DrawRectangle(line, null, upright ? new Rect(Thick - tall, at, tall, 1) : new Rect(at, Thick - tall, 1, tall));
            if (!big) continue;
            var text = new FormattedText(((long)Math.Round(i * small)).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 10, words, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (upright)
            {
                dc.PushTransform(new RotateTransform(-90, 2, at + 3 + text.Width));
                dc.DrawText(text, new Point(2, at + 3 + text.Width));
                dc.Pop();
            }
            else dc.DrawText(text, new Point(at + 3, 1));
        }
    }
}

/// <summary>The rulers around the picture, and what the menus do with guides.</summary>
public sealed partial class MainWindow
{
    Grid rulers = null!;
    FrameworkElement[] beside = []; // what moves over to make room for the rulers

    FrameworkElement MakeRulers(params FrameworkElement[] picture)
    {
        beside = picture;
        rulers = new Grid { Visibility = Visibility.Collapsed };
        foreach (bool upright in new[] { false, true })
        {
            var r = new Ruler(View, Editor, upright)
            {
                HorizontalAlignment = upright ? HorizontalAlignment.Left : HorizontalAlignment.Stretch, VerticalAlignment = upright ? VerticalAlignment.Stretch : VerticalAlignment.Top,
                Margin = upright ? new Thickness(0, Ruler.Thick, 0, 0) : new Thickness(Ruler.Thick, 0, 0, 0), ToolTip = "Drag from here onto the picture to put a guide line on it",
            }.Named(upright ? "ruler-left" : "ruler-top", upright ? "Ruler at the left" : "Ruler at the top");
            if (upright) r.Width = Ruler.Thick;
            else r.Height = Ruler.Thick;
            r.MouseLeftButtonDown += (_, e) =>
            {
                if (!Ready() || View.Dragging) return;
                View.Lines.Start(null, upright, View.Local(e));
                r.CaptureMouse();
                e.Handled = true;
            };
            r.MouseMove += (_, e) =>
            {
                if (!View.Lines.Dragging || !r.IsMouseCaptured) return;
                View.Lines.Move(View.Local(e));
                SayGuide();
            };
            r.MouseLeftButtonUp += async (_, _) =>
            {
                if (!r.IsMouseCaptured) return;
                var change = View.Lines.End();
                r.ReleaseMouseCapture();
                if (change is not null) await Run("set_guides", change);
                Status("Ready");
            };
            r.LostMouseCapture += (_, _) => View.Lines.Cancel();
            rulers.Children.Add(r);
        }
        rulers.Children.Add(new Border { Width = Ruler.Thick, Height = Ruler.Thick, Background = Ui.Brush("Panel"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
        return rulers;
    }

    void SayGuide() => Status(View.Lines.Held is { } l ? $"Guide at {l.At} px" : "Let go here and there is no guide");

    /// <summary>Only around a picture, and not when there should be nothing but the picture.</summary>
    void ShowRulers()
    {
        View.Lines.Hidden = alone;
        View.Overlay.InvalidateVisual();
        bool show = store.Current.Rulers && !alone && Editor.Doc is not null;
        if (show == (rulers.Visibility == Visibility.Visible)) return;
        rulers.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        foreach (var e in beside) e.Margin = show ? new Thickness(Ruler.Thick, Ruler.Thick, 0, 0) : default;
    }

    void ToggleRulers()
    {
        store.Update(s => s with { Rulers = !s.Rulers });
        ShowRulers();
        Status(store.Current.Rulers ? "Drag from a ruler onto the picture to put a guide line on it." : "The rulers are hidden. Ctrl+R brings them back.");
    }

    void NewGuide()
    {
        if (!Ready()) return;
        var d = Editor.Doc!;
        if (new Form(this, "New Guide", [new ChoiceField("way", "Direction", "vertical", ("vertical", "Upright"), ("horizontal", "Level")), new NumberField("at", "Pixels from the left or the top", 0, Math.Max(d.Width, d.Height), 0)]).Ask() is not { } v) return;
        bool upright = v["way"]!.GetValue<string>() == "vertical";
        int at = (int)Math.Round(v["at"]!.GetValue<double>());
        if (!new RulerLine(upright, at).FitsIn(d.Width, d.Height)) Status($"The picture is only {(upright ? d.Width : d.Height)} px {(upright ? "wide" : "high")}.", problem: true);
        else _ = AddGuides(new RulerLine(upright, at));
    }

    async Task AddGuides(params RulerLine[] more)
    {
        var all = Editor.Doc!.Lines.Concat(more).ToList();
        JsonArray Of(bool upright) => new([.. all.Where(l => l.Upright == upright).Select(l => (JsonNode)l.At)]);
        await Run("set_guides", new JsonObject { ["vertical"] = Of(true), ["horizontal"] = Of(false) });
    }
}
