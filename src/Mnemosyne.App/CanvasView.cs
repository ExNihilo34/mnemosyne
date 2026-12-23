using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mnemosyne.Core;
using SkiaSharp;

namespace Mnemosyne.App;

/// <summary>A mouse position in image pixels, with the keys held down.</summary>
public readonly record struct Pointer(double X, double Y, bool Shift, bool Alt, bool Ctrl);

/// <summary>A picture shown in place of a layer for a moment: a filter preview, or a layer being dragged.</summary>
/// <param name="Step">How many image pixels one pixel of it covers.</param>
/// <param name="Place">For Free Transform: where every one of its pixels goes. X, Y and Step don't count then.</param>
public sealed record PreviewPart(Raster Pixels, double X, double Y, double Step, SKMatrix? Place = null);

/// <param name="UnderMask">The parts don't have the hidden parts of the layer taken out yet.</param>
public sealed record LayerPreview(string LayerId, IReadOnlyList<PreviewPart> Parts, bool UnderMask = false);

/// <summary>
/// Shows the picture, and handles zooming and moving around. It never changes the picture itself.
/// Positions on screen are in real screen pixels, so 100% is always sharp, whatever the Windows display scale.
/// </summary>
public sealed class CanvasView : FrameworkElement
{
    static readonly double[] zoomSteps = [1 / 32.0, 1 / 24.0, 1 / 16.0, 1 / 12.0, 1 / 8.0, 1 / 6.0, 1 / 4.0, 1 / 3.0, 1 / 2.0, 2 / 3.0, 1, 1.5, 2, 3, 4, 5, 6, 8, 12, 16, 24, 32];
    static readonly SKShader checker = MakeChecker();

    readonly Editor editor;
    WriteableBitmap? stage; // the layers put together, exactly as big as the view
    bool all = true;
    IntRect dirty;
    bool scheduled;
    bool fitted = true;
    bool space;
    (Point Start, double X, double Y)? panning;
    bool toolDown;
    LayerPreview? preview;

    public OverlayView Overlay { get; }
    public double Zoom { get; private set; } = 1;
    public double PanX { get; private set; }
    public double PanY { get; private set; }
    /// <summary>Screen pixels per WPF unit.</summary>
    public double Dpi { get; private set; } = 1;
    /// <summary>Where the mouse is, in screen pixels inside the view; null when it is elsewhere.</summary>
    public Point? Mouse { get; private set; }

    public Tool? Tool { get; private set; }

    public event Action? ViewChanged;
    public event Action<int, int, bool>? CursorMoved;

    public CanvasView(Editor editor)
    {
        this.editor = editor;
        Overlay = new OverlayView(this, editor);
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        SnapsToDevicePixels = true;
        editor.Changed += OnChanged;
        editor.BusyChanged += () => Dispatcher.BeginInvoke(() => { if (!editor.Busy) Schedule(); });
    }

    double PxWidth => Math.Max(1, Math.Round(ActualWidth * Dpi));
    double PxHeight => Math.Max(1, Math.Round(ActualHeight * Dpi));

