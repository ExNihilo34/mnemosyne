using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mnemosyne.Core;

namespace Mnemosyne.App;

/// <summary>
/// Types words straight onto the picture. Click to start, or click words to change them.
/// Ctrl+Enter or a click elsewhere finishes, Esc cancels.
/// </summary>
public sealed class TypeTool : Tool
{
    readonly Canvas host; // sits on top of the picture and holds the box you type in
    TextBox? box;
    Layer? layer; // the text layer being changed, or null for new words
    ImageDocument? doc;
    TextSettings style = new();
    bool applying;

    readonly Action effects;

    public TypeTool(IShell shell, Canvas host, Action effects) : base(shell, "text", "Type Tool", Key.T, "Click to type, or click text to edit it. Ctrl+Enter finishes, Esc cancels.")
    {
        (this.host, this.effects) = (host, effects);
        shell.Palette.Changed += () => ChangeStyle(t => t with { Color = shell.Palette.Foreground });
    }

    public bool Editing => box is not null;
    public override Cursor Cursor => Cursors.IBeam;

    static readonly Lazy<IReadOnlyList<(string, string)>> fonts = new(() =>
        [.. TextRenderer.CommonFonts.Concat(TextRenderer.InstalledFonts.Except(TextRenderer.CommonFonts, StringComparer.OrdinalIgnoreCase)).Select(f => (f, f))]);

    public override IReadOnlyList<Option> Options
    {
        get
        {
            var o = Shell.Settings;
            return
            [
                new ChoiceOption("Font", fonts.Value, () => o.Font, v => { o.Font = v; ChangeStyle(t => t with { Font = v }); }, Width: 160, Fonts: true),
                new SliderOption("Size", 6, 400, 1, () => o.TextSize, v => { o.TextSize = v; ChangeStyle(t => t with { Size = v }); }, v => $"{v:0} px", Curved: true),
                new CheckOption("Bold", () => o.Bold, v => { o.Bold = v; ChangeStyle(t => t with { Bold = v }); }),
                new CheckOption("Italic", () => o.Italic, v => { o.Italic = v; ChangeStyle(t => t with { Italic = v }); }),
                new ChoiceOption("Align", [("left", "Left"), ("center", "Center"), ("right", "Right")], () => o.Align, v => { o.Align = v; ChangeStyle(t => t with { Align = v }); }),
                new ButtonOption("Outline and shadow...", effects, Tip: "Put an outline or a shadow around the words (Layer > Outline and Shadow)"),
            ];
        }
    }

    Layer? WordsAt(Pointer p)
    {
        for (int i = Doc.Layers.Count - 1; i >= 0; i--)
        {
            var l = Doc.Layers[i];
            if (l.Text is not { } t || !l.Visible) continue;
            var (x, y, w, h) = TextRenderer.Box(t);
            if (p.X >= x - 4 && p.X <= x + w + 4 && p.Y >= y - 4 && p.Y <= y + h + 4) return l;
        }
        return null;
    }

