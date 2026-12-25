using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Mnemosyne.Core;

namespace Mnemosyne.App;

/// <summary>The look all dialogs share. Esc cancels and Enter presses the blue button.</summary>
public class Dialog : Window
{
    public static int OpenCount { get; private set; }

    readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    readonly DockPanel frame = new() { Margin = new Thickness(22, 2, 22, 20) };
    protected Border Body { get; } = new();

    public Dialog(Window owner, string title, double width)
    {
        Owner = owner;
        Title = title;
        var screen = SystemParameters.WorkArea;
        double size = Look.Fit(screen.Width, screen.Height, width + 40, 620);
        Width = width * size;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Ui.Brush("Panel");
        Foreground = Ui.Brush("Text");
        FontFamily = owner.FontFamily;
        FontSize = owner.FontSize;
        UseLayoutRounding = true;
        MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 40);
        Ui.Frame(this);
        const double top = 50;
        Chrome.Apply(this, top * size, resize: false);
        SourceInitialized += (_, _) => InvalidateMeasure(); // without the title bar of Windows the window is a little smaller
        DockPanel.SetDock(buttons, Dock.Bottom);
        frame.Children.Add(buttons.Margin(0, 16));
        frame.Children.Add(Body);
        var close = Chrome.CloseButton(this, "window-close");
        (close.Height, close.VerticalAlignment) = (38, VerticalAlignment.Top);
        var head = new TextBlock { Text = title, FontFamily = Ui.Font("Titles"), FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 4, 8, 0) };
        Content = Ui.Table("* Auto", $"{top} *", head.At(), close.At(0, 1), frame.At(1, 0, 2));
        if (size > 1) ((FrameworkElement)Content).LayoutTransform = new ScaleTransform(size, size);
        Motion.FadeIn(frame);
        AutomationProperties.SetAutomationId(this, "dialog");
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.OriginalSource is ComboBoxItem) return;
            e.Handled = true;
            Close();
        };
    }

    protected Button AddButton(string text, Action click, bool main = false)
    {
        var b = new Button { Content = text, MinWidth = 84, IsDefault = main, Margin = new Thickness(8, 0, 0, 0) };
        if (main) b.Style = Ui.Style("Primary");
        AutomationProperties.SetAutomationId(b, "dialog-" + text.ToLowerInvariant().Replace(' ', '-'));
        buttons.Children.Add(b.On(click));
        return b;
    }

    /// <summary>Puts something on the left of the button row.</summary>
    protected void AddLeft(FrameworkElement e)
    {
        buttons.HorizontalAlignment = HorizontalAlignment.Stretch;
        var row = new DockPanel();
        frame.Children.Remove(buttons);
        DockPanel.SetDock(e, Dock.Left);
        DockPanel.SetDock(row, Dock.Bottom);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        row.Margin = buttons.Margin;
        buttons.Margin = default;
        row.Children.Add(e);
        row.Children.Add(buttons);
        frame.Children.Insert(0, row);
    }

    public new bool? ShowDialog()
    {
        OpenCount++;
        try
        {
            return base.ShowDialog();
        }
        finally
        {
            OpenCount--;
            Owner?.Activate();
        }
    }
}

/// <summary>A question or message with one to three buttons. Answers the number of the button, or -1 for Esc.</summary>
public sealed class Ask : Dialog
{
    int answer = -1;

    Ask(Window owner, string title, string text, string? detail, string[] choices) : base(owner, title, 440)
    {
        var words = Ui.Column(Ui.Words(text, size: 14));
        if (!string.IsNullOrEmpty(detail)) words.Children.Add(Ui.Words(detail, "Help").Margin(0, 8));
        Body.Child = words;
        for (int i = 0; i < choices.Length; i++)
        {
            int n = i;
            var b = AddButton(choices[i], () =>
            {
                answer = n;
                Close();
            }, main: i == choices.Length - 1);
            if (b.IsDefault) Loaded += (_, _) => b.Focus();
        }
    }

    /// <summary>The last choice is the blue one.</summary>
    public static int Show(Window owner, string title, string text, string? detail, params string[] choices)
    {
        var d = new Ask(owner, title, text, detail, choices);
        d.ShowDialog();
        return d.answer;
    }
}

// ---------- forms ----------

/// <summary>One setting in a form.</summary>
public abstract record Field(string Id, string Label);

