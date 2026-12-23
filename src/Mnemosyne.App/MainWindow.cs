using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mnemosyne.Core;
using Mnemosyne.Core.Services;

namespace Mnemosyne.App;

/// <summary>
/// The main window. This part builds the layout and joins the pieces together;
/// see MainWindow.Files.cs for opening and saving and MainWindow.Menu.cs for the menus and keys.
/// </summary>
public sealed partial class MainWindow : Window, IShell
{
    public static readonly string Version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    readonly SettingsStore store;
    readonly HttpClient http = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10), PooledConnectionLifetime = TimeSpan.FromMinutes(10) }) { Timeout = TimeSpan.FromMinutes(10) }; // the longest any answer may take
    readonly LocalClient local;
    readonly StableDiffusion pictures;
    readonly Assistant assistant;
    readonly ConnectorServer connector;
    readonly Tool[] tools;
    readonly TypeTool typeTool;
    readonly TransformTool transform;
    string beforeTransform = "move"; // the tool to go back to
    readonly Dictionary<string, RadioButton> toolButtons = [];

    readonly Grid workspace = new() { ClipToBounds = true, AllowDrop = true, Background = Brushes.Transparent };
    readonly TextBlock toolName = Ui.Words("", bold: true).Margin(14, 0, 14);
    readonly StackPanel optionRow = new() { Orientation = Orientation.Horizontal };
    readonly TextBlock hint = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 14, 0) };
    readonly TextBlock message = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel zoomButtons;
    readonly TextBlock cursorText = Status2("status-cursor"), sizeText = Status2("status-size"), zoomText = Status2("status-zoom");
    readonly Border busyNote;
    readonly TextBlock busyText = Ui.Words("");
    readonly DispatcherTimer busyTimer;
    readonly Grid side = new() { Background = null };
    readonly ColumnDefinition sideColumn;
    readonly Border colorBox, layersBox, aiBox;
    readonly ColorPanel colorPanel;
    readonly LayersPanel layersPanel;
    readonly AiPanel aiPanel;
    bool? wide;

    public Editor Editor { get; } = new();
    public CanvasView View { get; }
    public Palette Palette { get; } = new();
    public ToolSettings Settings { get; } = new();

    static TextBlock Status2(string id) => new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) }.Named(id);

    public MainWindow(SettingsStore store)
    {
        this.store = store;
        recovery = new Recovery(store.Folder);
        Title = $"Mnemosyne {Version}";
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/mnemosyne.ico"));
        (MinWidth, MinHeight) = (900, 600);
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        Background = Ui.Brush("App");
        Foreground = Ui.Brush("Text");
        UseLayoutRounding = true;
        AutomationProperties.SetAutomationId(this, "main");
        Ui.DarkTitleBar(this);
        PlaceWindow();

        View = new CanvasView(Editor);
        AutomationProperties.SetName(View, "Picture");
        AutomationProperties.SetAutomationId(View, "canvas");
        local = new LocalClient(http);
        pictures = new StableDiffusion(http, () => store.Current.ImageGenUrl);
        Editor.PictureMaker = pictures;
        assistant = new Assistant(Editor, new ClaudeClient(http, store.GetApiKey), local);
        var calls = new ConnectorCalls(Editor, assistant) { DialogOpen = () => Dialog.OpenCount > 0 || typeTool!.Editing || transform!.Active, Status = t => Status(t) };
        connector = new ConnectorServer(store.Folder, (tool, args) => Dispatcher.InvokeAsync(() => calls.Call(tool, args)).Task.Unwrap());

        var typing = new Canvas { ClipToBounds = true };
        typeTool = new TypeTool(this, typing, OutlineAndShadow);
        tools =
        [
            new MoveTool(this, () => Do("edit.transform")), new MarqueeTool(this), new LassoTool(this), new WandTool(this), new CropTool(this), new EyedropperTool(this),
            new BrushTool(this, StrokeKind.Paint), new BrushTool(this, StrokeKind.Clone), new HealTool(this), new BrushTool(this, StrokeKind.Erase), new GradientTool(this), new BucketTool(this),
            typeTool, new ShapeTool(this), new HandTool(this), new ZoomTool(this),
        ];
        transform = new TransformTool(this, () =>
        {
            if (View.Tool == transform) SelectTool(beforeTransform);
        });
        actions = MakeActions();

        // ---------- layout ----------
        busyNote = new Border
        {
            Background = Ui.Brush("Panel"), BorderBrush = Ui.Brush("InputLine"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 9, 14, 10), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 0, 0), Visibility = Visibility.Collapsed, MinWidth = 180,
            Child = Ui.Column(busyText, new ProgressBar { IsIndeterminate = true, Height = 3, Margin = new Thickness(0, 7, 0, 0), Foreground = Ui.Brush("Accent"), Background = Ui.Brush("Line"), BorderThickness = default }),
        }.Named("busy-note");
        welcome = MakeWelcome();
        foreach (var e in new UIElement[] { View, View.Overlay, typing, welcome, busyNote }) workspace.Children.Add(e);
        workspace.Drop += OnDrop;
        workspace.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };

        var optionBar = Ui.Table("Auto Auto *", "*", toolName.Named("options-tool").At(), optionRow.At(0, 1), hint.Named("options-hint").At(0, 2));
        optionBar.Background = Ui.Brush("Bar");
        hint.Foreground = Ui.Brush("Dim");
        optionRow.Named("options-controls");

        var toolBar = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
        foreach (var t in tools)
        {
            var b = new RadioButton { Style = Ui.Style("ToolBtn"), GroupName = "tools", Content = Icons.Draw(Icons.Tools[t.Id], 19), ToolTip = $"{t.Name} ({t.Key})" }.Named("tool-" + t.Id, t.Name);
            b.Checked += (_, _) => SelectTool(t.Id);
            toolButtons[t.Id] = b;
            toolBar.Children.Add(b);
        }

        colorPanel = new ColorPanel(this, Palette);
        layersPanel = new LayersPanel(this, Do);
        aiPanel = new AiPanel(this, store, assistant, () => Do("ai.settings"));
        RightClick(layersPanel.Rows, "edit.transform", "layer.effects", "layer.rename", "layer.duplicate", "layer.delete", "-", "mask.add=Add _Mask", "mask.onOff", "mask.delete=Delete Mas_k", "-", "layer.top", "layer.up", "layer.down", "layer.bottom", "-", "layer.mergeDown", "layer.flatten");
        RightClick(View, "edit.undo", "-", "edit.cut", "edit.copy", "edit.paste", "edit.transform", "-", "select.all=Select _All", "select.none", "select.inverse=_Invert Selection", "select.crop", "layer.viaCopy", "-", "view.fit", "view.actual");
        (colorBox, layersBox, aiBox) = (Box(colorPanel), Box(layersPanel), Box(aiPanel));

        sideColumn = new ColumnDefinition { Width = new GridLength(store.Current.PanelWidth), MinWidth = 260 };
        var splitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, Focusable = false, Cursor = Cursors.SizeWE, ToolTip = "Drag to make the panels wider or narrower" };
        ToolTipService.SetInitialShowDelay(splitter, 900);
        splitter.DragCompleted += (_, _) => store.Update(s => s with { PanelWidth = wide == true ? sideColumn.ActualWidth / 2 : sideColumn.ActualWidth });
        var middle = new Grid();
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        middle.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 300 });
        middle.ColumnDefinitions.Add(sideColumn);
        middle.Children.Add(new Border { Background = Ui.Brush("Bar"), Child = new ScrollViewer { Content = toolBar, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false } }.Named("toolbar", "Tools"));
        middle.Children.Add(workspace.At(0, 1));
        middle.Children.Add(side.At(0, 2));
        middle.Children.Add(splitter.At(0, 2));

        zoomText.Margin = new Thickness(0);
        zoomButtons = Ui.Line(
            Ui.IconButton("zoom-out", "Zoom out", "Zoom out (Ctrl+-)", Icons.Minus, () => Do("view.zoomOut"), 11),
            new Button { Style = Ui.Style("IconBtn"), Width = 52, Content = zoomText }.Named("zoom-actual", "Actual pixels", "How big you see the picture. Click for its actual size (Ctrl+1).").On(() => Do("view.actual")),
            Ui.IconButton("zoom-in", "Zoom in", "Zoom in (Ctrl+=)", Icons.Plus, () => Do("view.zoomIn"), 11),
            Ui.IconButton("zoom-fit", "Fit on screen", "Show the whole picture (Ctrl+0)", Icons.Fit, () => Do("view.fit"), 12));
        foreach (Button b in zoomButtons.Children) (b.Height, b.Focusable) = (21, false);
        var status = Ui.Table("* Auto", "*", message.Margin(12).Named("status").At(), Ui.Line(cursorText, sizeText, zoomButtons).Margin(0, 0, 8).At(0, 1));
        status.Background = Ui.Brush("Bar");
        AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
        foreach (var t in new[] { cursorText, sizeText, zoomText }) t.Foreground = Ui.Brush("Dim");

        static Border Edge(UIElement child, double top, double bottom) => new() { Child = child, BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(0, top, 0, bottom) };
        menu = MakeMenu();
        var root = Ui.Table("*", "Auto 38 * 25", Edge(new Border { Background = Ui.Brush("Bar"), Child = menu }, 0, 1).At(0), Edge(optionBar, 0, 1).At(1), middle.At(2), Edge(status, 1, 0).At(3));
        Content = root;

        // ---------- joining it all together ----------
        busyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        busyTimer.Tick += (_, _) => ShowBusy();
        Editor.WordsBecamePixels += layer => Dispatcher.BeginInvoke(() => Status($"The words on \"{layer.Name}\" are now part of the picture. To edit them again, undo this (Ctrl+Z)."), System.Windows.Threading.DispatcherPriority.Background);
        Editor.BusyChanged += () => Dispatcher.BeginInvoke(() =>
        {
            TellProgress();
            if (Editor.Busy) busyTimer.Start();
            else HideBusy();
            CloseIfAsked();
        });
        Editor.Changed += OnEditorChanged;
        View.ViewChanged += ShowZoom;
        View.CursorMoved += (x, y, inside) => cursorText.Text = inside ? $"X {x}, Y {y}" : "";
        SizeChanged += (_, _) => ArrangePanels();
        PreviewKeyDown += OnKeyDown;
        PreviewKeyUp += OnKeyUp;
        PreviewMouseDown += (_, _) => altUsed |= Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        PreviewMouseWheel += (_, _) => altUsed |= Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        Deactivated += (_, _) => View.SpaceHeld = false;
        AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(ReturnFocus), true);
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            assistant.Stop();
            connector.Dispose();
        };
        autosave = new DispatcherTimer(DispatcherPriority.Background);
        autosave.Tick += async (_, _) => await Autosave();
        ApplyPreferences();
        ArrangePanels();
        toolButtons["move"].IsChecked = true;
        UpdateDocumentState();
        Status("Ready");
        Loaded += (_, _) =>
        {
            View.Focus();
            recovery.SetAside();
            OfferRecovery();
            if (store.Problem is { } p) Status(p, problem: true);
            if (store.Current.ConnectorEnabled) SetConnector(true, save: false);
        };
    }

    static Border Box(UIElement child) => new() { Background = Ui.Brush("Panel"), Child = child };

    // ---------- layout ----------

    /// <summary>Opens where it was last time, unless that screen is gone.</summary>
    void PlaceWindow()
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        (Width, Height) = (Math.Min(1400, SystemParameters.WorkArea.Width), Math.Min(900, SystemParameters.WorkArea.Height));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (store.Current.WindowBounds is not { } b) return;
        var seen = Rect.Intersect(screen, new Rect(b.X, b.Y, b.Width, 40)); // the title bar must be reachable
        if (!seen.IsEmpty && seen.Width >= 100 && seen.Height >= 20)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            (Left, Top, Width, Height) = (b.X, b.Y, b.Width, b.Height);
        }
        if (b.Maximized) WindowState = WindowState.Maximized;
    }

    /// <summary>On a very wide screen the AI Assistant gets a column of its own, so all panels are tall.</summary>
    void ArrangePanels()
    {
        bool now = ActualWidth >= 2000;
        if (now == wide) return;
        wide = now;
        side.Children.Clear();
        side.RowDefinitions.Clear();
        side.ColumnDefinitions.Clear();
        double one = store.Current.PanelWidth;
        foreach (var b in new[] { colorBox, layersBox, aiBox }) b.Margin = new Thickness(1, 0, 0, 1);
        side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
        if (now)
        {
            side.ColumnDefinitions.Add(new ColumnDefinition());
            side.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetRowSpan(aiBox, 2);
            aiBox.At(0, 1);
            sideColumn.Width = new GridLength(one * 2);
            (sideColumn.MinWidth, sideColumn.MaxWidth) = (520, 1200);
        }
        else
        {
            double layers = Math.Clamp(store.Current.LayersShare, 0.15, 0.85);
            side.RowDefinitions[1].Height = new GridLength(layers, GridUnitType.Star);
            side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1 - layers, GridUnitType.Star), MinHeight = 200 });
            Grid.SetRowSpan(aiBox, 1);
            aiBox.At(2);
            sideColumn.Width = new GridLength(one);
            (sideColumn.MinWidth, sideColumn.MaxWidth) = (260, 600);
        }
        side.Background = Ui.Brush("Line"); // shows as thin lines between the panels
        side.Children.Add(colorBox.At());
        side.Children.Add(layersBox.At(1));
        side.Children.Add(aiBox);
        if (now) return;
        var divider = new GridSplitter { Height = 6, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndCurrent, Background = Brushes.Transparent, Focusable = false, Cursor = Cursors.SizeNS, ToolTip = "Drag to give the layers or the assistant more room" }.Named("panel-divider", "Divider between Layers and AI Assistant");
        ToolTipService.SetInitialShowDelay(divider, 900);
        divider.DragCompleted += (_, _) => store.Update(s => s with { LayersShare = Math.Round(layersBox.ActualHeight / (layersBox.ActualHeight + aiBox.ActualHeight), 3) });
        side.Children.Add(divider.At(2));
    }

    // ---------- tools and their options ----------

    Tool ActiveTool => View.Tool!;

    void SelectTool(string id)
    {
        var tool = tools.First(t => t.Id == id);
        toolButtons[id].IsChecked = true;
        if (View.Tool == tool) return;
        View.SetTool(tool);
        RefreshOptions();
    }

    public void RefreshOptions()
    {
        var tool = ActiveTool;
        toolName.Text = tool.Name;
        ShowHint();
        optionRow.Children.Clear();
        optionUpdates.Clear();
        foreach (var o in tool.Options) optionRow.Children.Add(MakeOption(o));
    }

    readonly List<Action> optionUpdates = [];

    public void UpdateOptions()
    {
        foreach (var show in optionUpdates) show();
    }

    /// <summary>Free Transform (Ctrl+T).</summary>
    void StartTransform()
    {
        if (transform.Active || !transform.Begin()) return;
        beforeTransform = ActiveTool.Id;
        toolButtons[beforeTransform].IsChecked = false; // so that a click on the same tool counts
        View.SetTool(transform);
        RefreshOptions();
        View.Focus();
    }

    /// <summary>Finishes words being typed and Free Transform, because something else is about to happen.</summary>
    void FinishWork()
    {
        typeTool.Finish();
        if (!transform.Active) return;
        transform.Finish();
        if (View.Tool == transform) SelectTool(beforeTransform);
    }

    FrameworkElement MakeOption(Option option)
    {
        string id = "option-" + option.Label.ToLowerInvariant().Replace(' ', '-').Replace("(", "").Replace(")", "");
        switch (option)
        {
            case SliderOption o:
            {
                // A curved slider gives small values more room, which suits brush sizes.
                double To(double v) => o.Curved ? Math.Sqrt((v - o.Min) / (o.Max - o.Min)) : v;
                double From(double p) => Math.Round((o.Curved ? o.Min + (o.Max - o.Min) * p * p : p) / o.Step) * o.Step;
                var slider = new Slider { Minimum = To(o.Min), Maximum = To(o.Max), Width = 84 }.Named(id + "-slider", o.Label);
                (slider.SmallChange, slider.LargeChange) = o.Curved ? (0.01, 0.08) : (o.Step, (o.Max - o.Min) / 10);
                var box = new TextBox { Width = 54, Padding = new Thickness(3, 2, 4, 2), TextAlignment = TextAlignment.Right }.Named(id, o.Label);
                bool busy = false;
                void Show()
                {
                    busy = true;
                    slider.Value = To(o.Get());
                    box.Text = o.Format(o.Get());
                    busy = false;
                }
                slider.ValueChanged += (_, _) =>
                {
                    if (busy) return;
                    o.Set(Math.Clamp(From(slider.Value), o.Min, o.Max));
                    box.Text = o.Format(o.Get());
                    View.Overlay.InvalidateVisual();
                };
                if (o.Home is { } home)
                    slider.BackOnDoubleClick(() =>
                    {
                        o.Set(home);
                        Show();
                        View.Overlay.InvalidateVisual();
                    });
                void Typed()
                {
                    string t = new([.. box.Text.Where(c => char.IsAsciiDigit(c) || c is '.' or ',' || (c == '-' && o.Min < 0))]);
                    if (double.TryParse(t.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture, out double v))
                        o.Set(Math.Clamp(o.Format(1).EndsWith('%') ? v / 100 : v, o.Min, o.Max));
                    Show();
                }
                box.LostKeyboardFocus += (_, _) => Typed();
                box.GotKeyboardFocus += (_, _) => box.SelectAll();
                box.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key is not (Key.Enter or Key.Escape)) return;
                    if (e.Key == Key.Escape) Show();
                    View.Focus();
                    e.Handled = true;
                };
                Show();
                optionUpdates.Add(Show);
                return Ui.Line(Ui.Words(o.Label).Margin(0, 0, 6), slider, box.Margin(6)).Margin(0, 0, 14);
            }
            case CheckOption o:
            {
                var box = new CheckBox { Content = o.Label, IsChecked = o.Get(), Margin = new Thickness(0, 0, 14, 0) }.Named(id, o.Label);
                box.Click += (_, _) => o.Set(box.IsChecked == true);
                return box;
            }
            case ChoiceOption o:
            {
                var box = Form.Choice(o.Choices, o.Get(), v =>
                {
                    if (v != o.Get()) o.Set(v);
                }).Named(id, o.Label);
                box.VerticalAlignment = VerticalAlignment.Center;
                if (o.Width > 0) box.Width = o.Width;
                if (o.Fonts) Form.ShowFonts(box);
                return Ui.Line(Ui.Words(o.Label).Margin(0, 0, 6), box).Margin(0, 0, 14);
            }
            case ButtonOption o:
            {
                var b = new Button { Content = o.Label, ToolTip = o.Tip, Padding = new Thickness(12, 2, 12, 3), MinHeight = 24, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }.Named(id).On(o.Click);
                if (o.Primary) b.Style = Ui.Style("Primary");
                return b;
            }
            default: throw new InvalidOperationException("Unknown option");
        }
    }

    /// <summary>After clicking a button or slider with the mouse, the keyboard goes back to the picture, so tool keys and Space keep working.</summary>
    void ReturnFocus(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject from || Dialog.OpenCount > 0) return;
        if (Keyboard.FocusedElement is ButtonBase or Slider or ListBoxItem or ListBox) Dispatcher.BeginInvoke(() =>
        {
            if (Keyboard.FocusedElement is ButtonBase or Slider or ListBoxItem or ListBox && IsActive) View.Focus();
        }, DispatcherPriority.Background);
    }

    // ---------- messages ----------

    public void Status(string text, bool problem = false)
    {
        message.Text = text;
        message.ToolTip = text.Length > 60 ? text : null;
        message.Foreground = Ui.Brush(problem ? "Danger" : "Text");
    }

    /// <summary>For screen readers (and the tests): whether something is running, and the last step that was finished.</summary>
    void TellProgress() => AutomationProperties.SetItemStatus(message, Editor.Busy ? $"Working on {Editor.BusyLabel}" : $"Ready. Last step: {Editor.History.UndoLabel ?? "none"}");

    void ShowBusy()
    {
        busyTimer.Stop();
        if (Editor.Busy) ShowBusy(Editor.BusyLabel + "...");
        else if (fileWork is not null) ShowBusy(fileWork);
    }

    void ShowBusy(string text)
    {
        busyText.Text = text;
        busyNote.Visibility = Visibility.Visible;
        workspace.Cursor = Cursors.Wait;
    }

    void HideBusy()
    {
        busyTimer.Stop();
        if (fileWork is not null || Editor.Busy) return;
        busyNote.Visibility = Visibility.Collapsed;
        workspace.Cursor = null;
    }

    public bool Ready()
    {
        if (transform.Active && !Editor.Busy && fileWork is null) FinishWork();
        if (Editor.Doc is null) Status("Open or create an image first.");
        else if (Editor.Busy) Status($"Still working on {Editor.BusyLabel}. One moment.");
        else if (fileWork is not null) Status("One moment, still working on the file.");
        else return true;
        return false;
    }

    public async Task<JsonObject?> Run(string command, JsonObject? args = null)
    {
        if (!Ready()) return null;
        try
        {
            string said = message.Text;
            long steps = Editor.History.Added;
            var result = await Editor.ExecuteAsync(command, args);
            // An old message would look as if nothing happened.
            if (message.Text == said && Editor.History.Added != steps) Status($"Done: {Editor.History.UndoLabel}");
            return result;
        }
        catch (CommandException e)
        {
            Status($"Can't do that: {e.Message.TrimEnd('.')}.", problem: true);
        }
        catch (AiException e)
        {
            Status(e.Message, problem: true); // these say themselves what to do
        }
        catch (OutOfMemoryException)
        {
            Status("There isn't enough free memory for that. Close other programs, or make the image smaller, and try again.", problem: true);
        }
        return null;
    }

    /// <summary>Something unexpected went wrong. The program keeps running, and the details go into a file.</summary>
    public void Trouble(Exception e)
    {
        try
        {
            string file = Path.Combine(store.Folder, "error.log");
            if (File.Exists(file) && new FileInfo(file).Length > 1_000_000) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Mnemosyne {Version}\r\n{e}\r\n\r\n");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        View.CancelDrag();
        View.Preview = null;
        View.Redraw();
        Status($"Something went wrong: {e.Message} Your image is still open; save it if you like.", problem: true);
    }

    void ShowZoom()
    {
        zoomButtons.Visibility = Editor.Doc is null ? Visibility.Collapsed : Visibility.Visible;
        if (Editor.Doc is null) zoomText.Text = "";
        else zoomText.Text = $"{Math.Round(View.Zoom * 1000) / 10:0.#}%";
    }

    void OnEditorChanged(Change change, IntRect area)
    {
        if ((change & (Change.Title | Change.Document | Change.Size | Change.History)) != 0) UpdateDocumentState();
        if ((change & (Change.Layers | Change.Document)) != 0) ShowMaskState();
    }

    (string Front, string Back)? otherColors; // the colors to go back to after working on a mask

    /// <summary>On a mask you paint with black and white, so the colors change along, and the hint says what they do.</summary>
    void ShowMaskState()
    {
        bool on = Editor.Doc?.MaskActive == true;
        if (on != otherColors is not null)
        {
            if (on)
            {
                otherColors = (Palette.Foreground, Palette.Background);
                Palette.Reset();
            }
            else
            {
                Palette.Set(otherColors!.Value.Front, otherColors.Value.Back);
                otherColors = null;
            }
        }
        ShowHint();
    }

    void ShowHint()
    {
        string words = Editor.Doc?.MaskActive == true && ActiveTool.PaintsOnMask ? "You are working on the mask: black hides, white shows. X swaps them. To go back, click the layer's own picture." : ActiveTool.Hint;
        if (hint.Text != words) (hint.Text, hint.ToolTip) = (words, words);
    }

    void UpdateDocumentState()
    {
        var d = Editor.Doc;
        Title = d is null ? $"Mnemosyne {Version}" : $"{(d.Dirty ? "* " : "")}{d.Name} - Mnemosyne {Version}";
        TellProgress();
        sizeText.Text = d is null ? "" : $"{d.Width} x {d.Height} px";
        welcome.Visibility = d is null ? Visibility.Visible : Visibility.Collapsed;
        if (d is null) ShowRecent();
        ShowZoom();
        if (d is { Dirty: false } && recoveryOnDisk) ClearRecovery();
    }

    /// <summary>Turns the link to the Claude desktop app on or off. Returns what went wrong, if anything.</summary>
    string? SetConnector(bool on, bool save = true)
    {
        string? problem = null;
        try
        {
            if (on) connector.Start();
            else connector.Stop();
        }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or UnauthorizedAccessException)
        {
            problem = $"Could not turn it on: {e.Message}";
            Status(problem, problem: true);
        }
        if (save) store.Update(s => s with { ConnectorEnabled = on && problem is null });
        return problem;
    }

    void ApplyPreferences()
    {
        var s = store.Current;
        Editor.History.Configure(s.UndoSteps, s.UndoMemoryMB * 1024L * 1024);
        autosave.Stop();
        if (s.AutosaveMinutes <= 0) return;
        // Tests can't wait a minute, so they may ask for seconds.
        autosave.Interval = double.TryParse(Environment.GetEnvironmentVariable("MNEMOSYNE_AUTOSAVE_SECONDS"), out double seconds) && seconds > 0 ? TimeSpan.FromSeconds(seconds) : TimeSpan.FromMinutes(s.AutosaveMinutes);
        autosave.Start();
    }
}
