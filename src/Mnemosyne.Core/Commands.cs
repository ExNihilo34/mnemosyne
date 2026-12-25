using System.Text.Json.Nodes;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>What a command is called, what it does and which settings it takes (from Resources/commands.json).</summary>
public sealed record CommandInfo(string Name, string Label, bool Ai, bool Draws, bool NeedsDocument, string Description, JsonObject Params);

public enum CommandSource { User, Ai }

/// <summary>Makes a picture from words. The program plugs in the Stable Diffusion server here.</summary>
public interface IPictureMaker
{
    /// <summary>Returns the finished picture file (PNG or JPEG).</summary>
    Task<byte[]> Generate(PictureRequest request, CancellationToken cancel);
}

public sealed record PictureRequest(string Prompt, string? NegativePrompt, int Width, int Height, int? Steps, long? Seed);

public sealed partial class Editor
{
    public static IReadOnlyDictionary<string, CommandInfo> Commands { get; } = LoadCommands();

    static Dictionary<string, CommandInfo> LoadCommands()
    {
        using var stream = typeof(Editor).Assembly.GetManifestResourceStream("commands.json")!;
        return JsonNode.Parse(stream)!.AsArray().Select(n => n!.AsObject()).Select(o => new CommandInfo(
            o["name"]!.GetValue<string>(), o["label"]!.GetValue<string>(), o["ai"]!.GetValue<bool>(), o["draws"]?.GetValue<bool>() ?? false,
            o["needsDocument"]?.GetValue<bool>() ?? true, o["description"]!.GetValue<string>(), o["params"]!.AsObject())).ToDictionary(c => c.Name);
    }

    Dictionary<string, Func<Args, JsonObject?>>? handlers;

    /// <summary>Plugged in by the program; null when there is no picture generator.</summary>
    public IPictureMaker? PictureMaker { get; set; }

    /// <summary>True while a longer command is running in the background.</summary>
    public bool Busy { get; private set; }
    public string? BusyLabel { get; private set; }
    public event Action? BusyChanged;

    static readonly HashSet<string> slow =
    [
        .. PixelOp.Names, "heal_area", "select_color", "fill_area", "feather_selection", "change_selection", "select_layer_pixels", "select_subject", "remove_background", "crop_image", "crop_to_selection", "resize_image",
        "resize_canvas", "rotate_image", "flip_image", "flatten_image", "merge_down", "layer_via_copy", "add_layer_mask", "remove_layer_mask", "add_adjustment_layer", "set_layer_mask", "invert_layer_mask", "set_layer_effects", "select_polygon", "select_ellipse", "move_layer", "align_layer", "transform_layer", "draw_gradient",
    ];

    (CommandInfo, Args) Prepare(string name, JsonNode? args, CommandSource source)
    {
        if (!Commands.TryGetValue(name, out var cmd)) throw new CommandException($"there is no command called \"{name}\"");
        if (source == CommandSource.Ai && !cmd.Ai) throw new CommandException($"\"{name}\" can't be used by the AI");
        if (cmd.NeedsDocument && Doc is null) throw new CommandException("no image is open");
        if (Busy) throw new CommandException($"Mnemosyne is still working on {BusyLabel}. Try again in a moment");
        KeepAdjustment();
        forAi = source == CommandSource.Ai;
        if (forAi && Doc is { MaskActive: true, ActiveLayer.Adjustment: null } d)
        {
            d.MaskActive = false; // the AI always means the layer
            Notify(Change.Layers);
        }
        return (cmd, new Args(Validator.Check(cmd.Params, args)));
    }

    /// <summary>Runs a command right away. Throws a <see cref="CommandException"/> with a plain message if it can't.</summary>
    public JsonObject Execute(string name, JsonNode? args = null, CommandSource source = CommandSource.User)
    {
        var (_, checkedArgs) = Prepare(name, args, source);
        return Finish(name, checkedArgs);
    }

    JsonObject Finish(string name, Args args)
    {
        CancelStroke();
        handlers ??= BuildHandlers();
        if (!handlers.TryGetValue(name, out var run)) throw new CommandException($"\"{name}\" can only be used from the window");
        try
        {
            return run(args) ?? new JsonObject { ["ok"] = true };
        }
        finally
        {
            if (!Busy) Flush();
        }
    }

    /// <summary>Runs a command; slow ones on big pictures run in the background so the window stays responsive.</summary>
    public async Task<JsonObject> ExecuteAsync(string name, JsonNode? args = null, CommandSource source = CommandSource.User, CancellationToken cancel = default)
    {
        var (cmd, checkedArgs) = Prepare(name, args, source);
        if (name == "generate_image") return await GenerateImage(checkedArgs, cancel);
        if (!slow.Contains(name) || Doc is null || (long)Doc.Width * Doc.Height < 500_000) return Finish(name, checkedArgs);
        return await InBackground(cmd.Label, () => Finish(name, checkedArgs));
    }

    Task? background;

    /// <summary>For when Windows shuts down: waits until the picture is whole again. False if that takes too long.</summary>
    public bool WaitForWork(TimeSpan atMost)
    {
        try
        {
            return background?.Wait(atMost) ?? true;
        }
        catch (AggregateException)
        {
            return true; // the work failed, and failed work leaves the picture as it was
        }
    }

    /// <summary>Runs work off the window's thread. Nothing else may change the picture until it is done.</summary>
    public async Task<T> InBackground<T>(string label, Func<T> work)
    {
        if (Busy) throw new CommandException($"Mnemosyne is still working on {BusyLabel}. Try again in a moment");
        CancelStroke();
        BusyLabel = label;
        Busy = true;
        BusyChanged?.Invoke();
        try
        {
            var task = Task.Run(work);
            background = task;
            return await task;
        }
        finally
        {
            background = null;
            Busy = false;
            BusyLabel = null;
            BusyChanged?.Invoke();
            Flush();
        }
    }

    static JsonObject Ok(params (string Key, JsonNode? Value)[] values)
    {
        var o = new JsonObject();
        foreach (var (k, v) in values) o[k] = v;
        return o;
    }

