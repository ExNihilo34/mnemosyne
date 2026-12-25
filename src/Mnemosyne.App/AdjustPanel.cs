using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Mnemosyne.Core;

namespace Mnemosyne.App;

/// <summary>
/// Looks and adjustments. With a picture layer chosen it offers new ones; with an adjustment layer chosen it shows
/// the settings of that one. The picture follows at once, and nothing below is ever changed for good.
/// </summary>
public sealed class AdjustPanel : DockPanel
{
    public sealed record KindOf(string Command, string Name, string Menu, Geometry Icon, Func<AdjustPanel, IReadOnlyList<Field>> Fields);

    static NumberField Slide(string id, string label, double min, double max, double start, string tip, double step = 1) => new(id, label, min, max, start, step, Slide: true, Tip: tip);
    static readonly ChoiceField channel = new("channel", "Colors", "rgb", ("rgb", "All (RGB)"), ("red", "Red only"), ("green", "Green only"), ("blue", "Blue only"));

    public static readonly IReadOnlyList<Field> LightFields =
    [
        Slide("exposure", "Brightness", -100, 100, 0, "Darker or brighter, without burning out the bright parts"), Slide("contrast", "Contrast", -100, 100, 0, "More or less difference between dark and light"),
        Slide("highlights", "Bright parts", -100, 100, 0, "Only the bright parts. To the left brings back a pale sky"), Slide("shadows", "Dark parts", -100, 100, 0, "Only the dark parts. To the right shows what is hidden in the shadows"),
        Slide("warmth", "Warmth", -100, 100, 0, "Bluer like a winter morning, or more golden like an evening"), Slide("tint", "Tint", -100, 100, 0, "Greener or pinker. Fixes the color of lamps in a photo"),
        Slide("vibrance", "Vividness", -100, 100, 0, "Paler or stronger colors. All the way to the left is black and white"),
    ];

    public static readonly IReadOnlyList<KindOf> Kinds =
    [
        new("adjust_light_color", "Light and Color", "_Light and Color", Icons.Light, _ => LightFields),
        new("adjust_levels", "Levels", "L_evels", Icons.Levels, p =>
        [
            new CustomField("graph", _ => p.tones = new ToneGraph(p.Tones(), 64), () => null),
            Slide("black", "Black point", 0, 254, 0, "Everything darker than this becomes black"), Slide("gamma", "Midtones", 0.1, 3, 1, "Above 1 is brighter, without changing black and white", 0.01), Slide("white", "White point", 1, 255, 255, "Everything brighter than this becomes white"), channel,
        ]),
        new("adjust_curves", "Curves", "Cur_ves", Icons.Curves, p =>
        {
            var curve = new CurveEditor(p.Tones());
            p.tones = curve;
            return
            [
                new CustomField("points", list =>
                {
                    curve.Changed += () => list.Tell("points");
                    curve.ToolTip = "Click the line to add a point, then drag it. Up is brighter, down is darker. Drag a point out of the box to remove it.";
                    return new Viewbox { StretchDirection = StretchDirection.DownOnly, MaxHeight = 200, Child = curve };
                }, () => curve.Points, curve.Reset, v => curve.SetPoints(v.AsArray())), channel,
            ];
        }),
        new("adjust_brightness_contrast", "Brightness/Contrast", "_Brightness/Contrast", Icons.Contrast, _ => [Slide("brightness", "Brightness", -100, 100, 0, "The same for dark and bright parts"), Slide("contrast", "Contrast", -100, 100, 0, "More or less difference between dark and light")]),
        new("adjust_hue_saturation", "Hue/Saturation", "_Hue/Saturation", Icons.Drop, _ => [Slide("hue", "Hue", -180, 180, 0, "Turns all colors around the color wheel"), Slide("saturation", "Saturation", -100, 100, 0, "Paler or stronger colors"), Slide("lightness", "Lightness", -100, 100, 0, "Towards black or white")]),
        new("desaturate", "Black and White", "Black and _White", Icons.DropOff, _ => []),
        new("invert_colors", "Invert", "_Invert", Icons.Invert, _ => []),
        new("adjust_posterize", "Posterize", "_Posterize", Icons.Steps, _ => [Slide("levels", "Steps", 2, 32, 4, "How many steps of every color are left")]),
        new("adjust_threshold", "Threshold", "_Threshold", Icons.Half, _ => [Slide("level", "Level", 1, 255, 128, "Darker than this becomes black, the rest white")]),
    ];

    public static KindOf Kind(string command) => Kinds.First(k => k.Command == command);

    readonly IShell shell;
    readonly StackPanel page = new();
    readonly ScrollViewer scroll;
    readonly StackPanel actions;
    readonly Button eye;
    readonly DispatcherTimer rest, pictures;
    readonly List<(Button Tile, Image Image, LightColor How)> tiles = [];
    ToneGraph? tones;
    FieldList? list;
    string shown = "none yet"; // what the page is made for
    string? key; // the settings it shows
    bool waiting;