    static SKShader MakeChecker()
    {
        using var tile = new SKBitmap(16, 16);
        using (var c = new SKCanvas(tile))
        {
            c.Clear(SKColors.White);
            using var p = new SKPaint { Color = new SKColor(0xD6, 0xD6, 0xD6) };
            c.DrawRect(0, 0, 8, 8, p);
            c.DrawRect(8, 8, 8, 8, p);
        }
        return tile.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat);
    }

    void OnChanged(Change change, IntRect area)
    {
        if ((change & (Change.Document | Change.Size)) != 0) Fit(allowEnlarge: false);
        if ((change & (Change.Layers | Change.Document | Change.Size)) != 0) Redraw();
        else if ((change & Change.Pixels) != 0) Redraw(area);
        if ((change & (Change.Selection | Change.Size | Change.Document)) != 0) Overlay.SelectionChanged();
    }

    // ---------- drawing ----------

    public void Redraw()
    {
        all = true;
        Schedule();
    }

    public void Redraw(IntRect area)
    {
        dirty = dirty.Union(area);
        Schedule();
    }

    void Schedule()
    {
        if (scheduled) return;
        scheduled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            scheduled = false;
            RenderStage();
        });
    }

    /// <summary>Shows something else in place of a layer, or stops doing so.</summary>
    public LayerPreview? Preview
    {
        get => preview;
        set
        {
            if (preview == value) return;
            preview = value;
            Redraw();
        }
    }

    sealed record Part(SKImage Image, double X, double Y, double Step, SKMatrix? Place = null);
    sealed record Item(SKBlendMode Blend, byte Alpha, List<Part> Parts, Part? Mask = null);

    /// <summary>The half-size copy (0 = full size) that fits the current zoom best.</summary>
    public int MipLevel => Zoom >= 1 ? 0 : Math.Max(0, (int)Math.Floor(Math.Log2(1 / Zoom) + 0.001));

    void RenderStage()
    {
        // While a command works in the background the layers are half changed. Keep showing the last picture.
        if (editor.Busy || stage is null) return;
        var whole = new IntRect(0, 0, stage.PixelWidth, stage.PixelHeight);
        var d = editor.Doc;
        if (d is null)
        {
            (all, dirty) = (false, default);
            InvalidateVisual();
            return;
        }
        var image = IntRect.FromEdges((int)PanX, (int)PanY, (int)Math.Round(PanX + d.Width * Zoom), (int)Math.Round(PanY + d.Height * Zoom));
        var target = all ? whole : IntRect.FromEdges((int)Math.Floor(PanX + dirty.X * Zoom) - 2, (int)Math.Floor(PanY + dirty.Y * Zoom) - 2,
            (int)Math.Ceiling(PanX + dirty.Right * Zoom) + 2, (int)Math.Ceiling(PanY + dirty.Bottom * Zoom) + 2).Intersect(whole);
        bool full = all;
        (all, dirty) = (false, default);
        if (target.IsEmpty) return;

        int level = MipLevel;
        var items = new List<Item>();
        var keep = new List<Raster>();
        foreach (var l in d.Layers)
        {
            if (!l.Visible || l.Opacity <= 0) continue;
            var parts = new List<Part>();
            Part? mask = null;
            if (preview?.LayerId == l.Id && preview.UnderMask && l is { MaskOn: true, Mask: { } m })
            {
                var px = m.Mip(level);
                keep.Add(px);
                mask = new Part(px.AsImage(), 0, 0, 1 << level);
            }
            if (preview?.LayerId == l.Id)
                foreach (var p in preview.Parts)
                {
                    parts.Add(new Part(p.Pixels.AsImage(), p.X, p.Y, p.Step, p.Place));
                    keep.Add(p.Pixels);
                }
            else
            {
                var px = l.Mip(level);
                keep.Add(px);
                parts.Add(new Part(px.AsImage(), 0, 0, 1 << level));
            }
            items.Add(new Item(BlendModes.For(l.BlendMode), (byte)Math.Round(Math.Clamp(l.Opacity, 0, 1) * 255), parts, mask));
        }

        stage.Lock();
        try
        {
            nint buffer = stage.BackBuffer;
            int stride = stage.BackBufferStride;
            double zoom = Zoom, panX = PanX, panY = PanY;
            Par.Rows(target.H, (y0, y1) =>
            {
                int top = target.Y + y0;
                var info = new SKImageInfo(target.W, y1 - y0, SKColorType.Bgra8888, SKAlphaType.Premul);
                using var surface = SKSurface.Create(info, buffer + top * stride + target.X * 4, stride);
                var c = surface.Canvas;
                c.Clear(SKColors.Transparent);
                c.Translate(-target.X, -top);
                c.ClipRect(new SKRect(image.X, image.Y, image.Right, image.Bottom), SKClipOperation.Intersect, false);
                using var paint = new SKPaint();
                // Dark parts of a mask let less of what is below them through.
                using var bright = SKColorFilter.CreateLumaColor();
                using var hide = new SKPaint { BlendMode = SKBlendMode.DstIn, ColorFilter = bright };
                foreach (var item in items)
                {
                    paint.BlendMode = item.Blend;
                    paint.Color = SKColors.White.WithAlpha(item.Alpha);
                    if (item.Parts.Count == 1 && item.Mask is null) Draw(item.Parts[0], paint);
                    else
                    {
                        // Several pieces of one layer are put together first, then mixed as one.
                        c.SaveLayer(paint);
                        foreach (var p in item.Parts) Draw(p, null);
                        if (item.Mask is { } mask) Draw(mask, hide);
                        c.Restore();
                    }
                }
                paint.BlendMode = SKBlendMode.DstOver;
                paint.Color = SKColors.White;
                paint.Shader = checker;
                c.DrawPaint(paint);
                c.Flush();

                void Draw(Part p, SKPaint? with)
                {
                    double scale = zoom * p.Step;
                    c.Save();
                    if (p.Place is { } place)
                    {
                        c.Translate((float)panX, (float)panY);
                        c.Scale((float)zoom);
                        c.Concat(place);
                        using var smooth = with?.Clone() ?? new SKPaint();
                        smooth.IsAntialias = true;
                        c.DrawImage(p.Image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear), smooth);
                        c.Restore();
                        return;
                    }
                    c.Translate((float)(panX + p.X * zoom), (float)(panY + p.Y * zoom));
                    c.Scale((float)scale);
                    var how = scale >= 2 || Math.Abs(scale - 1) < 1e-6 ? new SKSamplingOptions(SKFilterMode.Nearest) : new SKSamplingOptions(SKFilterMode.Linear);
                    c.DrawImage(p.Image, 0, 0, how, with);
                    c.Restore();
                }
            }, minPerPart: 32);
            stage.AddDirtyRect(new Int32Rect(target.X, target.Y, target.W, target.H));
        }
        finally
        {
            stage.Unlock();
            foreach (var i in items)
            {
                foreach (var p in i.Parts) p.Image.Dispose();
                i.Mask?.Image.Dispose();
            }
            GC.KeepAlive(keep);
        }
        if (full) InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle((Brush)FindResource("Workspace"), null, new Rect(RenderSize));
        if (editor.Doc is not { } d || stage is null) return;
        dc.PushTransform(new ScaleTransform(1 / Dpi, 1 / Dpi));
        // A soft shadow around the picture.
        var r = new Rect(PanX, PanY, Math.Round(d.Width * Zoom), Math.Round(d.Height * Zoom));
        for (int i = 8; i > 0; i--)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)(7 + (8 - i) * 2), 0, 0, 0));
            b.Freeze();
            var o = r;
            o.Inflate(i, i);
            dc.DrawRoundedRectangle(b, null, o, i, i);
        }
        dc.Pop();
        dc.DrawImage(stage, new Rect(0, 0, stage.PixelWidth / Dpi, stage.PixelHeight / Dpi));
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Resize(info.PreviousSize);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Resize(RenderSize);
    }

    void Resize(Size before)
    {
        double oldDpi = Dpi;
        Dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (ActualWidth < 1 || ActualHeight < 1) return;
        stage = new WriteableBitmap((int)PxWidth, (int)PxHeight, 96 * Dpi, 96 * Dpi, PixelFormats.Pbgra32, null);
        if (fitted) Fit(allowEnlarge: Zoom > 1);
        else
        {
            PanX = Math.Round(PanX + (PxWidth - before.Width * oldDpi) / 2);
            PanY = Math.Round(PanY + (PxHeight - before.Height * oldDpi) / 2);
            ClampPan();
        }
        Moved();
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    void Moved()
    {
        // For screen readers and tests: how big the picture is shown, and where.
        System.Windows.Automation.AutomationProperties.SetItemStatus(this, FormattableString.Invariant($"{Zoom * 100:0.###}% at {PanX}, {PanY}"));
        Overlay.ViewChanged();
        ViewChanged?.Invoke();
        Redraw();
    }

    // ---------- zooming ----------

    void ClampPan()
    {
        if (editor.Doc is not { } d) return;
        const double margin = 60; // a bit of the picture always stays on screen
        PanX = Math.Round(Math.Min(PxWidth - margin, Math.Max(margin - d.Width * Zoom, PanX)));
        PanY = Math.Round(Math.Min(PxHeight - margin, Math.Max(margin - d.Height * Zoom, PanY)));
    }

    /// <summary>Zooms while keeping the point under the anchor (screen pixels) in place.</summary>
    public void SetZoom(double zoom, Point? anchor = null)
    {
        if (editor.Doc is null || editor.Busy) return;
        zoom = Math.Clamp(zoom, zoomSteps[0], zoomSteps[^1]);
        var a = anchor ?? new Point(PxWidth / 2, PxHeight / 2);
        double ix = (a.X - PanX) / Zoom, iy = (a.Y - PanY) / Zoom;
        Zoom = zoom;
        PanX = a.X - ix * zoom;
        PanY = a.Y - iy * zoom;
        fitted = false;
        ClampPan();
        Moved();
    }

    public void ZoomIn(Point? anchor = null) => SetZoom(zoomSteps.FirstOrDefault(s => s > Zoom * 1.001, zoomSteps[^1]), anchor);
    public void ZoomOut(Point? anchor = null) => SetZoom(zoomSteps.LastOrDefault(s => s < Zoom / 1.001, zoomSteps[0]), anchor);

    public void Fit(bool allowEnlarge = true)
    {
        if (editor.Doc is not { } d) return;
        double z = Math.Min((PxWidth - 48) / d.Width, (PxHeight - 48) / d.Height);
        if (!allowEnlarge) z = Math.Min(z, 1);
        Zoom = Math.Clamp(z, zoomSteps[0], zoomSteps[^1]);
        PanX = Math.Round((PxWidth - d.Width * Zoom) / 2);
        PanY = Math.Round((PxHeight - d.Height * Zoom) / 2);
        fitted = true;
        Moved();
    }

    public void ActualPixels()
    {
        if (editor.Doc is not { } d) return;
        Zoom = 1;
        PanX = (PxWidth - d.Width) / 2;
        PanY = (PxHeight - d.Height) / 2;
        fitted = false;
        ClampPan();
        Moved();
    }

    public void PanBy(double dx, double dy)
    {
        if (editor.Doc is null || editor.Busy) return;
        PanX += dx;
        PanY += dy;
        fitted = false;
        ClampPan();
        Moved();
    }

    public Point ToImage(Point screen) => new((screen.X - PanX) / Zoom, (screen.Y - PanY) / Zoom);
    public Point ToScreen(double x, double y) => new(PanX + x * Zoom, PanY + y * Zoom);

    /// <summary>The part of the picture that is on screen, in image pixels.</summary>
    public IntRect VisibleArea
    {
        get
        {
            if (editor.Doc is not { } d) return default;
            var (a, b) = (ToImage(new Point(0, 0)), ToImage(new Point(PxWidth, PxHeight)));
            return IntRect.FromEdges((int)Math.Floor(a.X), (int)Math.Floor(a.Y), (int)Math.Ceiling(b.X) + 1, (int)Math.Ceiling(b.Y) + 1).Intersect(d.Bounds);
        }
    }

    // ---------- mouse and keys ----------

    public void SetTool(Tool tool)
    {
        if (toolDown) CancelDrag();
        Tool?.Leave();
        Tool = tool;
        UpdateCursor();
        Overlay.InvalidateVisual();
    }

    public bool SpaceHeld
    {
        get => space;
        set
        {
            if (space == value) return;
            space = value;
            UpdateCursor();
        }
    }

    public void UpdateCursor() =>
        Cursor = panning is not null ? Cursors.ScrollAll : space ? Cursors.Hand : Tool?.Cursor ?? Cursors.Arrow;

    Point Local(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        return new Point(p.X * Dpi, p.Y * Dpi);
    }

    Pointer At(Point screen)
    {
        var p = ToImage(screen);
        var m = Keyboard.Modifiers;
        return new Pointer(p.X, p.Y, m.HasFlag(ModifierKeys.Shift), m.HasFlag(ModifierKeys.Alt), m.HasFlag(ModifierKeys.Control));
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (editor.Doc is null) return;
        var p = Local(e);
        if (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && (space || Tool is HandTool)))
        {
            if (toolDown) return;
            panning = (p, PanX, PanY);
            CaptureMouse();
            UpdateCursor();
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.Left && Tool is { } tool)
        {
            CaptureMouse();
            toolDown = true;
            tool.Down(At(p));
            Overlay.InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = Local(e);
        Mouse = p;
        if (panning is { } pan)
        {
            (PanX, PanY) = (pan.X + p.X - pan.Start.X, pan.Y + p.Y - pan.Start.Y);
            fitted = false;
            ClampPan();
            Moved();
        }
        else if (toolDown) Tool?.Move(At(p));
        else Tool?.Hover(At(p));
        Overlay.InvalidateVisual();
        TellCursor(p);
    }

    void TellCursor(Point p)
    {
        if (editor.Doc is not { } d) return;
        var i = ToImage(p);
        CursorMoved?.Invoke((int)Math.Floor(i.X), (int)Math.Floor(i.Y), d.Bounds.Contains(i.X, i.Y));
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (panning is not null && e.ChangedButton is MouseButton.Left or MouseButton.Middle && panning is not null)
        {
            panning = null;
            ReleaseMouseCapture();
            UpdateCursor();
        }
        else if (toolDown && e.ChangedButton == MouseButton.Left)
        {
            toolDown = false;
            ReleaseMouseCapture();
            Tool?.Up(At(Local(e)));
            Overlay.InvalidateVisual();
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        // Another window took over in the middle of a drag (for example Alt+Tab).
        if (toolDown) CancelDrag();
        panning = null;
        UpdateCursor();
    }

    /// <summary>Gives up the drag in progress. Returns false if there was none.</summary>
    public bool CancelDrag()
    {
        if (!toolDown) return false;
        toolDown = false;
        Tool?.Cancel();
        if (IsMouseCaptured) ReleaseMouseCapture();
        Overlay.InvalidateVisual();
        return true;
    }

    public bool Dragging => toolDown || panning is not null;

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (IsMouseCaptured) return;
        Mouse = null;
        Overlay.InvalidateVisual();
        CursorMoved?.Invoke(0, 0, false);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        e.Handled = true;
        if (editor.Doc is null) return;
        var m = Keyboard.Modifiers;
        if ((m & (ModifierKeys.Control | ModifierKeys.Alt)) != 0) SetZoom(Zoom * Math.Exp(e.Delta * 0.0025), Local(e));
        else if (m.HasFlag(ModifierKeys.Shift)) PanBy(e.Delta * Dpi, 0);
        else PanBy(0, e.Delta * Dpi);
        TellCursor(Local(e));
    }
}

