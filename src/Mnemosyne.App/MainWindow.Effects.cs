using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Mnemosyne.Core;

namespace Mnemosyne.App;

/// <summary>Layer > Outline and Shadow.</summary>
public sealed partial class MainWindow
{
    static readonly (string Id, string Name)[] directions =
        [("45", "Down and right"), ("90", "Down"), ("135", "Down and left"), ("180", "Left"), ("225", "Up and left"), ("270", "Up"), ("315", "Up and right"), ("0", "Right")];

    void OutlineAndShadow()
    {
        FinishWork(); // words that are still being typed become a layer first
        if (!Ready()) return;
        var d = Editor.Doc!;
        var layer = d.ActiveLayer;
        var before = layer.Effects;
        if (before is null && (layer.Unhidden.IsEmpty() || LayerEffects.Full(layer.Unhidden, d.Bounds)))
        {
            Status(layer.Unhidden.IsEmpty() ? $"\"{layer.Name}\" is empty. Write or paint something first, or click another layer." : $"\"{layer.Name}\" fills the whole picture, so an outline or shadow has no room to show. Click a layer with something smaller on it, such as words.", problem: true);
            return;
        }
        // The first time there is a soft shadow right away, in a size that suits the picture.
        double size = Math.Clamp(Math.Round(Math.Min(d.Width, d.Height) / 100.0), 3, 40);
        var start = before ?? new LayerEffects { ShadowStrength = 0.6, ShadowDistance = size, ShadowSoftness = size };
        string angle = (((start.ShadowAngle % 360) + 360) % 360).ToString("0.##", CultureInfo.InvariantCulture);
        static NumberField Slide(string id, string label, double max, double value, string tip) => new(id, label, 0, Math.Max(max, Math.Ceiling(value)), Math.Round(value, 1), 1, Slide: true, Tip: tip);
        var form = new Form(this, "Outline and Shadow",
        [
            Slide("outline_width", "Outline", 50, start.OutlineWidth, "How wide the outline is, in pixels. 0 is no outline"),
            ColorOf("outline_color", "Outline color", start.OutlineColor),
            Slide("shadow_strength", "Shadow", 100, start.ShadowStrength * 100, "How dark the shadow is, in percent. 0 is no shadow"),
            Slide("shadow_distance", "Distance", 100, start.ShadowDistance, "How far the shadow falls. 0 makes a glow all around"),
            Slide("shadow_softness", "Softness", 100, start.ShadowSoftness, "From a sharp edge to a soft blur"),
            ColorOf("shadow_color", "Shadow color", start.ShadowColor),
            new ChoiceField("shadow_angle", "The shadow falls", angle, directions.Any(x => x.Id == angle) ? directions : [.. directions, (angle, angle + "°")]),
        ], canReset: true);
        var now = start;
        bool waiting = false, open = true;
        void Try(LayerEffects? e)
        {
            if (Editor.Doc == d && d.FindLayer(layer.Id) == layer) Editor.TryEffects(layer, e);
        }
        form.OnChange = (v, _) =>
        {
            now = Effects(v);
            if (waiting) return;
            waiting = true; // while a big picture is being drawn, only the newest setting counts
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                waiting = false;
                if (open) Try(now.Any ? now : null);
            });
        };
        Try(start);
        PlaceBeside(form);
        var answer = form.Ask();
        open = false;
        Try(before);
        if (answer is null) return;
        var e = Effects(answer);
        _ = Run("set_layer_effects", J(("layer_id", layer.Id), ("outline_width", e.OutlineWidth), ("outline_color", e.OutlineColor), ("shadow_strength", e.ShadowStrength), ("shadow_color", e.ShadowColor),
            ("shadow_distance", e.ShadowDistance), ("shadow_angle", e.ShadowAngle), ("shadow_softness", e.ShadowSoftness)));

        static LayerEffects Effects(JsonObject v) => new()
        {
            OutlineWidth = v["outline_width"]!.GetValue<double>(), OutlineColor = v["outline_color"]!.GetValue<string>(), ShadowStrength = v["shadow_strength"]!.GetValue<double>() / 100, ShadowColor = v["shadow_color"]!.GetValue<string>(),
            ShadowDistance = v["shadow_distance"]!.GetValue<double>(), ShadowSoftness = v["shadow_softness"]!.GetValue<double>(), ShadowAngle = double.Parse(v["shadow_angle"]!.GetValue<string>(), CultureInfo.InvariantCulture),
        };
    }

    /// <summary>A color in a form: a button in that color, which opens the color window.</summary>
    static CustomField ColorOf(string id, string label, string start)
    {
        string color = start;
        Border patch = new() { CornerRadius = new CornerRadius(3), Width = 62, Height = 18 };
        void Show(string c)
        {
            color = c;
            var s = CssColor.Parse(c);
            patch.Background = new SolidColorBrush(Color.FromRgb(s.Red, s.Green, s.Blue));
        }
        Show(start);
        return new CustomField(id, form =>
        {
            var pick = new Button { Content = patch, Padding = new Thickness(4) }.Named("field-" + id, label, "Choose another color");
            pick.On(() =>
            {
                if (ColorDialog.Pick(Window.GetWindow(form)!, label, color) is not { } c) return;
                Show(c);
                form.Tell(id);
            });
            return Ui.Table("* Auto", "Auto", Ui.Words(label).At(), pick.At(0, 1));
        }, () => color, () => Show(start));
    }
}
