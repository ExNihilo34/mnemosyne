using System.Text.Json.Nodes;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>
/// A change of colors that sits in the layer list as a layer of its own. The picture below stays as it is,
/// so the change can be adjusted, hidden or deleted at any time. It has the same names and settings as the command
/// that changes a layer for good.
/// </summary>
public sealed class Adjustment
{
    /// <summary>Only changes that look at one pixel at a time: they give the same result at every zoom.</summary>
    public static readonly IReadOnlyList<string> Commands =
    [
        "adjust_light_color", "adjust_levels", "adjust_curves", "adjust_brightness_contrast", "adjust_hue_saturation",
        "desaturate", "invert_colors", "adjust_posterize", "adjust_threshold",
    ];

    readonly JsonObject settings;

    public string Command { get; }
    public PixelOp Op { get; }
    public string Label => Op.Label;
    /// <summary>A copy of the settings.</summary>
    public JsonObject Settings => settings.DeepClone().AsObject();
    /// <summary>The same for two adjustments that do the same.</summary>
    public string Key { get; }

    public Adjustment(string command, JsonNode? values)
    {
        if (!Commands.Contains(command)) throw new CommandException($"there is no adjustment called \"{command}\"");
        // Every setting is written down, so "nothing said" and "left as it was" are the same thing.
        settings = Defaults(command);
        var given = values?.DeepClone().AsObject() ?? [];
        if (command == "adjust_curves" && given["points"] is null) given["points"] = settings["points"]!.DeepClone();
        given.Remove("layer_id");
        foreach (var (key, value) in Validator.Check(Editor.Commands[command].Params, given))
            if (value is not null) settings[key] = value.DeepClone();
        settings = JsonNode.Parse(settings.ToJsonString())!.AsObject(); // all numbers of the same kind, as if read from a file
        (Command, Op) = (command, PixelOp.Create(command, new Args(settings)));
        Key = command + settings.ToJsonString();
    }

    /// <summary>What a new adjustment of a kind starts with.</summary>
    public static JsonObject Defaults(string command) => command switch
    {
        "adjust_light_color" => new() { ["exposure"] = 0, ["contrast"] = 0, ["highlights"] = 0, ["shadows"] = 0, ["warmth"] = 0, ["tint"] = 0, ["vibrance"] = 0 },
        "adjust_levels" => new() { ["black"] = 0, ["white"] = 255, ["gamma"] = 1, ["output_black"] = 0, ["output_white"] = 255, ["channel"] = "rgb" },
        "adjust_curves" => new() { ["points"] = new JsonArray(new JsonArray(0, 0), new JsonArray(255, 255)), ["channel"] = "rgb" },
        "adjust_brightness_contrast" => new() { ["brightness"] = 0, ["contrast"] = 0 },
        "adjust_hue_saturation" => new() { ["hue"] = 0, ["saturation"] = 0, ["lightness"] = 0 },
        "adjust_posterize" => new() { ["levels"] = 4 },
        "adjust_threshold" => new() { ["level"] = 128 },
        _ => [],
    };

    /// <summary>The same kind with some settings changed; the others stay.</summary>
    public Adjustment With(JsonObject changes)
    {
        var next = Settings;
        foreach (var (key, value) in changes) next[key] = value?.DeepClone();
        return new Adjustment(Command, next);
    }
}

public sealed partial class Editor
{
    void AddAdjustmentCommands(Dictionary<string, Func<Args, JsonObject?>> h)
    {
        h["add_adjustment_layer"] = a =>
        {
            string kind = a.Text("adjustment", "");
            var change = new Adjustment(kind, a.Json["settings"]);
            var layer = new Layer(NameOr(a, change.Label), D.Width, D.Height);
            layer.SetAdjustment(change);
            var sel = D.Selection?.Mask.Data;
            if (sel is not null) layer.SetMask(NewMask(i => sel[i]));
            return History.Grouped("Add " + change.Label, () =>
            {
                Insert(layer, D.IndexOf(D.ActiveLayerId) + 1, "Add " + change.Label);
                if (sel is not null) SetSelection(null, "Add " + change.Label); // the mask has taken over its job
                return Ok(("layer_id", layer.Id), ("name", layer.Name));
            });
        };
        h["edit_adjustment_layer"] = a =>
        {
            var l = Target(a);
            if (l.Adjustment is not { } was) throw new CommandException("that layer is not an adjustment layer");
            var next = was.With(a.Json["settings"]?.AsObject() ?? []);
            SetAdjustment(l, was, next);
            return Ok(("layer_id", l.Id), ("settings", next.Settings));
        };
    }

    void SetAdjustment(Layer l, Adjustment was, Adjustment next)
    {
        if (was.Key == next.Key) return;
        var d = D;
        void Apply(Adjustment a)
        {
            l.SetAdjustment(a);
            Edited(Change.Layers | Change.Pixels, d.Bounds);
        }
        Apply(next);
        History.Record(new HistoryEntry("Change " + next.Label, () => Apply(was), () => Apply(next)));
    }

    // While a slider moves, the picture follows at once, but only the place where it stops becomes a step in Undo.
    (Layer Layer, Adjustment Before)? trying;

    /// <summary>Shows other settings right away. <see cref="KeepAdjustment"/> makes them a step; every command does that first.</summary>
    public void TryAdjustment(Layer l, Adjustment next)
    {
        if (Busy || l.Adjustment is null || D.FindLayer(l.Id) != l) return;
        if (trying is { } t && t.Layer != l) KeepAdjustment();
        trying ??= (l, l.Adjustment);
        l.SetAdjustment(next);
        Notify(Change.Pixels, D.Bounds);
        Flush();
    }

    public void KeepAdjustment()
    {
        if (trying is not { } t) return;
        trying = null;
        if (Doc?.FindLayer(t.Layer.Id) != t.Layer || t.Layer.Adjustment is not { } now) return;
        SetAdjustment(t.Layer, t.Before, now);
        Flush();
    }

    /// <summary>The layer, when it has pixels of its own to work on.</summary>
    static Layer WithPixels(Layer l) => l.Adjustment is null ? l
        : throw new CommandException($"\"{l.Name}\" is an adjustment layer: it only changes the colors below it. Click a layer with a picture first");

    /// <summary>What a layer looks like for sampling its colors. An adjustment has none, so the whole picture counts.</summary>
    Raster Seen(Layer l) => l.Adjustment is null ? l.Shown : D.Composite();

    /// <summary>Makes an adjustment part of the layer below it, for good.</summary>
    void MergeAdjustment(Layer top, Layer below)
    {
        var a = top.Adjustment!;
        Paint(below, "Merge Down", (px, area) =>
        {
            Raster? mask = top is { MaskOn: true, Mask: { } m } ? m.Pixels.Part(area) : null;
            Compositor.Adjust(px, area, a.Op.Run, BlendModes.For(top.BlendMode), top.Opacity, mask);
        }, clip: false);
    }

    /// <summary>A small copy of the lowest layers put together, for thumbnails and graphs.</summary>
    /// <param name="layers">How many layers, counted from the bottom.</param>
    public Raster Small(int layers, int maxSide) => Compositor.Small(D, layers, maxSide);
}