/// <summary>Everything drawn on top of the picture: the selection's moving outline, the brush circle, the crop box...</summary>
public sealed class OverlayView : FrameworkElement
{
    readonly CanvasView view;
    readonly Editor editor;
    readonly DispatcherTimer timer;
    WriteableBitmap? ants;
    int[] edge = []; // the pixels on the outline, as positions in the bitmap
    IntRect box;
    int phase;
    bool stale;

    public OverlayView(CanvasView view, Editor editor)
    {
        (this.view, this.editor) = (view, editor);
        IsHitTestVisible = false;
        ClipToBounds = true;
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(110) };
        timer.Tick += (_, _) =>
        {
            if (!IsVisible || edge.Length == 0) return;
            phase = (phase + 1) % 8;
            Paint();
        };
    }

    public void SelectionChanged()
    {
        stale = true;
        InvalidateVisual();
    }

    public void ViewChanged()
    {
        stale = true;
        InvalidateVisual();
    }

    /// <summary>
    /// Finds the outline on screen. Working in screen pixels keeps this quick for any shape,
    /// even a Magic Wand selection with thousands of little holes.
    /// </summary>
    void FindEdge()
    {
        stale = false;
        edge = [];
        int w = (int)Math.Round(ActualWidth * view.Dpi), h = (int)Math.Round(ActualHeight * view.Dpi);
        if (editor.Doc?.Selection is not { } sel || w < 2 || h < 2)
        {
            timer.Stop();
            ants = null;
            return;
        }
        var b = sel.Bounds;
        double z = view.Zoom, px = view.PanX, py = view.PanY;
        box = IntRect.FromEdges((int)Math.Floor(px + b.X * z), (int)Math.Floor(py + b.Y * z), (int)Math.Ceiling(px + b.Right * z) + 1, (int)Math.Ceiling(py + b.Bottom * z) + 1)
            .Intersect(new IntRect(0, 0, w, h));
        ants = null;
        if (box.IsEmpty) return;
        var mask = sel.Mask;
        // One extra pixel on each side tells whether the outline continues off screen.
        int cols = box.W + 2, rows = box.H + 2;
        var mx = new int[cols];
        for (int i = 0; i < cols; i++)
        {
            int x = (int)Math.Floor((box.X + i - 1 + 0.5 - px) / z);
            mx[i] = x >= 0 && x < mask.Width ? x : -1;
        }
        var inside = new bool[cols * rows];
        Par.Rows(rows, (y0, y1) =>
        {
            for (int j = y0; j < y1; j++)
            {
                int y = (int)Math.Floor((box.Y + j - 1 + 0.5 - py) / z);
                if (y < 0 || y >= mask.Height) continue;
                int row = y * mask.Width;
                for (int i = 0; i < cols; i++) inside[j * cols + i] = mx[i] >= 0 && mask.Data[row + mx[i]] >= 128;
            }
        });
        var found = new List<int>[rows];
        Par.Rows(box.H, (y0, y1) =>
        {
            for (int j = y0; j < y1; j++)
            {
                List<int>? list = null;
                int o = (j + 1) * cols + 1;
                for (int i = 0; i < box.W; i++, o++)
                    if (inside[o] && !(inside[o - 1] && inside[o + 1] && inside[o - cols] && inside[o + cols])) (list ??= []).Add(j * box.W + i);
                if (list is not null) found[j] = list;
            }
        });
        edge = [.. found.Where(l => l is not null).SelectMany(l => l)];
        if (edge.Length == 0) return;
        ants = new WriteableBitmap(box.W, box.H, 96 * view.Dpi, 96 * view.Dpi, PixelFormats.Pbgra32, null);
        Paint();
        timer.Start();
    }

    unsafe void Paint()
    {
        if (ants is null) return;
        ants.Lock();
        uint* p = (uint*)ants.BackBuffer;
        int w = box.W;
        foreach (int i in edge) p[i] = ((i % w + i / w + phase) & 7) < 4 ? 0xFFFFFFFF : 0xFF000000;
        ants.AddDirtyRect(new Int32Rect(0, 0, box.W, box.H));
        ants.Unlock();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (stale) FindEdge();
        if (editor.Doc is null) return;
        if (ants is not null && view.Tool?.HidesSelection != true) dc.DrawImage(ants, new Rect(box.X / view.Dpi, box.Y / view.Dpi, box.W / view.Dpi, box.H / view.Dpi));
        dc.PushTransform(new ScaleTransform(1 / view.Dpi, 1 / view.Dpi));
        view.Tool?.DrawOverlay(dc);
        dc.Pop();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        ViewChanged();
    }
}