/// <summary>A number you type. With Slide it also gets a slider. With a Tip everything fits on one line, and the tip shows under the mouse.</summary>
public sealed record NumberField(string Id, string Label, double Min, double Max, double Value, double Step = 1, bool Slide = false, string? Tip = null) : Field(Id, Label);

public sealed record CheckField(string Id, string Label, bool Value) : Field(Id, Label);

public sealed record ChoiceField(string Id, string Label, string Value, params (string Id, string Name)[] Choices) : Field(Id, Label);

public sealed record WordsField(string Id, string Label, string Value, string Hint = "", int Lines = 1, bool Required = false) : Field(Id, Label);

/// <summary>Words that explain the form. Not a setting.</summary>
public sealed record NoteField(string Text) : Field("note", "");

/// <summary>Something special, like the curve. Get may give null for "not a setting".</summary>
public sealed record CustomField(string Id, Func<FieldList, FrameworkElement> Build, Func<JsonNode?> Get, Action? Reset = null, Action<JsonNode>? Set = null) : Field(Id, "");

/// <summary>A list of settings with their sliders and boxes. Dialogs and the Adjust panel are both made of it.</summary>
public sealed class FieldList : StackPanel
{
    readonly IReadOnlyList<Field> fields;
    readonly string prefix;
    readonly Dictionary<string, Func<JsonNode?>> get = [];
    readonly Dictionary<string, Action<JsonNode>> set = [];
    readonly List<Action> reset = [];
    bool quiet = true;

    /// <summary>After every change by the person, with the name of the setting.</summary>
    public event Action<string>? Changed;

    /// <param name="prefix">Starts the names that tests and screen readers use.</param>
    public FieldList(IReadOnlyList<Field> fields, string prefix = "field-", double gap = 12)
    {
        (this.fields, this.prefix) = (fields, prefix);
        foreach (var f in fields) Children.Add(Build(f).Margin(0, Children.Count == 0 ? 0 : gap));
        quiet = false;
    }

    public void Tell(string id)
    {
        if (!quiet) Changed?.Invoke(id);
    }

    /// <summary>Shows another value without telling anyone.</summary>
    public void Set(string id, JsonNode value)
    {
        if (!set.TryGetValue(id, out var show)) return;
        quiet = true;
        show(value);
        quiet = false;
    }

    /// <summary>What a number box says now, allowed or not. Null when it is no number.</summary>
    public double? NumberIn(string id) => get[id]()?.GetValue<double>();

    public void ResetAll()
    {
        quiet = true;
        foreach (var r in reset) r();
        quiet = false;
        Tell("");
    }

    /// <summary>All settings, or null when one of them is not allowed.</summary>
    public JsonObject? Read(Action<string>? complain = null)
    {
        var o = new JsonObject();
        foreach (var f in fields)
        {
            var v = get[f.Id]();
            if (f is NumberField n && (v is null || v.GetValue<double>() < n.Min || v.GetValue<double>() > n.Max))
            {
                complain?.Invoke($"{n.Label}: type a number from {n.Min:0.##} to {n.Max:0.##}.");
                return null;
            }
            if (f is WordsField { Required: true } w && string.IsNullOrWhiteSpace(v?.GetValue<string>()))
            {
                complain?.Invoke($"{w.Label}: please type something here.");
                return null;
            }
            if (v is not null) o[f.Id] = v;
        }
        return o;
    }