    public override void Down(Pointer p)
    {
        if (Editing)
        {
            Finish();
            return;
        }
        if (!Shell.Ready()) return;
        var o = Shell.Settings;
        layer = WordsAt(p);
        doc = Doc;
        if (layer?.Text is { } t)
        {
            style = t;
            // The bar shows the settings of these words, so changing one doesn't change the others.
            (o.Font, o.TextSize, o.Bold, o.Italic, o.Align) = (t.Font, t.Size, t.Bold, t.Italic, t.Align);
            applying = true;
            Shell.Palette.Set(foreground: CssColor.ToHex(CssColor.Parse(t.Color)));
            applying = false;
            Shell.RefreshOptions();
            if (Doc.ActiveLayerId != layer.Id) _ = Shell.Run("select_layer", new JsonObject { ["layer_id"] = layer.Id });
            View.Preview = new LayerPreview(layer.Id, []); // the words are hidden while they are in the box
        }
        else
        {
            style = new TextSettings
            {
                X = Math.Round(p.X), Y = Math.Round(p.Y - o.TextSize * 0.6), Size = o.TextSize, Font = o.Font, Bold = o.Bold, Italic = o.Italic, Align = o.Align, Color = Shell.Palette.Foreground,
            };
        }
        box = new TextBox
        {
            Text = layer?.Text?.Text ?? "", AcceptsReturn = true, AcceptsTab = false, Template = PlainTemplate(), Background = Brushes.Transparent, BorderThickness = default, Padding = default,
            MaxLength = 5000, UndoLimit = 200, VerticalContentAlignment = VerticalAlignment.Top,
        };
        System.Windows.Automation.AutomationProperties.SetName(box, "Text on the picture");
        System.Windows.Automation.AutomationProperties.SetAutomationId(box, "typing-box");
        TextOptions.SetTextFormattingMode(box, TextFormattingMode.Ideal);
        box.TextChanged += (_, _) => Place();
        box.PreviewKeyDown += OnKey;
        host.Children.Add(box);
        View.ViewChanged += Place;
        Place();
        box.Dispatcher.BeginInvoke(() =>
        {
            box?.Focus();
            box?.SelectAll();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    static ControlTemplate PlainTemplate()
    {
        var content = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        content.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        content.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        content.SetValue(Control.PaddingProperty, new Thickness(0));
        return new ControlTemplate(typeof(TextBox)) { VisualTree = content };
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close(keep: false);
        else if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) Finish();
        else return;
        e.Handled = true;
        View.Focus();
    }

    /// <summary>Puts the box exactly where the finished words will be.</summary>
    void Place()
    {
        if (box is null) return;
        double k = View.Zoom / View.Dpi, size = Math.Max(1, style.Size * k);
        box.FontFamily = new FontFamily(style.Font);
        box.FontSize = size;
        box.FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal;
        box.FontStyle = style.Italic ? FontStyles.Italic : FontStyles.Normal;
        var c = CssColor.Parse(style.Color);
        var brush = new SolidColorBrush(Color.FromArgb(c.Alpha, c.Red, c.Green, c.Blue));
        box.Foreground = brush;
        box.CaretBrush = brush;
        box.TextAlignment = style.Align switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left };
        double line = size * style.LineHeight;
        TextBlock.SetLineHeight(box, line);
        TextBlock.SetLineStackingStrategy(box, LineStackingStrategy.BlockLineHeight);
        var face = new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, FontStretches.Normal);
        double width = 0;
        var lines = box.Text.Split('\n');
        foreach (var l in lines)
            width = Math.Max(width, new FormattedText(l.TrimEnd('\r').Replace(' ', '\u00A0'), System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, brush, 1).Width);
        box.Width = Math.Max(40, width + size);
        box.Height = Math.Max(line, lines.Length * line) + size;
        // WPF puts the letters of a fixed-height line so that the space above and below them keeps the font's own balance.
        double baseline = box.FontFamily.Baseline / box.FontFamily.LineSpacing * line;
        double wanted = TextRenderer.Ascent(style.Font, style.Bold, style.Italic, style.Size) * k;
        var at = View.ToScreen(style.X, style.Y);
        double left = at.X / View.Dpi - (style.Align == "center" ? box.Width / 2 : style.Align == "right" ? box.Width - 2 : 2);
        Canvas.SetLeft(box, left);
        Canvas.SetTop(box, at.Y / View.Dpi + wanted - baseline);
        View.Overlay.InvalidateVisual(); // the dashed frame grows with the words
    }

    /// <summary>The bar above the picture (or the color) changed while typing.</summary>
    void ChangeStyle(Func<TextSettings, TextSettings> change)
    {
        if (box is null || applying) return;
        style = change(style);
        Place();
    }

    public void Finish() => Close(keep: true);

    /// <summary>Ends typing. A changed layer is updated in one undo step.</summary>
    public void Close(bool keep)
    {
        if (box is null) return;
        var (words, target, look) = (box.Text.Replace("\r\n", "\n").TrimEnd(), layer, style);
        View.ViewChanged -= Place;
        host.Children.Remove(box);
        (box, layer) = (null, null);
        View.Overlay.InvalidateVisual(); // the dashed frame goes away with it
        if (target is not null) View.Preview = null;
        if (!keep || Editor.Doc is null || Editor.Doc != doc) return;
        var args = new JsonObject
        {
            ["text"] = words, ["x"] = look.X, ["y"] = look.Y, ["size"] = look.Size, ["font"] = look.Font, ["color"] = look.Color, ["bold"] = look.Bold, ["italic"] = look.Italic, ["align"] = look.Align,
        };
        if (target is null)
        {
            if (words.Length > 0) _ = Shell.Run("add_text_layer", args);
            return;
        }
        if (Doc.FindLayer(target.Id) is null) return;
        args["layer_id"] = target.Id;
        if (words.Length == 0) _ = Shell.Run("delete_layer", new JsonObject { ["layer_id"] = target.Id });
        else if (target.Text != look with { Text = words }) _ = Shell.Run("edit_text_layer", args);
    }

    public override void Leave() => Finish();

    public override void DrawOverlay(DrawingContext dc)
    {
        if (box is null) return;
        double d = View.Dpi;
        Dashed(dc, Frozen(new RectangleGeometry(new Rect(Math.Round(Canvas.GetLeft(box) * d) - 3.5, Math.Round(Canvas.GetTop(box) * d) - 3.5, Math.Round(box.Width * d) + 7, Math.Round((box.Height - box.FontSize) * d) + 7))));
    }
}