    Dictionary<string, Func<Args, JsonObject?>> BuildHandlers()
    {
        var h = new Dictionary<string, Func<Args, JsonObject?>>
        {
            // ---------- the picture and its layers ----------
            ["get_document_info"] = _ => D.Describe(),
            ["view_canvas"] = _ => Ok(("image", true)), // whoever asked turns this into a real picture
            ["new_document"] = NewDocument,
            ["add_layer"] = a =>
            {
                var layer = new Layer(NameOr(a, $"Layer {D.Layers.Count}"), D.Width, D.Height);
                Insert(layer, D.IndexOf(D.ActiveLayerId) + 1, "New Layer");
                return Ok(("layer_id", layer.Id), ("name", layer.Name));
            },
            ["select_layer"] = a =>
            {
                D.ActiveLayerId = Target(a).Id;
                Notify(Change.Layers);
                return Ok(("active_layer_id", D.ActiveLayerId));
            },
            ["rename_layer"] = a =>
            {
                var l = Target(a);
                SetProperty(l, "Rename Layer", l.Name, a.Text("name", ""), v => l.Name = v);
                return Ok(("layer_id", l.Id), ("name", l.Name));
            },
            ["set_layer_visibility"] = a =>
            {
                var l = Target(a);
                SetProperty(l, "Layer Visibility", l.Visible, a.Flag("visible"), v => l.Visible = v);
                return Ok(("layer_id", l.Id), ("visible", l.Visible));
            },
            ["set_layer_blend_mode"] = a =>
            {
                var l = Target(a);
                SetProperty(l, "Blend Mode", l.BlendMode, a.Text("blend_mode", "normal"), v => l.BlendMode = v);
                return Ok(("layer_id", l.Id), ("blend_mode", l.BlendMode));
            },
            ["set_layer_opacity"] = a =>
            {
                var l = Target(a);
                SetProperty(l, "Layer Opacity", l.Opacity, a.Num("opacity"), v => l.Opacity = v);
                return Ok(("layer_id", l.Id), ("opacity", l.Opacity));
            },
            ["set_layer_clipping"] = a =>
            {
                var l = Target(a);
                bool on = a.Flag("clipped");
                if (on)
                {
                    int i = D.IndexOf(l.Id);
                    if (i == 0) throw new CommandException($"there is no layer below \"{l.Name}\" to clip it to");
                    if (D.Layers[i - 1].Adjustment is not null && Compositor.BaseOf(D.Layers, D.Layers[i - 1]) is null) throw new CommandException($"the layer below, \"{D.Layers[i - 1].Name}\", is an adjustment layer and has no shape to clip to. Move \"{l.Name}\" down first");
                }
                SetProperty(l, on ? "Clip to Layer Below" : "Release from Layer Below", l.Clipped, on, v => l.Clipped = v);
                return Ok(("layer_id", l.Id), ("clipped", l.Clipped));
            },
            ["delete_layer"] = a =>
            {
                var l = Target(a);
                if (D.Layers.Count <= 1) throw new CommandException("the last layer can't be deleted");
                int i = D.IndexOf(l.Id);
                var rest = D.Layers.Where(x => x != l).ToList();
                Remove(l, "Delete Layer", D.ActiveLayerId == l.Id ? rest[Math.Max(0, i - 1)].Id : D.ActiveLayerId);
                return Ok(("deleted_layer_id", l.Id));
            },
            ["duplicate_layer"] = a =>
            {
                var from = Target(a);
                var copy = from.Copy(NameOr(a, $"{from.Name} copy"));
                Insert(copy, D.IndexOf(from.Id) + 1, "Duplicate Layer");
                return Ok(("layer_id", copy.Id), ("name", copy.Name));
            },
            ["layer_via_copy"] = a =>
            {
                var from = WithPixels(Target(a));
                bool cut = a.Flag("cut");
                string label = cut ? "Layer via Cut" : "Layer via Copy";
                return History.Grouped(label, () =>
                {
                    var layer = new Layer(NameOr(a, cut ? "Cut layer" : "Copied layer"), Selection.Cut(from.Unhidden, D.Selection));
                    layer.SetEffects(from.Effects);
                    if (cut) Paint(from, "Cut", Clear);
                    Insert(layer, D.IndexOf(from.Id) + 1, label);
                    return Ok(("layer_id", layer.Id), ("name", layer.Name));
                });
            },
            ["merge_down"] = a =>
            {
                var top = Target(a);
                int i = D.IndexOf(top.Id);
                if (i <= 0) throw new CommandException("there is no layer below to merge into");
                var below = D.Layers[i - 1];
                if (below.Adjustment is not null) throw new CommandException($"the layer below, \"{below.Name}\", is an adjustment layer and can't hold a picture. Merge that one down first, or move it");
                bool onto = Compositor.BaseOf(D.Layers, top) == below;
                if (below.Clipped && !top.Clipped) throw new CommandException($"\"{below.Name}\" is clipped to the layer below it, so \"{top.Name}\" would be cut off too. Release it from the layer below first");
                return History.Grouped("Merge Down", () =>
                {
                    // What is clipped has to be cut to the shape of the layer before that gets its outline and shadow for good.
                    var joined = onto ? new Raster(D.Width, D.Height) : null;
                    if (joined is not null)
                    {
                        var one = Compositor.Scene([below, top]);
                        if (one.Count > 0) Compositor.Draw([one[0] with { Blend = SKBlendMode.SrcOver, Opacity = 1 }], joined, joined.Bounds());
                        else joined = null; // the layer below is hidden
                    }
                    MergeLook(below, "Merge Down");
                    if (joined is not null) Paint(below, "Merge Down", (px, area) => px.WriteRegion(area, joined.CopyRegion(area)), clip: false);
                    else if (top is { Visible: true, Adjustment: not null }) MergeAdjustment(top, below);
                    else if (top.Visible)
                        PaintWith(below, "Merge Down", c =>
                        {
                            using var img = top.Shown.AsImage();
                            using var paint = ImageDocument.LayerPaint(top);
                            c.DrawImage(img, 0, 0, SKSamplingOptions.Default, paint);
                        }, clip: false);
                    Remove(top, "Merge Down", below.Id);
                    return Ok(("layer_id", below.Id));
                });
            },
            ["flatten_image"] = _ =>
            {
                var d = D;
                var (layers, active) = (d.Layers, d.ActiveLayerId);
                var flat = new Layer("Background", d.Composite());
                void Apply(List<Layer> list, string id)
                {
                    d.Layers = [.. list];
                    d.ActiveLayerId = id;
                    Edited(Change.Layers | Change.Pixels, d.Bounds);
                }
                Apply([flat], flat.Id);
                History.Record(new HistoryEntry("Flatten Image", () => Apply(layers, active), () => Apply([flat], flat.Id), layers.Sum(l => l.Pixels.ByteCount)));
                return Ok(("layer_id", flat.Id));
            },
            ["move_layer_in_stack"] = a =>
            {
                var l = Target(a);
                int from = D.IndexOf(l.Id), last = D.Layers.Count - 1;
                int to = a.Text("direction") switch { "up" => Math.Min(last, from + 1), "down" => Math.Max(0, from - 1), "top" => last, _ => 0 };
                MoveInStack(l, to);
                return Ok(("layer_id", l.Id), ("position_from_bottom", to));
            },

            // ---------- painting ----------
            ["fill_layer"] = a =>
            {
                PaintWith(PaintTarget(a), "Fill", c =>
                {
                    using var p = FillPaint(a, a.Color("color"));
                    c.DrawPaint(p);
                });
                return null;
            },
            ["clear_layer"] = a =>
            {
                var target = PaintTarget(a);
                if (target.IsMask) PaintWith(target, "Hide", c => c.DrawColor(SKColors.Black)); // on a mask, clearing means hiding
                else Paint(target, "Clear Layer", Clear);
                return null;
            },
            ["draw_rectangle"] = a =>
            {
                double x = a.Num("x"), y = a.Num("y"), w = a.Num("width"), ht = a.Num("height");
                float r = (float)Math.Min(a.Num("corner_radius"), Math.Min(w, ht) / 2);
                using var b = new SKPathBuilder();
                b.AddRoundRect(new SKRoundRect(Rect(x, y, w, ht), r));
                using var path = b.Detach();
                return DrawShape(a, "Rectangle", path, x + w / 2, y + ht / 2);
            },
            ["draw_ellipse"] = a =>
            {
                double x = a.Num("center_x"), y = a.Num("center_y"), rx = a.Num("radius_x"), ry = a.Num("radius_y");
                using var b = new SKPathBuilder();
                b.AddOval(Rect(x - rx, y - ry, rx * 2, ry * 2));
                using var path = b.Detach();
                return DrawShape(a, "Ellipse", path, x, y);
            },
            ["draw_line"] = DrawLine,
            ["draw_path"] = a =>
            {
                using var path = SKPath.ParseSvgPathData(a.Text("d", "")) ?? throw new CommandException("the path data could not be read");
                return DrawShape(a, "Path", path, 0, 0);
            },
            ["draw_gradient"] = DrawGradient,
            ["draw_text"] = a =>
            {
                PaintWith(Target(a), "Text", c =>
                {
                    double x = a.Num("x"), y = a.Num("y");
                    c.RotateDegrees((float)a.Num("rotation"), (float)x, (float)y);
                    TextRenderer.DrawLine(c, a.Text("text", ""), x, y, a.Num("size", 48), a.Text("font", "Segoe UI"), a.Flag("bold"), a.Flag("italic"), a.Text("align", "left"),
                        a.Color("color"), a.Has("outline") ? a.Color("outline") : null, a.Num("outline_width", 2), a.Num("opacity", 1));
                });
                return null;
            },
            ["brush_stroke"] = a => RunStroke(a, "Brush", new StrokeSettings { Color = a.Color("color") }),
            ["erase_stroke"] = a => RunStroke(a, "Eraser", new StrokeSettings { Kind = StrokeKind.Erase }),
            ["clone_stroke"] = a =>
            {
                var first = a.Points("points")[0];
                return RunStroke(a, "Clone Stamp", new StrokeSettings
                {
                    Kind = StrokeKind.Clone,
                    OffsetX = (int)Math.Round(a.Num("source_x") - first.X),
                    OffsetY = (int)Math.Round(a.Num("source_y") - first.Y),
                });
            },
            ["retouch_stroke"] = a => RunStroke(a, "Retouch", new StrokeSettings { Kind = StrokeKind.Retouch, Retouch = Enum.Parse<RetouchKind>(a.Text("effect", "lighten"), ignoreCase: true) }),
            ["heal_area"] = a =>
            {
                var layer = WithPixels(PaintTarget(a));
                float size = (float)a.Num("size", 30);
                var points = a.Points("points");
                var hole = Shape((c, p) =>
                {
                    using var b = new SKPathBuilder();
                    b.AddPoly(points.Select(q => new SKPoint((float)q.X, (float)q.Y)).ToArray(), false);
                    if (points.Count == 1) c.DrawCircle((float)points[0].X, (float)points[0].Y, size / 2, p);
                    else
                    {
                        using var path = b.Detach();
                        (p.Style, p.StrokeWidth, p.StrokeCap, p.StrokeJoin) = (SKPaintStyle.Stroke, size, SKStrokeCap.Round, SKStrokeJoin.Round);
                        c.DrawPath(path, p);
                    }
                });
                if (D.Selection?.Mask.Data is { } selected)
                    for (int i = 0; i < selected.Length; i++)
                        if (selected[i] == 0) hole.Data[i] = 0;
                HealHole(layer, "Healing Brush", hole, "Use a smaller brush", clip: true);
                return null;
            },
            ["remove_selected"] = a =>
            {
                var layer = PaintTarget(a);
                if (layer.Text is not null) throw new CommandException($"\"{layer.Name}\" is a layer with words. Click the layer with the picture first");
                if (D.Selection is not { } sel) throw new CommandException("select what should disappear first");
                WithPixels(layer);
                // Selections often stop a pixel or two before the thing really ends, and that rest would show up again all over the filling.
                HealHole(layer, "Remove", Selection.Grow(sel.Mask, a.Int("grow", 3)), "Select less", clip: false);
                return null;
            },
            ["fill_area"] = a =>
            {
                var layer = WithPixels(PaintTarget(a));
                var source = a.Flag("sample_all_layers") ? D.Composite() : layer.Pixels;
                var mask = Selection.ColorRange(PixelBuffer.Read(source, source.Bounds()), a.Int("x"), a.Int("y"), a.Num("tolerance", 32), a.Flag("contiguous", true));
                if (Selection.From(mask) is not { } found) return null;
                var color = a.Color("color");
                double alpha = a.Num("opacity", 1) * color.Alpha / 255;
                Paint(layer, "Paint Bucket", (px, area) => FillThrough(px, area, mask, color, alpha), bounds: found.Bounds);
                return null;
            },

            // ---------- words ----------
            ["add_text_layer"] = a =>
            {
                var t = ReadText(a, new TextSettings());
                string first = t.Text.Split('\n')[0].Trim();
                var layer = new Layer(NameOr(a, first.Length == 0 ? "Text" : Shorten(first, 40)), TextRenderer.Render(t, D.Width, D.Height)) { Text = t };
                Insert(layer, D.IndexOf(D.ActiveLayerId) + 1, "Type");
                return Ok(("layer_id", layer.Id), ("box", BoxJson(t)));
            },
            ["edit_text_layer"] = a =>
            {
                var layer = Target(a);
                if (layer.Text is null) throw new CommandException("that layer is not a text layer (it may have been painted on, which turns text into pixels)");
                SetText(layer, ReadText(a, layer.Text), "Edit Text");
                return Ok(("layer_id", layer.Id), ("box", BoxJson(layer.Text)));
            },

            // ---------- selecting ----------
            ["select_all"] = _ => Select(Shape((c, p) => c.DrawRect(Rect(0, 0, D.Width, D.Height), p)), null, "Select All"),
            ["deselect"] = _ =>
            {
                if (D.Selection is not null) SetSelection(null, "Deselect");
                return Ok(("selected", null));
            },
            ["invert_selection"] = _ =>
            {
                if (D.Selection is not { } s) return Ok(("selected", null), ("note", "Nothing is selected now."));
                var next = Selection.From(Selection.Invert(s.Mask));
                SetSelection(next, "Select Inverse");
                return Ok(("selected", next?.BoundsJson()));
            },
            ["select_rectangle"] = a => Select(Shape((c, p) =>
            {
                p.IsAntialias = false;
                c.DrawRect(Rect(Math.Round(a.Num("x")), Math.Round(a.Num("y")), Math.Round(a.Num("width")), Math.Round(a.Num("height"))), p);
            }), a, "Rectangular Marquee"),
            ["select_ellipse"] = a => Select(Shape((c, p) => c.DrawOval(Rect(a.Num("x"), a.Num("y"), a.Num("width"), a.Num("height")), p)), a, "Elliptical Marquee"),
            ["select_polygon"] = a =>
            {
                using var b = new SKPathBuilder();
                b.AddPoly(a.Points("points").Select(p => new SKPoint((float)p.X, (float)p.Y)).ToArray(), true);
                using var path = b.Detach();
                return Select(Shape((c, p) => c.DrawPath(path, p)), a, "Lasso");
            },
            ["select_color"] = a =>
            {
                var source = a.Flag("sample_all_layers") ? D.Composite() : Seen(Target(a));
                return Select(Selection.ColorRange(PixelBuffer.Read(source, source.Bounds()), (int)Math.Floor(a.Num("x")), (int)Math.Floor(a.Num("y")), a.Num("tolerance", 32), a.Flag("contiguous", true)), a, "Magic Wand");
            },
            ["feather_selection"] = a =>
            {
                if (D.Selection is not { } s) throw new CommandException("nothing is selected");
                var next = Selection.From(Selection.Feather(s.Mask, a.Num("radius")));
                SetSelection(next, "Feather");
                return Ok(("selected", next?.BoundsJson()));
            },
            ["change_selection"] = a =>
            {
                if (D.Selection is not { } s) throw new CommandException("nothing is selected");
                double smooth = a.Num("smooth"), grow = a.Num("grow"), soften = a.Num("soften");
                if (smooth == 0 && grow == 0 && soften == 0) return Ok(("selected", s.BoundsJson()));
                if (Selection.From(SelectionEdge.Change(s.Mask, smooth, grow, soften)) is not { } next) throw new CommandException("that would leave nothing selected. Move the edge in by less");
                SetSelection(next, "Selection Edge");
                return Ok(("selected", next.BoundsJson()));
            },
            ["select_layer_pixels"] = a =>
            {
                var layer = WithPixels(Target(a));
                var shown = layer.Shown;
                var mask = new Mask(shown.Width, shown.Height);
                Par.Rows(shown.Height, (y0, y1) =>
                {
                    for (int y = y0; y < y1; y++)
                    {
                        var row = shown.Row(y);
                        for (int x = 0; x < shown.Width; x++) mask.Data[y * shown.Width + x] = (byte)(row[x] >> 24);
                    }
                });
                if (Selection.From(mask) is null) throw new CommandException($"there is nothing on \"{layer.Name}\"");
                var next = Selection.From(Selection.Combine(D.Selection, mask, a.Text("mode", "replace")));
                SetSelection(next, "Select Layer Pixels");
                return Ok(("selected", next?.BoundsJson()));
            },
            ["select_subject"] = a =>
            {
                var source = a.Flag("sample_all_layers", true) ? D.Composite() : Seen(D.ActiveLayer);
                var (mask, _) = Selection.Background(PixelBuffer.Read(source, source.Bounds()), a.Num("tolerance", 32));
                var sel = Selection.From(Selection.Combine(D.Selection, Selection.Invert(mask), a.Text("mode", "replace")));
                if (sel is null) throw new CommandException("couldn't find a subject: the whole image looks like background");
                SetSelection(sel, "Select Subject");
                return Ok(("selected", sel.BoundsJson()));
            },
            ["sample_color"] = a =>
            {
                int x = (int)Math.Floor(a.Num("x")), y = (int)Math.Floor(a.Num("y"));
                var (r, g, b, al) = SampleColor(x, y, a.Has("layer_id") ? Target(a) : null);
                return Ok(("hex", CssColor.ToHex(r, g, b)), ("rgba", $"rgba({r},{g},{b},{(al / 255.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)})"));
            },

            // ---------- moving and the whole picture ----------
            ["move_layer"] = a => MoveLayer(Target(a), a.Int("dx"), a.Int("dy")),
            ["transform_layer"] = TransformLayer,
            ["crop_image"] = a => a.Num("angle") is var angle && angle != 0 ? CropTurned(a.Num("x"), a.Num("y"), a.Int("width"), a.Int("height"), angle) : Crop(a.Int("x"), a.Int("y"), a.Int("width"), a.Int("height")),
            ["crop_to_selection"] = _ =>
            {
                if (D.Selection is not { } s) throw new CommandException("nothing is selected");
                return Crop(s.Bounds.X, s.Bounds.Y, s.Bounds.W, s.Bounds.H);
            },
            ["resize_image"] = a =>
            {
                int w = a.Int("width"), ht = a.Int("height");
                double sx = w / (double)D.Width, sy = ht / (double)D.Height;
                return Transform("Image Size", w, ht, px => Resample.Resize(px, w, ht),
                    // Text stays editable when the picture is scaled evenly.
                    t => Math.Abs(sx - sy) < 0.01 ? t with { X = t.X * sx, Y = t.Y * sy, Size = t.Size * sx, OutlineWidth = t.OutlineWidth * sx } : null, Math.Sqrt(sx * sy), l => l with { At = (int)Math.Round(l.At * (l.Upright ? sx : sy)) });
            },
            ["resize_canvas"] = a =>
            {
                int w = a.Int("width"), ht = a.Int("height");
                string anchor = a.Text("anchor", "center");
                double fx = anchor.Contains("left") ? 0 : anchor.Contains("right") ? 1 : 0.5, fy = anchor.StartsWith("top") ? 0 : anchor.StartsWith("bottom") ? 1 : 0.5;
                return Shift("Canvas Size", w, ht, (int)Math.Floor((w - D.Width) * fx + 0.5), (int)Math.Floor((ht - D.Height) * fy + 0.5));
            },
            ["rotate_image"] = a =>
            {
                int deg = a.Int("degrees");
                if (deg is not (90 or 180 or 270)) throw new CommandException("degrees must be 90, 180 or 270");
                bool swap = deg != 180;
                var (oldW, oldH) = (D.Width, D.Height);
                return Transform($"Rotate {deg}°", swap ? D.Height : D.Width, swap ? D.Width : D.Height, px => Turn(px, deg, false, false), _ => null, lines: l => deg switch
                {
                    90 => new RulerLine(!l.Upright, l.Upright ? l.At : oldH - l.At),
                    270 => new RulerLine(!l.Upright, l.Upright ? oldW - l.At : l.At),
                    _ => l with { At = (l.Upright ? oldW : oldH) - l.At },
                });
            },
            ["flip_image"] = a =>
            {
                bool across = a.Text("direction") == "horizontal";
                int size = across ? D.Width : D.Height;
                return Transform(across ? "Flip Horizontal" : "Flip Vertical", D.Width, D.Height, px => Turn(px, 0, across, !across), _ => null, lines: l => l.Upright == across ? l with { At = size - l.At } : l);
            },
            ["remove_background"] = a =>
            {
                var layer = WithPixels(Target(a));
                var (mask, fraction) = Selection.Background(PixelBuffer.Read(layer.Pixels, layer.Pixels.Bounds()), a.Num("tolerance", 32));
                if (fraction > 0.97) throw new CommandException("almost everything looks like background. Try a lower tolerance.");
                var soft = Selection.Feather(mask, a.Num("softness", 1));
                if (a.Flag("as_mask"))
                {
                    // Hidden instead of erased, so it can come back. What was hidden already stays hidden.
                    var (old, sel, width) = (layer.Mask?.Pixels, D.Selection?.Mask.Data, D.Width);
                    var next = NewMask(i =>
                    {
                        int keep = 255 - (sel is null ? soft.Data[i] : soft.Data[i] * sel[i] / 255);
                        return (byte)(old is null ? keep : keep * old.Pixel(i % width, i / width).G / 255);
                    });
                    SetMask(layer, next, true, "Remove Background");
                    return Ok(("removed_percent", Math.Round(fraction * 100)));
                }
                Paint(layer, "Remove Background", (px, area) => EraseThrough(px, area, soft));
                return Ok(("removed_percent", Math.Round(fraction * 100)));
            },
        };
        AddMaskCommands(h);
        AddEffectCommands(h);
        AddAdjustmentCommands(h);
        AddAlignCommand(h);
        AddGuideCommand(h);
        foreach (string op in PixelOp.Names)
            h[op] = a =>
            {
                ApplyOp(op == "invert_colors" ? PaintTarget(a) : Target(a), PixelOp.Create(op, a));
                return null;
            };
        return h;
    }