    static string Show(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    static double? Number(string text) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;

    FrameworkElement Build(Field field)
    {
        switch (field)
        {
            case NumberField f:
            {
                var box = new TextBox { Text = Show(f.Value), Width = f.Slide ? 58 : double.NaN, TextAlignment = f.Slide ? TextAlignment.Right : TextAlignment.Left }.Named(prefix + f.Id, f.Label);
                var slider = f.Slide ? new Slider { Minimum = f.Min, Maximum = f.Max, Value = f.Value, SmallChange = f.Step, LargeChange = Math.Max(f.Step, (f.Max - f.Min) / 20) }.Named((prefix == "field-" ? "slide-" : prefix + "slide-") + f.Id, f.Label) : null;
                bool busy = false;
                box.TextChanged += (_, _) =>
                {
                    if (!busy && slider is not null && Number(box.Text) is { } v)
                    {
                        busy = true;
                        slider.Value = Math.Clamp(v, f.Min, f.Max);
                        busy = false;
                    }
                    if (!busy) Tell(f.Id);
                };
                box.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key is not (Key.Up or Key.Down)) return;
                    double step = f.Step * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1);
                    box.Text = Show(Math.Clamp((Number(box.Text) ?? f.Value) + (e.Key == Key.Up ? step : -step), f.Min, f.Max));
                    box.SelectAll();
                    e.Handled = true;
                };
                box.GotKeyboardFocus += (_, _) => box.SelectAll();
                if (slider is not null)
                    slider.ValueChanged += (_, _) =>
                    {
                        if (busy) return;
                        busy = true;
                        box.Text = Show(Math.Round(slider.Value / f.Step) * f.Step);
                        busy = false;
                        Tell(f.Id);
                    };
                get[f.Id] = () => Number(box.Text) is { } v ? v : null;
                set[f.Id] = v => box.Text = Show(v.GetValue<double>());
                reset.Add(() => box.Text = Show(f.Value));
                slider?.BackOnDoubleClick(() => box.Text = Show(f.Value));
                if (slider is null) return Ui.Column(Ui.Words(f.Label).Margin(0, 0, 0, 4), box);
                slider.MouseDoubleClick += (_, _) => box.Text = Show(f.Value);
                if (f.Tip is { } tip)
                {
                    var line = Ui.Table("86 * Auto", "Auto", Ui.Words(f.Label).At(0, 0), slider.Margin(0, 0, 10).At(0, 1), box.At(0, 2));
                    line.Background = Brushes.Transparent; // so the tip also shows between the parts
                    line.ToolTip = slider.ToolTip = box.ToolTip = tip;
                    AutomationProperties.SetHelpText(box, tip);
                    return line;
                }
                return Ui.Table("* Auto", "Auto Auto", Ui.Words(f.Label).At(0, 0), box.At(0, 1), slider.Margin(0, 6).At(1, 0, 2));
            }
            case CheckField f:
            {
                var box = new CheckBox { Content = f.Label, IsChecked = f.Value }.Named(prefix + f.Id, f.Label);
                box.Click += (_, _) => Tell(f.Id);
                get[f.Id] = () => box.IsChecked == true;
                reset.Add(() => box.IsChecked = f.Value);
                return box;
            }
            case ChoiceField f:
            {
                var box = Form.Choice(f.Choices, f.Value, _ => Tell(f.Id)).Named(prefix + f.Id, f.Label);
                get[f.Id] = () => (string)box.SelectedValue;
                set[f.Id] = v => box.SelectedValue = v.GetValue<string>();
                reset.Add(() => box.SelectedValue = f.Value);
                return Ui.Column(Ui.Words(f.Label).Margin(0, 0, 0, 4), box);
            }
            case WordsField f:
            {
                var box = new TextBox { Text = f.Value, Tag = f.Hint }.Named(prefix + f.Id, f.Label);
                if (f.Lines > 1)
                {
                    box.TextWrapping = TextWrapping.Wrap;
                    box.Height = f.Lines * 18 + 12;
                    box.VerticalContentAlignment = VerticalAlignment.Top;
                    box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                }
                box.TextChanged += (_, _) => Tell(f.Id);
                get[f.Id] = () => box.Text;
                reset.Add(() => box.Text = f.Value);
                return Ui.Column(Ui.Words(f.Label).Margin(0, 0, 0, 4), box);
            }
            case NoteField f:
                get[f.Id] = () => null;
                return Ui.Words(f.Text);
            case CustomField f:
                get[f.Id] = f.Get;
                if (f.Reset is not null) reset.Add(f.Reset);
                if (f.Set is not null) set[f.Id] = f.Set;
                return f.Build(this);
            default:
                throw new InvalidOperationException("Unknown field");
        }
    }
}

/// <summary>A dialog made from a list of settings.</summary>
public sealed class Form : Dialog
{
    readonly FieldList list;
    readonly TextBlock problem = Ui.Words("", color: "Danger").Margin(0, 10);
    bool ok;

    /// <summary>Called after every change, with the name of the changed setting.</summary>
    public Action<JsonObject, string>? OnChange { get; set; }