    public Border Lead { get; } = new() { VerticalAlignment = VerticalAlignment.Center };
    public UIElement Title { get; } = Ui.Words("Adjust", "PanelTitle").Margin(4);

    public AdjustPanel(IShell shell)
    {
        this.shell = shell;
        eye = Ui.IconButton("adjust-eye", "Show or hide the adjustment", "Compare with and without this adjustment", Icons.Eye, () =>
        {
            if (Active is { } l) _ = shell.Run("set_layer_visibility", new JsonObject { ["layer_id"] = l.Id, ["visible"] = !l.Visible });
        }, 16);
        actions = Ui.Line(eye, Ui.IconButton("adjust-reset", "Reset", "Put every setting back", Icons.Refresh, () => list?.ResetAll(), 14),
            Ui.IconButton("adjust-delete", "Delete the adjustment", "Delete this adjustment. The picture below was never changed.", Icons.Trash, () =>
            {
                if (Active is { } l) _ = shell.Run("delete_layer", new JsonObject { ["layer_id"] = l.Id });
            }));
        var head = Ui.Table("* Auto", "30", Lead.At(), actions.At(0, 1)).Margin(10, 9, 6, 7);
        scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(14, 0, 8, 10), Focusable = false }.Named("adjust-page", "Adjust");
        SetDock(head, Dock.Top);
        Children.Add(head);
        Children.Add(scroll);
        // The step in Undo is made a moment after the last change, when the mouse button is up.
        rest = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        rest.Tick += (_, _) =>
        {
            if (Mouse.LeftButton == MouseButtonState.Pressed) return;
            rest.Stop();
            if (!shell.Editor.Busy) shell.Editor.KeepAdjustment();
        };
        pictures = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
        pictures.Tick += (_, _) =>
        {
            if (shell.Editor.Busy) return;
            pictures.Stop();
            ShowPictures();
        };
        shell.Editor.Changed += (c, _) =>
        {
            if ((c & (Change.Layers | Change.Document)) != 0) Refresh();
            if ((c & (Change.Layers | Change.Document | Change.Pixels | Change.Size)) != 0 && !waiting) pictures.Start();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) pictures.Start();
        };
        Refresh();
    }

    Layer? Active => shell.Editor.Doc?.ActiveLayer is { Adjustment: not null } l ? l : null;

    public async Task Add(KindOf kind, JsonObject? settings = null, string? name = null)
    {
        var args = new JsonObject { ["adjustment"] = kind.Command };
        if (settings is not null) args["settings"] = settings;
        if (name is not null) args["name"] = name;
        await shell.Run("add_adjustment_layer", args);
    }

    int[] Tones() => shell.Editor.Doc is { } d && Active is { } l ? Core.Adjust.Histogram(shell.Editor.Small(d.IndexOf(l.Id), 700)) : new int[256];

    static JsonObject SettingsOf(LightColor how) => new()
    {
        ["exposure"] = how.Exposure, ["contrast"] = how.Contrast, ["highlights"] = how.Highlights, ["shadows"] = how.Shadows, ["warmth"] = how.Warmth, ["tint"] = how.Tint, ["vibrance"] = how.Vibrance,
    };

    void Refresh()
    {
        if (shell.Editor.Busy)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, Refresh);
            return;
        }
        var l = Active;
        string wanted = shell.Editor.Doc is null ? "nothing" : l is null ? "new" : l.Id;
        if (wanted != shown)
        {
            (shown, key, list, tones) = (wanted, null, null, null);
            tiles.Clear();
            page.Children.Clear();
            scroll.ScrollToTop();
            if (wanted == "nothing") page.Children.Add(Ui.Words("Open a picture to try looks and adjustments on it.", "Help"));
            else if (l is null) MakeNew();
            else MakeSettings(l);
        }
        actions.Visibility = l is null ? Visibility.Collapsed : Visibility.Visible;
        if (l is null) return;
        eye.Content = Icons.Draw(l.Visible ? Icons.Eye : Icons.EyeOff, 16);
        if (key != l.Adjustment!.Key) ShowSettings(l.Adjustment);
    }

    void MakeNew()
    {
        page.Children.Add(Ui.Words("Looks", bold: true).Margin(0, 0, 0, 7));
        page.Children.Add(MakeTiles((id, name, how) => _ = Add(Kinds[0], SettingsOf(how), name)));
        page.Children.Add(Ui.Words("Adjustments", bold: true).Margin(0, 6, 0, 5));
        var all = new UniformGrid { Columns = 2, Margin = new Thickness(-6, 0, 0, 0) };
        foreach (var k in Kinds)
        {
            var words = new TextBlock { Text = k.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var b = new Button { Style = Ui.Style("RowBtn"), Padding = new Thickness(7, 6, 4, 6), Content = Ui.Table("24 *", "20", Icons.Paint(k.Icon, "Link", 16).At(), words.At(0, 1)), HorizontalContentAlignment = HorizontalAlignment.Stretch }
                .Named("add-" + k.Command, k.Name, $"{k.Name}: adds a layer you can change or delete any time");
            all.Children.Add(b.On(() => _ = Add(k)));
        }
        page.Children.Add(all);
        page.Children.Add(Ui.Words("Each one becomes a layer of its own. Your picture stays as it is.", "Help").Margin(0, 8));
    }

    UniformGrid MakeTiles(Action<string, string, LightColor> chosen)
    {
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -8, 0) };
        grid.SizeChanged += (_, e) => grid.Columns = Math.Clamp((int)(e.NewSize.Width / 86), 2, 7);
        foreach (var (id, name, how) in LightColor.Looks.Skip(1))
        {
            var image = new Image { Stretch = Stretch.UniformToFill, Height = 48, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var frame = new Border { Height = 48, CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = image };
            frame.SizeChanged += (_, e) => frame.Clip = new RectangleGeometry(new Rect(e.NewSize), 6, 6);
            var words = new TextBlock { Text = name, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 1) };
            var tile = new Button { Style = Ui.Style("TileBtn"), Content = Ui.Column(frame, words) }.Named("look-" + id, name, name).On(() => chosen(id, name, how));
            tiles.Add((tile, image, how));
            grid.Children.Add(tile);
        }
        return grid;
    }

    void MakeSettings(Layer l)
    {
        var kind = Kind(l.Adjustment!.Command);
        page.Children.Add(Ui.Line(Icons.Paint(kind.Icon, "Link", 17), Ui.Words(kind.Name, bold: true, size: 13).Margin(8)).Margin(0, 0, 0, 10));
        var fields = kind.Fields(this);
        list = new FieldList(fields, "adjust-", gap: 4);
        list.Changed += _ => Try();
        list.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.OriginalSource is not TextBox) return;
            shell.View.Focus();
            e.Handled = true;
        };
        page.Children.Add(fields.Count > 0 ? list : Ui.Words("This one has no settings. The opacity of the layer sets how strong it is.", "Help"));
        if (kind == Kinds[0])
        {
            page.Children.Add(Ui.Words("Start from a look", bold: true).Margin(0, 12, 0, 7));
            page.Children.Add(MakeTiles((_, _, how) =>
            {
                foreach (var (id, value) in SettingsOf(how)) list.Set(id, value!.DeepClone());
                Try();
            }));
        }
        page.Children.Add(Ui.Words(l.Mask is null ? "To change only a part, select it first, or add a mask with the button with the dot." : "Paint with the brush to choose where this works.", "Help").Margin(0, 10));
    }

    void ShowSettings(Adjustment a)
    {
        key = a.Key;
        var values = a.Settings;
        foreach (var (id, value) in values) list?.Set(id, value!.DeepClone());
        Mark(values);
    }

    void Mark(JsonObject values)
    {
        if (tones is not CurveEditor && values["black"] is { } black) tones?.Mark(black.GetValue<double>(), values["white"]!.GetValue<double>());
        foreach (var (tile, _, how) in tiles)
        {
            bool on = shown != "new" && SettingsOf(how).All(p => values[p.Key]?.GetValue<double>() == p.Value!.GetValue<double>());
            tile.Tag = on ? "on" : null;
            AutomationProperties.SetItemStatus(tile, on ? "Chosen" : "");
        }
    }

    /// <summary>Shows the settings on the picture. When a big picture can't keep up, only the newest ones count.</summary>
    void Try()
    {
        rest.Stop();
        rest.Start();
        if (waiting) return;
        waiting = true;
        var (l, from) = (Active, list);
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            waiting = false;
            if (l is null || l != Active || from != list || shell.Editor.Busy || list?.Read() is not { } v) return;
            if (v["black"] is { } black && v["white"]!.GetValue<double>() <= black.GetValue<double>()) v["white"] = Math.Min(255, black.GetValue<double>() + 1);
            var next = l.Adjustment!.With(v);
            key = next.Key;
            Mark(next.Settings);
            shell.Editor.TryAdjustment(l, next);
        });
    }

    string? pictured;

    void ShowPictures()
    {
        if (!IsVisible || shell.Editor.Doc is not { } d) return;
        // An adjustment shows what it does to the picture below it; new ones go above the active layer.
        int count = d.IndexOf(d.ActiveLayerId) + (Active is null ? 1 : 0);
        var below = d.Layers.Take(count);
        string now = shown + "|" + string.Join(",", below.Select(x => $"{x.Id} {x.Version} {x.Visible} {x.Opacity} {x.BlendMode} {x.MaskOn} {x.Mask?.Version}"));
        if (now == pictured) return;
        pictured = now;
        if (tones is not null) tones.Show(Tones());
        if (tiles.Count == 0) return;
        var small = shell.Editor.Small(count, 180);
        foreach (var (_, image, how) in tiles)
        {
            var b = PixelBuffer.Read(small, small.Bounds());
            PixelOp.Create("adjust_light_color", new Args(SettingsOf(how))).Run(b);
            var result = new Raster(small.Width, small.Height);
            b.Write(result, result.Bounds());
            image.Source = PictureClipboard.ToBitmap(result);
        }
    }
}