    // ---------- the longer commands ----------

    static string NameOr(Args a, string fallback) => a.Text("name") is { } n && n.Trim().Length > 0 ? n : fallback;
    static string Shorten(string s, int most) => s.Length <= most ? s : s[..most];
    static SKRect Rect(double x, double y, double w, double h) => SKRect.Create((float)x, (float)y, (float)w, (float)h);

    JsonObject? NewDocument(Args a)
    {
        int w = a.Int("width"), h = a.Int("height");
        if (Doc is { Dirty: true }) throw new CommandException("the open image has unsaved changes. Ask the person to save it (or close it) first");
        if (ImageDocument.SizeProblem(w, h) is { } problem) throw new CommandException(problem);
        Open(new ImageDocument(w, h, a.Text("background", "white")));
        return Ok(("width", w), ("height", h), ("layer_id", D.ActiveLayerId));
    }

    /// <summary>Moves a layer to a position counted from the bottom (0 = behind everything).</summary>
    public void MoveInStack(Layer layer, int to)
    {
        KeepAdjustment();
        var d = D;
        int from = d.IndexOf(layer.Id);
        to = Math.Clamp(to, 0, d.Layers.Count - 1);
        if (from == to) return;
        void Move(int position, bool clipped)
        {
            d.Layers.Remove(layer);
            d.Layers.Insert(position, layer);
            layer.Clipped = clipped;
            Edited(Change.Layers | Change.Pixels, d.Bounds);
        }
        // Between clipped layers it joins them. Away from the layer it was clipped to, it is whole again.
        bool was = layer.Clipped;
        var on = Compositor.BaseOf(d.Layers, layer);
        var order = d.Layers.Where(l => l != layer).ToList();
        order.Insert(to, layer);
        layer.Clipped = true;
        bool now = Compositor.BaseOf(order, layer) is { } next && (next == on || to + 1 < order.Count && order[to + 1].Clipped);
        Move(to, now);
        History.Record(new HistoryEntry("Arrange Layer", () => Move(from, was), () => Move(to, now)));
        if (!Busy) Flush();
    }