/// <summary>
/// Shows a filter or adjustment on the part of the picture you can see, while its dialog is open.
/// It works on the size shown on screen, in the background, so even huge pictures follow the sliders.
/// </summary>
public sealed class LivePreview(CanvasView view, ImageDocument doc, Layer layer) : IDisposable
{
    readonly Layer bare = layer.Mask is null && layer.Effects is null ? layer : new Layer(layer.Name, layer.Pixels); // effects work on the hidden parts too
    Action<PixelBuffer>? next;
    bool whole;
    int pad;
    bool working, closed;

    public void Show(PixelOp op) => Show(op.Run, op.Pad, op.WholeLayer);

    /// <summary>Shows an effect; null shows the layer as it is.</summary>
    public void Show(Action<PixelBuffer>? run, int pad = 0, bool whole = false)
    {
        if (run is null)
        {
            next = null;
            view.Preview = null;
            return;
        }
        (next, this.pad, this.whole) = (run, pad, whole);
        if (!working) _ = Work();
    }

    async Task Work()
    {
        working = true;
        try
        {
            while (next is { } run && !closed)
            {
                next = null;
                int level = view.MipLevel;
                var (area, all, margin) = (view.VisibleArea, whole, pad);
                // An effect that needs the whole layer runs on a copy of at most about two megapixels.
                if (all) while (((long)doc.Width * doc.Height >> (2 * level)) > 2_000_000) level++;
                var part = await Task.Run(() => Make(run, level, all ? doc.Bounds : area.Grow(margin).Intersect(doc.Bounds)));
                if (closed) return;
                if (part is not null) view.Preview = new LayerPreview(layer.Id, [part], UnderMask: true);
            }
        }
        finally
        {
            working = false;
        }
    }