    public Form(Window owner, string title, IReadOnlyList<Field> fields, string okLabel = "OK", double width = 360, bool canReset = false) : base(owner, title, width)
    {
        list = new FieldList(fields);
        list.Changed += id =>
        {
            problem.Visibility = Visibility.Collapsed;
            if (OnChange is { } tell && list.Read() is { } v) tell(v, id);
        };
        problem.Visibility = Visibility.Collapsed;
        Body.Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Ui.Column(list, problem), Focusable = false };
        if (canReset) AddLeft(new Button { Content = "Reset" }.Named("dialog-reset", tip: "Put every setting back").On(list.ResetAll));
        AddButton("Cancel", Close);
        AddButton(okLabel, Finish, main: true);
        Loaded += (_, _) => FirstBox(list)?.Focus();
    }

    public void Changed(string id) => list.Tell(id);
    public void SetNumber(string id, double value) => list.Set(id, value);
    public void SetChoice(string id, string value) => list.Set(id, value);

    void Complain(string text)
    {
        problem.Text = text;
        problem.Visibility = Visibility.Visible;
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);
    }

    void Finish()
    {
        if (list.Read(Complain) is null) return;
        ok = true;
        Close();
    }

    /// <summary>Shows the form. Null when it was cancelled.</summary>
    public JsonObject? Ask()
    {
        ShowDialog();
        return ok ? list.Read() : null;
    }

    static Control? FirstBox(DependencyObject parent)
    {
        foreach (var c in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (c is TextBox t)
            {
                t.SelectAll();
                return t;
            }
            if (c is ComboBox or CheckBox) return (Control)c;
            if (FirstBox(c) is { } found) return found;
        }
        return null;
    }

    public static ComboBox Choice(IEnumerable<(string Id, string Name)> choices, string value, Action<string> changed)
    {
        var box = new ComboBox { DisplayMemberPath = "Value", SelectedValuePath = "Key", ItemsSource = choices.Select(c => new KeyValuePair<string, string>(c.Id, c.Name)).ToList(), SelectedValue = value };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedValue is string v) changed(v);
        };
        return box;
    }

    /// <summary>Every font in the list is written in itself; fonts that only have symbols are written in plain letters.</summary>
    public static void ShowFonts(ComboBox box)
    {
        box.DisplayMemberPath = "";
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new Binding("Value"));
        name.SetBinding(TextBlock.FontFamilyProperty, new Binding("Key") { Converter = new FontFace() });
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        name.SetValue(FrameworkElement.MaxHeightProperty, 22.0); // some fonts have very tall lines
        box.ItemTemplate = new DataTemplate { VisualTree = name };
        TextSearch.SetTextPath(box, "Value"); // typing a letter still jumps to it
        var item = new Style(typeof(ComboBoxItem), (Style)Application.Current.FindResource(typeof(ComboBoxItem)));
        item.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding("Value"))); // what screen readers say
        box.ItemContainerStyle = item;
        // Hundreds of fonts: only the ones in sight are loaded.
        box.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        VirtualizingPanel.SetIsVirtualizing(box, true);
        VirtualizingPanel.SetVirtualizationMode(box, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(box, true);
    }

    sealed class FontFace : IValueConverter
    {
        static readonly Dictionary<string, FontFamily> known = [];

        public object Convert(object value, Type type, object parameter, System.Globalization.CultureInfo culture)
        {
            string name = (string)value;
            if (known.TryGetValue(name, out var family)) return family;
            family = new FontFamily(name);
            // A symbol font would turn its own name into little pictures.
            bool letters = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var face) && !face.Symbol && name.All(c => c == ' ' || face.CharacterToGlyphMap.ContainsKey(c));
            return known[name] = letters ? family : new FontFamily("Segoe UI");
        }

        public object ConvertBack(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }
}

// ---------- reading windows ----------