    static SKPaint FillPaint(Args a, SKColor color) => new()
    {
        IsAntialias = true,
        Color = color.WithAlpha((byte)Math.Round(color.Alpha * a.Num("opacity", 1))),
        StrokeJoin = SKStrokeJoin.Round,
        StrokeCap = SKStrokeCap.Round,
    };

    JsonObject? DrawShape(Args a, string label, SKPath path, double cx, double cy)
    {
        if (!a.Has("fill") && !a.Has("stroke")) throw new CommandException("give a fill color, a stroke color, or both");
        PaintWith(Target(a), label, c =>
        {
            c.RotateDegrees((float)a.Num("rotation"), (float)cx, (float)cy);
            if (a.Has("fill"))
            {
                using var p = FillPaint(a, a.Color("fill"));
                c.DrawPath(path, p);
            }
            if (a.Has("stroke"))
            {
                using var p = FillPaint(a, a.Color("stroke"));
                p.Style = SKPaintStyle.Stroke;
                p.StrokeWidth = (float)a.Num("stroke_width", 2);
                c.DrawPath(path, p);
            }
        });
        return null;
    }

    JsonObject? DrawLine(Args a)
    {
        var pts = a.Points("points").Select(p => new SKPoint((float)p.X, (float)p.Y)).ToArray();
        using var b = new SKPathBuilder();
        b.MoveTo(pts[0]);
        if (a.Flag("smooth") && pts.Length > 2)
        {
            for (int i = 1; i < pts.Length - 1; i++)
                b.QuadTo(pts[i], new SKPoint((pts[i].X + pts[i + 1].X) / 2, (pts[i].Y + pts[i + 1].Y) / 2));
            b.LineTo(pts[^1]);
        }
        else
        {
            foreach (var p in pts.Skip(1)) b.LineTo(p);
        }
        bool closed = a.Flag("closed");
        if (closed) b.Close();
        using var path = b.Detach();
        PaintWith(Target(a), "Line", c =>
        {
            if (closed && a.Has("fill"))
            {
                using var p = FillPaint(a, a.Color("fill"));
                c.DrawPath(path, p);
            }
            if (a.Has("color") || !(closed && a.Has("fill")))
            {
                using var p = FillPaint(a, a.Color("color"));
                p.Style = SKPaintStyle.Stroke;
                p.StrokeWidth = (float)a.Num("width", 4);
                c.DrawPath(path, p);
            }
        });
        return null;
    }