    PreviewPart? Make(Action<PixelBuffer> run, int level, IntRect area)
    {
        if (area.IsEmpty) return null;
        var src = bare.Mip(level);
        int step = 1 << level;
        var r = IntRect.FromEdges(area.X / step, area.Y / step, (area.Right + step - 1) / step, (area.Bottom + step - 1) / step).Intersect(src.Bounds());
        var buffer = PixelBuffer.Read(src, r);
        var work = new PixelBuffer(r.W, r.H, buffer.Data) { Scale = 1.0 / step, OriginX = r.X, OriginY = r.Y };
        run(work);
        var result = work.ToRaster();
        if (doc.Selection is { } sel)
        {
            // Outside the selection the layer stays as it was.
            Par.Rows(r.H, (y0, y1) =>
            {
                for (int y = y0; y < y1; y++)
                {
                    int my = Math.Min(sel.Mask.Height - 1, (r.Y + y) * step);
                    for (int x = 0; x < r.W; x++)
                    {
                        int m = sel.Mask.Data[my * sel.Mask.Width + Math.Min(sel.Mask.Width - 1, (r.X + x) * step)];
                        if (m == 255) continue;
                        int o = y * result.Stride + x * 4, s = (r.Y + y) * src.Stride + (r.X + x) * 4;
                        for (int c = 0; c < 4; c++) result.Data[o + c] = (byte)((result.Data[o + c] * m + src.Data[s + c] * (255 - m) + 127) / 255);
                    }
                }
            });
        }
        return new PreviewPart(result, (double)r.X * step, (double)r.Y * step, step);
    }

    public void Dispose()
    {
        closed = true;
        view.Preview = null;
    }
}