/// <summary>A window with something to read, such as the shortcut list.</summary>
public sealed class Info : Dialog
{
    public Info(Window owner, string title, FrameworkElement content, double width = 520) : base(owner, title, width)
    {
        Body.Child = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 8, 0) }.Named("info-body", title);
        var close = AddButton("Close", Close, main: true);
        Loaded += (_, _) => close.Focus();
    }

    static readonly (string Group, (string Keys, string What)[] Rows)[] shortcuts =
    [
        ("Files", [("Ctrl+N", "New image"), ("Ctrl+O", "Open"), ("Ctrl+S", "Save"), ("Ctrl+Shift+S", "Save As (choose .mnem to keep layers)"), ("Ctrl+Shift+E", "Export a copy to share")]),
        ("Edit", [("Ctrl+Z", "Undo"), ("Ctrl+Shift+Z or Ctrl+Y", "Redo"), ("Ctrl+Alt+Z", "Undo History"), ("Ctrl+X / C / V", "Cut / Copy / Paste"), ("Shift+Delete", "Remove what is selected and fill the place"), ("Delete", "Clear the selected area"), ("Alt+Backspace", "Fill with foreground color"), ("Ctrl+Backspace", "Fill with background color")]),
        ("Tools", [("V", "Move"), ("M", "Marquee"), ("L", "Lasso"), ("W", "Magic Wand"), ("C", "Crop"), ("I", "Eyedropper"), ("B", "Brush"), ("S", "Clone Stamp"), ("J", "Healing Brush"), ("O", "Retouch Brush"), ("E", "Eraser"), ("G", "Gradient"), ("K", "Paint Bucket"), ("T", "Type"), ("U", "Shape"), ("H", "Hand"), ("Z", "Zoom"), ("[ and ]", "Smaller / bigger brush"), ("Shift+click", "Straight line with a brush"), ("X", "Swap the two colors"), ("D", "Black and white colors")]),
        ("Free Transform", [("Ctrl+T", "Resize, turn or mirror the active layer, or what is selected on it"), ("Shift on a corner", "Stretch freely instead of keeping the shape"), ("Shift while turning", "Turn in steps of 15 degrees"), ("Alt", "Resize around the middle"), ("Enter or Esc", "Apply or cancel")]),
        ("Crop", [("C, then drag", "Choose the area to keep"), ("Shift", "Keep it square"), ("Arrow keys", "Move the frame by 1 pixel (Shift: 10)"), ("Enter or Esc", "Crop or cancel")]),
        ("Selections", [("Ctrl+A", "Select all"), ("Ctrl+D", "Deselect"), ("Ctrl+Shift+I", "Inverse"), ("Ctrl+Alt+R", "Grow, shrink, smooth or soften the edge"), ("Shift+F6", "Feather"), ("Ctrl+click a layer's picture", "Select what is on that layer"), ("Shift while selecting", "Add to the selection"), ("Alt while selecting", "Subtract from it")]),
        ("Layers", [("Ctrl+Shift+N", "New layer"), ("Ctrl+J", "Layer via Copy"), ("Ctrl+Shift+J", "Layer via Cut"), ("Ctrl+Alt+G", "Clip to the layer below, or release"), ("Ctrl+E", "Merge Down"), ("Shift+click a mask", "Turn the mask off or on"), ("Ctrl+] / Ctrl+[", "Bring forward / Send backward"), ("Ctrl+Shift+] / [", "Bring to front / Send to back")]),
        ("Image", [("Ctrl+Shift+A", "Light and Color"), ("Ctrl+L", "Levels"), ("Ctrl+M", "Curves"), ("Ctrl+U", "Hue/Saturation"), ("Ctrl+I", "Invert"), ("Ctrl+Shift+U", "Desaturate"), ("Ctrl+Shift+L", "Auto Tone"), ("Ctrl+Alt+I", "Image Size"), ("Ctrl+Alt+C", "Canvas Size")]),
        ("View", [("Ctrl+= / Ctrl+-", "Zoom in / out"), ("Ctrl+0", "Fit on screen"), ("Ctrl+1", "Actual pixels"), ("Space+drag", "Move around"), ("Ctrl+mouse wheel", "Zoom"), ("Ctrl+F", "Search for any command or tool"), ("F", "Only the picture, and back"), ("F11", "Full screen"), ("Ctrl+R", "Rulers. Drag from one to put a guide line on the picture"), ("Hold \\", "See how it was when you opened it")]),
        ("AI", [("Ctrl+/", "Ask the AI Assistant"), ("Ctrl+K", "AI Settings")]),
        ("Other", [("Double-click a slider", "Put it back"), ("Ctrl+,", "Preferences"), ("F1", "Getting Started"), ("Ctrl+F1", "This list")]),
    ];

    public static void Shortcuts(Window owner)
    {
        // Two columns, so most of the list fits without scrolling.
        var sides = new[] { new StackPanel(), new StackPanel() };
        foreach (var (group, rows) in shortcuts)
        {
            var side = group is "Files" or "Edit" or "Selections" or "Layers" or "AI" ? sides[0] : sides[1];
            side.Children.Add(Ui.Words(group, bold: true).Margin(0, side.Children.Count == 0 ? 0 : 12, 0, 4));
            foreach (var (keys, what) in rows)
                side.Children.Add(Ui.Table("150 *", "Auto", Ui.Words(keys, color: "Link").Margin(0, 2).At(), Ui.Words(what).Margin(8, 2).At(0, 1)));
        }
        new Info(owner, "Keyboard Shortcuts", Ui.Table("* 24 *", "Auto", sides[0].At(), sides[1].At(0, 2)), 780).ShowDialog();
    }

    public static void GettingStarted(Window owner)
    {
        (System.Windows.Media.Geometry Icon, string What, string How)[] cards =
        [
            (Icons.Picture, "Start", "Open a photo, drop one on the window, or make a new image. Pick a tool on the left; the bar at the top shows what it can do."),
            (Icons.Sliders, "Make a photo better", "Click a look in the Adjust panel, then move its sliders. The photo itself never changes, so you can go back any time."),
            (Icons.Tools["heal"], "Remove something", "Select it and press Remove on the small bar. For spots and wires, paint over them with the Healing Brush (J)."),
            (Icons.Tools["wand"], "Cut something out", "Try Image > Remove Background first. Or select it, press To new layer, and hide the layer below."),
            (Icons.Copy, "Work in layers", "Keep things apart on layers, so you can move or hide each one. Ctrl+Alt+G shows a photo only inside the words or shape below it."),
            (Icons.Folder, "Save and share", "Ctrl+S saves a project that keeps your layers. Ctrl\u2060+\u2060Shift\u2060+\u2060E makes a JPG or PNG to share, and shows how big the file gets."),
            (Icons.Refresh, "Nothing is final", "Ctrl+Z takes back any step. Edit > Undo History jumps back several at once. Hold \\ to see how the photo was."),
            (Icons.Spark, "Ask the AI", "Say what you want: \"make the photo warmer\" or \"draw a cabin in the snow\". Set it up in AI > AI Settings, with Claude or a free model on this computer."),
        ];
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-5, 0, -5, 0) };
        foreach (var (icon, what, how) in cards)
            grid.Children.Add(new Border
            {
                Background = Ui.Brush("Raised"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(13, 11, 13, 13), Margin = new Thickness(5),
                Child = Ui.Table("34 *", "Auto", new Border { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Child = Icons.Paint(icon, icon == Icons.Spark ? "Ember" : "Link", 20) }.At(),
                    Ui.Column(Ui.Words(what, bold: true), new TextBlock { Text = how, TextWrapping = TextWrapping.Wrap, LineHeight = 18, Foreground = Ui.Brush("Dim") }.Margin(0, 3)).At(0, 1)),
            });
        var page = Ui.Column(grid, Ui.Words("Can't find something? Ctrl+F searches everything. F1 brings this back, and Ctrl+F1 lists all keys.", "Help").Margin(0, 10));
        new Info(owner, "Getting Started", page, 720).ShowDialog();
    }

    /// <summary>The list of steps. Clicking one goes back (or forward) to it.</summary>
    public static void UndoHistory(Window owner, Editor editor)
    {
        var list = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var page = Ui.Column(Ui.Words("Click a step to go back (or forward) to it.", "Help").Margin(0, 0, 0, 8), list);
        var window = new Info(owner, "Undo History", page, 400);
        window.Loaded += (_, _) => Fill();
        window.ShowDialog();

        void Fill()
        {
            list.Children.Clear();
            var (done, undone) = (editor.History.Done, editor.History.Undone);
            Add("Start (nothing done yet)", 0);
            for (int i = 0; i < done.Count; i++) Add(done[i], i + 1);
            for (int i = 0; i < undone.Count; i++) Add(undone[i], done.Count + i + 1);

            void Add(string label, int count)
            {
                bool current = count == done.Count;
                var b = new Button { Style = Ui.Style("RowBtn"), Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis }, HorizontalContentAlignment = HorizontalAlignment.Left }
                    .Named("step-" + count, label + (current ? " (you are here)" : ""));
                if (current) b.Background = Ui.Brush("Chosen");
                if (count > done.Count) b.Foreground = Ui.Brush("Off");
                list.Children.Add(b.On(() =>
                {
                    editor.GoToStep(count);
                    Fill();
                }));
                if (current) b.Dispatcher.BeginInvoke(() =>
                {
                    b.Focus();
                    b.BringIntoView(new Rect(0, -8, b.ActualWidth, b.ActualHeight + 16)); // with its ring, and a bit of the steps around it
                }, System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }
    }
}