    JsonObject? DrawGradient(Args a)
    {
        var (start, end) = (a.Point("start"), a.Point("end"));
        var stops = a.Json["stops"]!.AsArray().Select(s => (Offset: (float)s!["offset"]!.GetValue<double>(), Color: CssColor.Parse(s["color"]!.GetValue<string>()))).OrderBy(s => s.Offset).ToList();
        var colors = stops.Select(s => s.Color).ToArray();
        var offsets = stops.Select(s => s.Offset).ToArray();
        float reach = Math.Max(1, SKPoint.Distance(start, end));
        bool rect = a.Has("x") && a.Has("y") && a.Has("width") && a.Has("height");
        PaintWith(PaintTarget(a), "Gradient", c =>
        {
            using var shader = a.Text("type") == "radial"
                ? SKShader.CreateRadialGradient(start, reach, colors, offsets, SKShaderTileMode.Clamp)
                : SKShader.CreateLinearGradient(start, end, colors, offsets, SKShaderTileMode.Clamp);
            using var p = FillPaint(a, SKColors.Black);
            p.Shader = shader;
            p.IsDither = true; // smoother skies: no visible steps between close colors
            if (rect) c.DrawRect(Rect(a.Num("x"), a.Num("y"), a.Num("width"), a.Num("height")), p);
            else c.DrawPaint(p);
        });
        return null;
    }

