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
    readonly DockPanel frame = new() { Margin = new Thickness(18, 14, 18, 16) };
    protected Border Body { get; } = new();

    public Dialog(Window owner, string title, double width)
    {
        Owner = owner;
        Title = title;
        Width = width;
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
        Ui.DarkTitleBar(this);
        DockPanel.SetDock(buttons, Dock.Bottom);
        frame.Children.Add(buttons.Margin(0, 16));
        frame.Children.Add(Body);
        Content = frame;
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
public sealed record CustomField(string Id, Func<Form, FrameworkElement> Build, Func<JsonNode?> Get, Action? Reset = null) : Field(Id, "");

/// <summary>A dialog made from a list of settings.</summary>
public sealed class Form : Dialog
{
    readonly IReadOnlyList<Field> fields;
    readonly Dictionary<string, Func<JsonNode?>> get = [];
    readonly Dictionary<string, Action<double>> setNumber = [];
    readonly Dictionary<string, Action<string>> setChoice = [];
    readonly List<Action> reset = [];
    readonly TextBlock problem = Ui.Words("", color: "Danger").Margin(0, 10);
    bool quiet = true;
    bool ok;

    /// <summary>Called after every change, with the name of the changed setting.</summary>
    public Action<JsonObject, string>? OnChange { get; set; }

    public Form(Window owner, string title, IReadOnlyList<Field> fields, string okLabel = "OK", double width = 360, bool canReset = false) : base(owner, title, width)
    {
        this.fields = fields;
        var list = new StackPanel();
        foreach (var f in fields) list.Children.Add(Build(f).Margin(0, list.Children.Count == 0 ? 0 : 12));
        problem.Visibility = Visibility.Collapsed;
        list.Children.Add(problem);
        Body.Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Focusable = false };
        if (canReset) AddLeft(new Button { Content = "Reset" }.Named("dialog-reset", tip: "Put every setting back").On(ResetAll));
        AddButton("Cancel", Close);
        AddButton(okLabel, Finish, main: true);
        quiet = false;
        Loaded += (_, _) => FirstBox(list)?.Focus();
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

    public void Changed(string id)
    {
        if (quiet) return;
        problem.Visibility = Visibility.Collapsed;
        if (OnChange is { } tell && Read() is { } v) tell(v, id);
    }

    public void SetNumber(string id, double value)
    {
        quiet = true;
        setNumber[id](value);
        quiet = false;
    }

    public void SetChoice(string id, string value)
    {
        quiet = true;
        setChoice[id](value);
        quiet = false;
    }

    void ResetAll()
    {
        quiet = true;
        foreach (var r in reset) r();
        quiet = false;
        Changed("");
    }

    JsonObject? Read(bool complain = false)
    {
        var o = new JsonObject();
        foreach (var f in fields)
        {
            var v = get[f.Id]();
            if (f is NumberField n && (v is null || v.GetValue<double>() < n.Min || v.GetValue<double>() > n.Max))
            {
                if (complain) Complain($"{n.Label}: type a number from {n.Min:0.##} to {n.Max:0.##}.");
                return null;
            }
            if (f is WordsField { Required: true } w && string.IsNullOrWhiteSpace(v?.GetValue<string>()))
            {
                if (complain) Complain($"{w.Label}: please type something here.");
                return null;
            }
            if (v is not null) o[f.Id] = v;
        }
        return o;
    }

    void Complain(string text)
    {
        problem.Text = text;
        problem.Visibility = Visibility.Visible;
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);
    }

    void Finish()
    {
        if (Read(complain: true) is null) return;
        ok = true;
        Close();
    }

    /// <summary>Shows the form. Null when it was cancelled.</summary>
    public JsonObject? Ask()
    {
        ShowDialog();
        return ok ? Read() : null;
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
                var box = new TextBox { Text = Show(f.Value), Width = f.Slide ? 58 : double.NaN, TextAlignment = f.Slide ? TextAlignment.Right : TextAlignment.Left }.Named("field-" + f.Id, f.Label);
                var slider = f.Slide ? new Slider { Minimum = f.Min, Maximum = f.Max, Value = f.Value, SmallChange = f.Step, LargeChange = Math.Max(f.Step, (f.Max - f.Min) / 20) }.Named("slide-" + f.Id, f.Label) : null;
                bool busy = false;
                box.TextChanged += (_, _) =>
                {
                    if (!busy && slider is not null && Number(box.Text) is { } v)
                    {
                        busy = true;
                        slider.Value = Math.Clamp(v, f.Min, f.Max);
                        busy = false;
                    }
                    if (!busy) Changed(f.Id);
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
                        Changed(f.Id);
                    };
                get[f.Id] = () => Number(box.Text) is { } v ? v : null;
                setNumber[f.Id] = v => box.Text = Show(v);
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
                var box = new CheckBox { Content = f.Label, IsChecked = f.Value }.Named("field-" + f.Id, f.Label);
                box.Click += (_, _) => Changed(f.Id);
                get[f.Id] = () => box.IsChecked == true;
                reset.Add(() => box.IsChecked = f.Value);
                return box;
            }
            case ChoiceField f:
            {
                var box = Choice(f.Choices, f.Value, _ => Changed(f.Id)).Named("field-" + f.Id, f.Label);
                get[f.Id] = () => (string)box.SelectedValue;
                setChoice[f.Id] = v => box.SelectedValue = v;
                reset.Add(() => box.SelectedValue = f.Value);
                return Ui.Column(Ui.Words(f.Label).Margin(0, 0, 0, 4), box);
            }
            case WordsField f:
            {
                var box = new TextBox { Text = f.Value, Tag = f.Hint }.Named("field-" + f.Id, f.Label);
                if (f.Lines > 1)
                {
                    box.TextWrapping = TextWrapping.Wrap;
                    box.Height = f.Lines * 18 + 12;
                    box.VerticalContentAlignment = VerticalAlignment.Top;
                    box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                }
                box.TextChanged += (_, _) => Changed(f.Id);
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
                return f.Build(this);
            default:
                throw new InvalidOperationException("Unknown field");
        }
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
        ("Files", [("Ctrl+N", "New image"), ("Ctrl+O", "Open"), ("Ctrl+S", "Save"), ("Ctrl+Shift+S", "Save As (choose .mnem to keep layers)")]),
        ("Edit", [("Ctrl+Z", "Undo"), ("Ctrl+Shift+Z or Ctrl+Y", "Redo"), ("Ctrl+Alt+Z", "Undo History"), ("Ctrl+X / C / V", "Cut / Copy / Paste"), ("Delete", "Clear the selected area"), ("Alt+Backspace", "Fill with foreground color"), ("Ctrl+Backspace", "Fill with background color")]),
        ("Tools", [("V", "Move"), ("M", "Marquee"), ("L", "Lasso"), ("W", "Magic Wand"), ("C", "Crop"), ("I", "Eyedropper"), ("B", "Brush"), ("S", "Clone Stamp"), ("J", "Healing Brush"), ("E", "Eraser"), ("G", "Gradient"), ("K", "Paint Bucket"), ("T", "Type"), ("U", "Shape"), ("H", "Hand"), ("Z", "Zoom"), ("[ and ]", "Smaller / bigger brush"), ("Shift+click", "Straight line with a brush"), ("X", "Swap the two colors"), ("D", "Black and white colors")]),
        ("Free Transform", [("Ctrl+T", "Resize, turn or mirror the active layer, or what is selected on it"), ("Shift on a corner", "Stretch freely instead of keeping the shape"), ("Shift while turning", "Turn in steps of 15 degrees"), ("Alt", "Resize around the middle"), ("Enter or Esc", "Apply or cancel")]),
        ("Crop", [("C, then drag", "Choose the area to keep"), ("Shift", "Keep it square"), ("Arrow keys", "Move the frame by 1 pixel (Shift: 10)"), ("Enter or Esc", "Crop or cancel")]),
        ("Selections", [("Ctrl+A", "Select all"), ("Ctrl+D", "Deselect"), ("Ctrl+Shift+I", "Inverse"), ("Shift+F6", "Feather"), ("Shift while selecting", "Add to the selection"), ("Alt while selecting", "Subtract from it")]),
        ("Layers", [("Ctrl+Shift+N", "New layer"), ("Ctrl+J", "Layer via Copy"), ("Ctrl+Shift+J", "Layer via Cut"), ("Ctrl+E", "Merge Down"), ("Shift+click a mask", "Turn the mask off or on"), ("Ctrl+] / Ctrl+[", "Bring forward / Send backward"), ("Ctrl+Shift+] / [", "Bring to front / Send to back")]),
        ("Image", [("Ctrl+Shift+A", "Light and Color"), ("Ctrl+L", "Levels"), ("Ctrl+M", "Curves"), ("Ctrl+U", "Hue/Saturation"), ("Ctrl+I", "Invert"), ("Ctrl+Shift+U", "Desaturate"), ("Ctrl+Shift+L", "Auto Tone"), ("Ctrl+Alt+I", "Image Size"), ("Ctrl+Alt+C", "Canvas Size")]),
        ("View", [("Ctrl+= / Ctrl+-", "Zoom in / out"), ("Ctrl+0", "Fit on screen"), ("Ctrl+1", "Actual pixels"), ("Space+drag", "Move around"), ("Ctrl+mouse wheel", "Zoom"), ("F11", "Full screen")]),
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
        var page = new StackPanel();
        (string, string)[] steps =
        [
            ("Start", "File > New, or open a photo (or drag one onto the window)."),
            ("Pick a tool", "on the left. The bar at the top shows its settings and a tip."),
            ("Layers", "(right) keep things separate. Make a new one before trying something, so it's easy to undo or hide."),
            ("Hide parts", "of a layer with its mask (the button with the dot). Paint with black to hide and with white to bring back."),
            ("Improve a photo", "with Image > Light and Color, cut it to size with the Crop tool (C), and paint over spots with the Healing Brush (J)."),
            ("Select", "an area (Marquee, Lasso or Magic Wand) to change only that part."),
            ("Undo", "anything with Ctrl+Z, or jump back several steps with Edit > Undo History."),
            ("Save", "with Ctrl+S. Choose \"Mnemosyne project (.mnem)\" to keep layers and editable text; PNG or JPG for sharing."),
        ];
        int n = 1;
        foreach (var (what, rest) in steps) page.Children.Add(Row($"{n++}.", what, rest));
        page.Children.Add(Ui.Words("Ask the AI", size: 14, bold: true).Margin(0, 10, 0, 6));
        page.Children.Add(Row("•", "Type", "in the AI Assistant box, e.g. \"draw a cozy cabin in the snow\", \"make the photo warmer\" or \"remove the background\"."));
        page.Children.Add(Row("•", "Set it up", "in AI > AI Settings: a Claude API key, a free local model (Ollama or LM Studio), or let the Claude desktop app drive Mnemosyne."));
        page.Children.Add(Row("•", "Undo", "works on the AI too: everything it does for one request is one Ctrl+Z, and its drawings go on their own layer."));
        page.Children.Add(Ui.Words("Press F1 any time to see this again, or Ctrl+F1 for all keyboard shortcuts.", "Help").Margin(0, 10));
        new Info(owner, "Getting Started", page, 540).ShowDialog();

        static FrameworkElement Row(string mark, string what, string rest)
        {
            var words = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
            words.Inlines.Add(new Bold(new Run(what)));
            words.Inlines.Add(" " + rest);
            return Ui.Table("20 *", "Auto", new TextBlock { Text = mark, LineHeight = 18, Foreground = Ui.Brush("Dim") }.At(), words.At(0, 1)).Margin(0, 0, 0, 6);
        }
    }

    /// <summary>The list of steps. Clicking one goes back (or forward) to it.</summary>
    public static void UndoHistory(Window owner, Editor editor)
    {
        var list = new StackPanel();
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
                    b.BringIntoView();
                    b.Focus();
                }, System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }
    }
}