    JsonObject? RunStroke(Args a, string label, StrokeSettings settings)
    {
        var session = new StrokeSession(WithPixels(PaintTarget(a)), D.Selection, settings with { Size = a.Num("size", 20), Hardness = a.Num("hardness", 0.8), Opacity = a.Num("opacity", 1) });
        foreach (var (x, y) in a.Points("points")) session.Add(x, y);
        CommitStroke(session, label);
        return null;
    }

    static void FillThrough(Raster px, IntRect area, Mask mask, SKColor color, double alpha)
    {
        Par.Rows(area.H, (y0, y1) =>
        {
            for (int y = area.Y + y0; y < area.Y + y1; y++)
            {
                var d = px.Data.AsSpan(y * px.Stride, px.Stride);
                for (int x = area.X; x < area.Right; x++)
                {
                    int m = mask.Data[y * mask.Width + x];
                    if (m == 0) continue;
                    double k = alpha * m / 255, keep = 1 - k;
                    int o = x * 4;
                    d[o] = (byte)(d[o] * keep + color.Blue * k + 0.5);
                    d[o + 1] = (byte)(d[o + 1] * keep + color.Green * k + 0.5);
                    d[o + 2] = (byte)(d[o + 2] * keep + color.Red * k + 0.5);
                    d[o + 3] = (byte)(d[o + 3] * keep + 255 * k + 0.5);
                }
            }
        });
    }

    static void EraseThrough(Raster px, IntRect area, Mask mask)
    {
        Par.Rows(area.H, (y0, y1) =>
        {
            for (int y = area.Y + y0; y < area.Y + y1; y++)
            {
                var d = px.Data.AsSpan(y * px.Stride, px.Stride);
                for (int x = area.X; x < area.Right; x++)
                {
                    int keep = 255 - mask.Data[y * mask.Width + x];
                    for (int c = x * 4; c < x * 4 + 4; c++) d[c] = PixelBuffer.Mul255(d[c], keep);
                }
            }
        });
    }

    // ---------- words ----------

    static TextSettings ReadText(Args a, TextSettings t) => t with
    {
        Text = a.Text("text", t.Text),
        X = a.Num("x", t.X),
        Y = a.Num("y", t.Y),
        Size = a.Num("size", t.Size),
        Color = a.Text("color", t.Color),
        Font = a.Text("font", t.Font),
        Bold = a.Flag("bold", t.Bold),
        Italic = a.Flag("italic", t.Italic),
        Align = a.Text("align", t.Align),
        LineHeight = a.Num("line_height", t.LineHeight),
        Outline = a.Text("outline") ?? t.Outline,
        OutlineWidth = a.Num("outline_width", t.OutlineWidth),
    };

    static JsonObject BoxJson(TextSettings t)
    {
        var (x, y, w, h) = TextRenderer.Box(t);
        return Ok(("x", Math.Round(x)), ("y", Math.Round(y)), ("width", Math.Round(w)), ("height", Math.Round(h)));
    }

    void SetText(Layer layer, TextSettings next, string label)
    {
        var (text, pixels) = (layer.Text, layer.Pixels);
        var fresh = TextRenderer.Render(next, D.Width, D.Height);
        void Apply(TextSettings? t, Raster px)
        {
            layer.Text = t;
            layer.SetPixels(px);
            Edited(Change.Layers | Change.Pixels, D.Bounds);
        }
        Apply(next, fresh);
        History.Record(new HistoryEntry(label, () => Apply(text, pixels), () => Apply(next, fresh), fresh.ByteCount * 2));
    }

    /// <summary>
    /// Shows words while they are still being typed, without an undo step.
    /// The window finishes with add_text_layer or edit_text_layer, or puts the old pixels back.
    /// </summary>
    public void PreviewText(Layer layer, TextSettings? text, Raster? pixels = null)
    {
        layer.SetPixels(pixels ?? (text is null ? new Raster(D.Width, D.Height) : TextRenderer.Render(text, D.Width, D.Height)));
        Notify(Change.Pixels, D.Bounds);
        Flush();
    }

    // ---------- selecting ----------

    Mask Shape(Action<SKCanvas, SKPaint> draw)
    {
        var m = new Mask(D.Width, D.Height);
        m.Draw(draw);
        return m;
    }

    JsonObject Select(Mask shape, Args? a, string label)
    {
        var mask = Selection.Feather(Selection.Combine(D.Selection, shape, a?.Text("mode") ?? "replace"), a?.Num("feather") ?? 0);
        var sel = Selection.From(mask);
        SetSelection(sel, label);
        return sel is null ? Ok(("selected", null), ("note", "Nothing is selected now.")) : Ok(("selected", sel.BoundsJson()));
    }

    /// <summary>The color at a point, as seen on screen (or on one layer only).</summary>
    public (byte R, byte G, byte B, byte A) SampleColor(int x, int y, Layer? only = null)
    {
        if (!D.Bounds.Contains(x, y)) throw new CommandException("that point is outside the image");
        return only is { Adjustment: null } ? only.Shown.Pixel(x, y) : D.Composite(new IntRect(x, y, 1, 1)).Pixel(0, 0);
    }

    // ---------- moving, cropping, turning ----------

    JsonObject? MoveLayer(Layer layer, int dx, int dy)
    {
        if (layer.Adjustment is not null)
        {
            // Only the place where it works can move.
            if (layer.Mask is null) throw new CommandException($"\"{layer.Name}\" changes the whole picture, so there is nothing to move. Give it a mask to choose where it works");
            if (D.Selection is not null) throw new CommandException("deselect first (Ctrl+D) to move the mask of an adjustment layer");
            MoveMask(layer, Placement.None with { Dx = dx, Dy = dy }, D.Bounds, "Move");
            return null;
        }
        if (D.Selection is not { } sel)
            return History.Grouped<JsonObject?>("Move", () =>
            {
                MoveMask(layer, Placement.None with { Dx = dx, Dy = dy }, D.Bounds, "Move");
                if (layer.Text is { } t)
                {
                    // Words stay editable when they move.
                    SetText(layer, t with { X = t.X + dx, Y = t.Y + dy }, "Move");
                    return null;
                }
                var old = layer.Pixels.Clone();
                Paint(layer, "Move", (px, area) =>
                {
                    Clear(px, area);
                    CopyInto(old, px, dx, dy);
                });
                return null;
            });
        return History.Grouped<JsonObject?>("Move", () =>
        {
            var piece = Selection.Cut(layer.Pixels, sel);
            var place = new IntRect(sel.Bounds.X + dx, sel.Bounds.Y + dy, sel.Bounds.W, sel.Bounds.H);
            Paint(layer, "Move", (px, area) =>
            {
                EraseThrough(px, sel.Bounds, sel.Mask);
                px.Draw(c =>
                {
                    using var img = piece.AsImage();
                    c.DrawImage(img, dx, dy, SKSamplingOptions.Default);
                });
            }, clip: false, bounds: sel.Bounds.Union(place));
            var moved = new Mask(sel.Mask.Width, sel.Mask.Height);
            var r = place.Intersect(D.Bounds);
            for (int y = r.Y; y < r.Bottom && !r.IsEmpty; y++) // empty = it was moved right out of the picture
                Buffer.BlockCopy(sel.Mask.Data, (y - dy) * moved.Width + r.X - dx, moved.Data, y * moved.Width + r.X, r.W);
            SetSelection(Selection.From(moved), "Move");
            return null;
        });
    }

    /// <summary>
    /// What Free Transform works on: the selected pixels of a layer, or everything on it, cut to size.
    /// Null when there is nothing there.
    /// </summary>
    public (Raster Piece, IntRect Box)? PieceToTransform(Layer layer)
    {
        var from = D.Selection is { } sel ? Selection.Cut(layer.Pixels, sel) : layer.Pixels;
        var box = from.Used();
        return box.IsEmpty ? null : (from.Part(box), box);
    }

    JsonObject? TransformLayer(Args a)
    {
        var layer = Target(a);
        var how = new Placement(a.Num("scale_x", 1), a.Num("scale_y", 1), a.Num("angle"), a.Num("dx"), a.Num("dy"));
        if (Math.Abs(how.ScaleX) < 0.001 || Math.Abs(how.ScaleY) < 0.001) throw new CommandException("scale_x and scale_y can't be 0");
        if (PieceToTransform(layer) is not var (piece, box)) throw new CommandException(D.Selection is null ? "there is nothing on this layer" : "nothing on this layer is selected");
        if (how == Placement.None) return null;
        if (D.Selection is null && layer.Mask is not null)
            return History.Grouped("Free Transform", () =>
            {
                MoveMask(layer, how, box, "Free Transform");
                return TransformPiece(layer, how, piece, box);
            });
        return TransformPiece(layer, how, piece, box);
    }

    JsonObject? TransformPiece(Layer layer, Placement how, Raster piece, IntRect box)
    {
        if (D.Selection is null && layer.Text is { } t && how.ScaleX == how.ScaleY && how.Angle % 360 == 0 && t.Size * how.ScaleX is >= 1 and <= 2000)
        {
            // Words that only get bigger or smaller stay editable.
            double s = how.ScaleX, cx = box.X + box.W / 2.0, cy = box.Y + box.H / 2.0;
            SetText(layer, t with { X = cx + (t.X - cx) * s + how.Dx, Y = cy + (t.Y - cy) * s + how.Dy, Size = t.Size * s, OutlineWidth = t.OutlineWidth * s }, "Free Transform");
            return null;
        }
        var place = how.Bounds(box);
        if (D.Selection is not { } sel)
        {
            Paint(layer, "Free Transform", (px, area) =>
            {
                Clear(px, box);
                how.Draw(piece, box, px, area);
            }, clip: false, bounds: box.Union(place));
            return null;
        }
        return History.Grouped<JsonObject?>("Free Transform", () =>
        {
            Paint(layer, "Free Transform", (px, area) =>
            {
                EraseThrough(px, sel.Bounds, sel.Mask);
                how.Draw(piece, box, px, area);
            }, clip: false, bounds: sel.Bounds.Union(place));
            // The selection goes along. Its own middle can be elsewhere, so it is moved with the same matrix.
            SetSelection(Selection.From(how.Apply(sel.Mask, box, sel.Bounds)), "Free Transform");
            return null;
        });
    }

    JsonObject Shift(string label, int w, int h, int ox, int oy) => Transform(label, w, h, px =>
    {
        var result = new Raster(w, h);
        CopyInto(px, result, ox, oy);
        return result;
    }, t => t with { X = t.X + ox, Y = t.Y + oy }, lines: l => l with { At = l.At + (l.Upright ? ox : oy) });

    JsonObject Crop(int x, int y, int width, int height)
    {
        x = Math.Max(0, x);
        y = Math.Max(0, y);
        int w = Math.Min(D.Width - x, width), h = Math.Min(D.Height - y, height);
        if (w < 1 || h < 1) throw new CommandException("the crop area is outside the image");
        return Shift("Crop", w, h, -x, -y);
    }

    /// <summary>Crops to a frame that is turned around its own middle, which makes a tilted picture straight.</summary>
    JsonObject CropTurned(double x, double y, int width, int height, double angle)
    {
        double cx = x + width / 2.0, cy = y + height / 2.0;
        if (cx < 0 || cy < 0 || cx > D.Width || cy > D.Height) throw new CommandException("the crop area is outside the image");
        var back = SKMatrix.Concat(SKMatrix.CreateTranslation(width / 2f, height / 2f), SKMatrix.Concat(SKMatrix.CreateRotationDegrees((float)-angle), SKMatrix.CreateTranslation((float)-cx, (float)-cy)));
        return Transform("Crop", width, height, px =>
        {
            var result = new Raster(width, height);
            Placement.Paint(px, back, result, result.Bounds(), Resample.Smooth);
            return result;
        }, _ => null); // turned words are part of the picture
    }

    static Raster Turn(Raster px, int degrees, bool flipX, bool flipY)
    {
        bool swap = degrees is 90 or 270;
        var result = new Raster(swap ? px.Height : px.Width, swap ? px.Width : px.Height, clear: false);
        int w = px.Width, h = px.Height;
        Par.Rows(result.Height, (y0, y1) =>
        {
            var src = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(px.Data.AsSpan());
            for (int y = y0; y < y1; y++)
            {
                var row = result.Row(y);
                for (int x = 0; x < row.Length; x++)
                {
                    var (sx, sy) = degrees switch { 90 => (y, h - 1 - x), 180 => (w - 1 - x, h - 1 - y), 270 => (w - 1 - y, x), _ => (flipX ? w - 1 - x : x, flipY ? h - 1 - y : y) };
                    row[x] = src[sy * w + sx];
                }
            }
        });
        return result;
    }

    // ---------- pictures from words ----------

    async Task<JsonObject> GenerateImage(Args a, CancellationToken cancel)
    {
        var d = D;
        if (PictureMaker is null) throw new CommandException("no picture generator is set up");
        double x = a.Num("x"), y = a.Num("y"), w = a.Num("width", d.Width), h = a.Num("height", d.Height);
        // Generators need sizes in steps of 8, and get slow and strange above 1024.
        double s = Math.Min(1, 1024 / Math.Max(w, h));
        int Fit(double v) => Math.Max(64, (int)Math.Round(v * s / 8, MidpointRounding.AwayFromZero) * 8);
        var size = (W: Fit(w), H: Fit(h));
        byte[] file = await PictureMaker.Generate(new PictureRequest(a.Text("prompt", ""), a.Text("negative_prompt"), size.W, size.H,
            a.Has("steps") ? a.Int("steps") : null, a.Has("seed") ? (long)a.Num("seed") : null), cancel);
        if (Doc != d) throw new CommandException("the image was closed while the picture was being made");
        var picture = ImageFiles.Decode(file);
        var layer = new Layer(NameOr(a, "Generated: " + Shorten(a.Text("prompt", ""), 30)), d.Width, d.Height);
        Resample.Stretch(picture, layer.Pixels, Rect(x, y, w, h), Resample.Smooth);
        Insert(layer, d.IndexOf(d.ActiveLayerId) + 1, "Generate Image");
        Flush();
        return Ok(("layer_id", layer.Id), ("generated_size", Ok(("width", size.W), ("height", size.H))),
            ("placed_at", Ok(("x", x), ("y", y), ("width", w), ("height", h))));
    }
}
