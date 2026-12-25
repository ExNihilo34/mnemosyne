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
    readonly List<WrapPanel> toolGroups = [];
    readonly ColumnDefinition toolColumn = new();

    readonly Grid workspace = new() { ClipToBounds = true, AllowDrop = true, Background = Brushes.Transparent };
    readonly TextBlock toolName = Ui.Words("", bold: true).Margin(8, 0, 14);
    readonly Border toolSign = new() { Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Background = Ui.Brush("Chosen"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock documentName = new TextBlock { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }.Named("document-name"), documentState = new TextBlock { Margin = new Thickness(9, 0, 0, 0) }.Named("document-state");
    readonly System.Windows.Shapes.Ellipse light = new() { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 1, 0, 0) };
    readonly StackPanel optionRow = new() { Orientation = Orientation.Horizontal };
    readonly TextBlock hint = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 14, 0) };
    readonly TextBlock message = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel zoomButtons;
    readonly TextBlock cursorText = Status2("status-cursor"), sizeText = Status2("status-size"), zoomText = Status2("status-zoom");
    readonly Border busyNote;
    readonly Notice notice = new();
    readonly TextBlock busyText = Ui.Words("");
    readonly DispatcherTimer busyTimer;
    readonly Grid side = new() { Background = null };
    readonly ColumnDefinition sideColumn;
    readonly Border layersBox, aiBox;
    readonly ColorPanel colorPanel;
    readonly LayersPanel layersPanel;
    readonly AiPanel aiPanel;
    readonly AdjustPanel adjustPanel;
    readonly Border adjustBox;
    readonly Dictionary<string, RadioButton> sideTabs = [];
    readonly StackPanel tabs = new() { Orientation = Orientation.Horizontal };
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
        FontFamily = Ui.Font("Words");
        FontSize = 12;
        Background = Ui.Brush("App");
        Foreground = Ui.Brush("Text");
        UseLayoutRounding = true;
        AutomationProperties.SetAutomationId(this, "main");
        Ui.Frame(this);
        var windowButtons = Chrome.Buttons(this, () => fullScreen is not null, ToggleFullScreen, out listenToMaximize);
        ShowChrome(true);
        SourceInitialized += (_, _) => listenToMaximize();
        StateChanged += (_, _) => KeepInside();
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
            new BrushTool(this, StrokeKind.Paint), new BrushTool(this, StrokeKind.Clone), new HealTool(this), new RetouchTool(this), new BrushTool(this, StrokeKind.Erase), new GradientTool(this), new BucketTool(this),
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
            Background = Ui.Brush("Raised"), BorderBrush = Ui.Brush("InputLine"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 11, 18, 13), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 0, 0), Visibility = Visibility.Collapsed, MinWidth = 220,
            Child = Ui.Column(busyText, new ProgressBar { IsIndeterminate = true }.Margin(0, 9)),
        }.Named("busy-note");
        welcome = MakeWelcome();
        foreach (var e in new UIElement[] { View, View.Overlay, typing, MakeRulers(View, View.Overlay, typing), welcome, busyNote, MakeSelectionBar(), notice, MakePill(), new RoundFrame() }) workspace.Children.Add(e);
        notice.LostKeys += () => View.Focus();
        View.PreviewMouseDown += (_, _) => notice.Hide(); // working on, so it is out of the way
        workspace.Drop += OnDrop;
        workspace.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };

        var optionBar = Ui.Table("Auto Auto Auto *", "42", toolSign.At(), toolName.Named("options-tool").At(0, 1), optionRow.At(0, 2), hint.Named("options-hint").At(0, 3));
        hint.Foreground = Ui.Brush("Dim");
        optionRow.Named("options-controls");

        var toolBar = new StackPanel { Margin = new Thickness(0, 6, 0, 6), HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var t in tools)
        {
            // Thin lines between the three kinds: choosing, painting, and the rest.
            if (t.Id is "move" or "brush" or "text")
            {
                toolGroups.Add(new WrapPanel());
                if (t.Id != "move") toolBar.Children.Add(new Border { Height = 1, Background = Ui.Brush("InputLine"), Margin = new Thickness(5, 5, 5, 5) });
                toolBar.Children.Add(toolGroups[^1]);
            }
            var b = new RadioButton { Style = Ui.Style("ToolBtn"), GroupName = "tools", Content = Icons.Draw(Icons.Tools[t.Id], 19), ToolTip = $"{t.Name} ({t.Key})" }.Named("tool-" + t.Id, t.Name);
            b.Checked += (_, _) => SelectTool(t.Id);
            toolButtons[t.Id] = b;
            toolGroups[^1].Children.Add(b);
        }

        colorPanel = new ColorPanel(this, Palette);
        layersPanel = new LayersPanel(this, Do);
        aiPanel = new AiPanel(this, store, assistant, () => Do("ai.settings"));
        adjustPanel = new AdjustPanel(this);
        foreach (var (id, name, content) in new (string, string, UIElement)[] { ("adjust", "Adjust", Ui.Words("Adjust")), ("ai", "AI Assistant", Ui.Line(Icons.Paint(Icons.Spark, "Ember", 15), Ui.Words("AI").Margin(5))) })
        {
            var tab = new RadioButton { Style = Ui.Style("TabBtn"), GroupName = "side", Content = content }.Named("tab-" + id, name, id == "ai" ? "AI Assistant: say what you want (Ctrl+/)" : "Looks and adjustments you can change any time");
            tab.Checked += (_, _) => ShowSide(id);
            sideTabs[id] = tab;
            tabs.Children.Add(tab);
        }
        RightClick(layersPanel.Rows, "edit.transform", "layer.effects", "layer.rename", "layer.duplicate", "layer.delete", "-", "mask.add=Add _Mask", "mask.onOff", "mask.delete=Delete Mas_k", "-", "layer.clip", "layer.top", "layer.up", "layer.down", "layer.bottom", "-", "layer.mergeDown", "layer.flatten");
        RightClick(View, "edit.undo", "-", "edit.cut", "edit.copy", "edit.paste", "edit.transform", "-", "select.all=Select _All", "select.none", "select.inverse=_Invert Selection", "select.crop", "layer.viaCopy", "-", "view.fit", "view.actual");
        // Without an AI set up, the looks and adjustments are the more useful thing to see first.
        sidePart = AiIsSetUp ? "ai" : "adjust";
        (layersBox, adjustBox, aiBox) = (Box(layersPanel), Box(adjustPanel), Box(aiPanel));

        sideColumn = new ColumnDefinition { Width = new GridLength(store.Current.PanelWidth + Gap), MinWidth = 260 + Gap };
        var splitter = new GridSplitter { Width = Gap, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, Focusable = false, Cursor = Cursors.SizeWE, ToolTip = "Drag to make the panels wider or narrower" };
        ToolTipService.SetInitialShowDelay(splitter, 900);
        splitter.DragCompleted += (_, _) => store.Update(s => s with { PanelWidth = wide == true ? sideColumn.ActualWidth / 2 - Gap : sideColumn.ActualWidth - Gap });
        var middle = new Grid();
        middle.ColumnDefinitions.Add(toolColumn);
        middle.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 300 });
        middle.ColumnDefinitions.Add(sideColumn);
        middle.Margin = new Thickness(Gap, 0, Gap, 0);
        var toolIsland = Island(Ui.Table("*", "* Auto", new ScrollViewer { Content = toolBar, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }.At(), colorPanel.At(1))).Margin(0, 0, Gap).Named("toolbar", "Tools");
        middle.Children.Add(toolIsland);
        middle.Children.Add(workspace.At(0, 1));
        middle.Children.Add(side.At(0, 2));
        middle.Children.Add(splitter.At(0, 2));

        zoomText.Margin = new Thickness(0);
        zoomButtons = Ui.Line(MakeCompareButton().Margin(0, 0, 6),
            Ui.IconButton("zoom-out", "Zoom out", "Zoom out (Ctrl+-)", Icons.Minus, () => Do("view.zoomOut"), 11),
            new Button { Style = Ui.Style("IconBtn"), Width = 52, Content = zoomText }.Named("zoom-actual", "Actual pixels", "How big you see the picture. Click for its actual size (Ctrl+1).").On(() => Do("view.actual")),
            Ui.IconButton("zoom-in", "Zoom in", "Zoom in (Ctrl+=)", Icons.Plus, () => Do("view.zoomIn"), 11),
            Ui.IconButton("zoom-fit", "Fit on screen", "Show the whole picture (Ctrl+0)", Icons.Fit, () => Do("view.fit"), 12));
        foreach (Button b in zoomButtons.Children) (b.Height, b.Focusable) = (24, false);
        var status = Ui.Table("Auto * Auto", "*", light.At(), message.Margin(9).Named("status").At(0, 1), Ui.Line(cursorText, sizeText, zoomButtons.Margin(12)).Margin(0, 0, 8).At(0, 2));
        AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
        foreach (var t in new[] { cursorText, sizeText, zoomText }) t.Foreground = Ui.Brush("Dim");

        menu = MakeMenu();
        menu.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(menu, true);
        var logo = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/icon.png")), Width = 20, Height = 20, Margin = new Thickness(16, 0, 6, 0) };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        documentState.Foreground = Ui.Brush("Gold");
        var document = new DockPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) };
        DockPanel.SetDock(documentState, Dock.Right);
        document.Children.Add(documentState);
        document.Children.Add(documentName);
        var titleBar = Ui.Table("Auto Auto * Auto Auto", TitleHeight.ToString(), logo.At(), menu.At(0, 1), document.At(0, 2), MakeSearchButton().At(0, 3), windowButtons.At(0, 4));
        var optionIsland = Island(optionBar).Margin(Gap, 0, Gap, Gap);
        root = Ui.Table("*", "Auto Auto * Auto", titleBar.At(0), optionIsland.At(1), middle.At(2), status.At(3));
        status.Height = 32;
        around = [toolIsland, optionIsland, side, splitter, status];
        around[^1].IsVisibleChanged += (_, _) => middle.Margin = new Thickness(Gap, 0, Gap, alone ? Gap : 0);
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
        Deactivated += (_, _) =>
        {
            View.SpaceHeld = false;
            Compare(false);
        };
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

    const double Gap = 8, TitleHeight = 42;
    readonly Grid root;

    /// <summary>A panel with round corners that floats on the dark window.</summary>
    static Border Island(UIElement child) => new() { Background = Ui.Brush("Panel"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = child };

    static Border Box(UIElement child) => Island(child);

    readonly Action listenToMaximize;

    /// <summary>Our own title bar, with the menus in it. Full screen has no frame at all.</summary>
    void ShowChrome(bool on)
    {
        if (on)
        {
            Chrome.Apply(this, TitleHeight * size, resize: true);
            listenToMaximize();
        }
        else System.Windows.Shell.WindowChrome.SetWindowChrome(this, null);
        KeepInside();
    }

    void KeepInside()
    {
        if (root is not null) root.Margin = Chrome.Overhang(this);
    }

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
        if (ActualWidth > 0)
        {
            double fits = Look.Fit(ActualWidth, ActualHeight, MinWidth, MinHeight);
            if (fits != size)
            {
                size = fits;
                root.LayoutTransform = size == 1 ? Transform.Identity : new ScaleTransform(size, size);
                View.Enlarged = size;
                if (fullScreen is null) ShowChrome(true);
            }
        }
        // In a low window the tools stand side by side, so none of them is out of reach.
        bool low = ActualHeight / size < 748;
        foreach (var g in toolGroups) g.Width = low ? 74 : 37;
        toolWidth = (low ? 88 : 50) + Gap;
        searchWords.Visibility = ActualWidth / size < 1200 ? Visibility.Collapsed : Visibility.Visible;
        FitOptions();
        bool now = ActualWidth / size >= 2000;
        if (now != wide) ArrangeSide(now);
        ArrangeAround();
    }

    double toolWidth, sideWidth, size = 1; // size: how much bigger than normal everything but the picture is

    /// <summary>The columns at both sides, or no columns when only the picture is shown.</summary>
    void ArrangeAround()
    {
        toolColumn.Width = new GridLength(alone ? 0 : toolWidth);
        if (alone && sideColumn.MinWidth > 0) (sideWidth, sideLimits, sideColumn.MinWidth, sideColumn.Width) = (sideColumn.Width.Value, sideColumn.MinWidth, 0, new GridLength(0));
        else if (!alone && sideColumn.MinWidth == 0) (sideColumn.MinWidth, sideColumn.Width) = (sideLimits, new GridLength(sideWidth));
    }

    double sideLimits;

    void ArrangeSide(bool now)
    {
        wide = now;
        side.Children.Clear();
        side.RowDefinitions.Clear();
        side.ColumnDefinitions.Clear();
        double one = store.Current.PanelWidth;
        foreach (var b in new[] { layersBox, adjustBox, aiBox }) b.Margin = new Thickness(Gap, 0, 0, 0);
        side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
        if (now)
        {
            side.ColumnDefinitions.Add(new ColumnDefinition());
            side.ColumnDefinitions.Add(new ColumnDefinition());
            side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.4, GridUnitType.Star), MinHeight = 200 });
            Grid.SetRowSpan(aiBox, 2);
            aiBox.At(0, 1);
            adjustBox.Margin(Gap, Gap);
            sideColumn.Width = new GridLength((one + Gap) * 2);
            (sideColumn.MinWidth, sideColumn.MaxWidth) = (520 + 2 * Gap, 1200 + 2 * Gap);
        }
        else
        {
            double layers = Math.Clamp(store.Current.LayersShare, 0.15, 0.85);
            side.RowDefinitions[0].Height = new GridLength(layers, GridUnitType.Star);
            side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1 - layers, GridUnitType.Star), MinHeight = 200 });
            Grid.SetRowSpan(aiBox, 1);
            aiBox.At(1);
            foreach (var b in new[] { adjustBox, aiBox }) b.Margin(Gap, Gap);
            sideColumn.Width = new GridLength(one + Gap);
            (sideColumn.MinWidth, sideColumn.MaxWidth) = (260 + Gap, 600 + Gap);
        }
        side.Children.Add(layersBox.At());
        side.Children.Add(adjustBox.At(1));
        side.Children.Add(aiBox);
        ShowSide(sidePart);
        if (now) return;
        var divider = new GridSplitter { Height = Gap, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndCurrent, Background = Brushes.Transparent, Focusable = false, Cursor = Cursors.SizeNS, ToolTip = "Drag to give the layers or the assistant more room" }.Named("panel-divider", "Divider between Layers and AI Assistant");
        ToolTipService.SetInitialShowDelay(divider, 900);
        divider.DragCompleted += (_, _) => store.Update(s => s with { LayersShare = Math.Round(layersBox.ActualHeight / (layersBox.ActualHeight + Math.Max(adjustBox.ActualHeight, aiBox.ActualHeight)), 3) });
        side.Children.Add(divider.At(1));
    }

    string sidePart = "ai";

    bool AiIsSetUp => store.Current.AiProvider == "local" ? store.Current.LocalModel.Length > 0 : store.HasApiKey;

    /// <summary>The Adjust panel and the AI Assistant share a place, with tabs. On a very wide screen both are always there.</summary>
    void ShowSide(string part)
    {
        sidePart = part;
        (adjustPanel.Lead.Child, aiPanel.Lead.Child) = (null, null);
        if (wide == true) (adjustPanel.Lead.Child, aiPanel.Lead.Child) = (adjustPanel.Title, aiPanel.Title);
        else (part == "ai" ? aiPanel.Lead : adjustPanel.Lead).Child = tabs;
        adjustBox.Visibility = wide == true || part == "adjust" ? Visibility.Visible : Visibility.Collapsed;
        aiBox.Visibility = wide == true || part == "ai" ? Visibility.Visible : Visibility.Collapsed;
        sideTabs[part].IsChecked = true;
    }

    // ---------- tools and their options ----------

    Tool ActiveTool => View.Tool!;

    void SelectTool(string id)
    {
        var tool = tools.First(t => t.Id == id);
        toolButtons[id].IsChecked = true;
        if (View.Tool == tool) return;
        View.SetTool(tool);
        ShowSelectionBar();
        RefreshOptions();
    }

    public void RefreshOptions()
    {
        var tool = ActiveTool;
        toolName.Text = tool.Name;
        toolSign.Child = Icons.Paint(Icons.Tools[Icons.Tools.ContainsKey(tool.Id) ? tool.Id : "move"], "Link", 17);
        ShowHint();
        optionRow.Children.Clear();
        optionUpdates.Clear();
        optionSliders.Clear();
        foreach (var o in tool.Options) optionRow.Children.Add(MakeOption(o));
        FitOptions();
    }

    readonly List<Slider> optionSliders = [];

    /// <summary>When there is no room for all options of a tool, the sliders go. The boxes beside them do the same.</summary>
    void FitOptions()
    {
        if (ActualWidth == 0) return;
        foreach (var s in optionSliders) s.Visibility = Visibility.Visible;
        var all = new Size(double.PositiveInfinity, double.PositiveInfinity);
        optionRow.Measure(all);
        toolName.Measure(all);
        if (optionRow.DesiredSize.Width + toolName.DesiredSize.Width + 80 <= ActualWidth / size) return;
        foreach (var s in optionSliders) s.Visibility = Visibility.Collapsed;
        optionRow.InvalidateMeasure();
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
        Editor.KeepAdjustment();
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
                optionSliders.Add(slider);
                (slider.SmallChange, slider.LargeChange) = o.Curved ? (0.01, 0.08) : (o.Step, (o.Max - o.Min) / 10);
                var box = new TextBox { Width = 56, Padding = new Thickness(6, 5, 7, 5), TextAlignment = TextAlignment.Right }.Named(id, o.Label);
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
                var box = new CheckBox { Content = o.Label, IsChecked = o.Get(), Margin = new Thickness(0, 0, 14, 0) }.Named(id, o.Label, o.Tip);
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
            case ButtonOption { Icon: { } icon } o: return Ui.IconButton(id, o.Label, o.Tip ?? o.Label, icon, o.Click, 16).Margin(0, 0, 1);
            case ButtonOption o:
            {
                var b = new Button { Content = o.Label, ToolTip = o.Tip, Padding = new Thickness(12, 2, 12, 3), MinHeight = 24, Margin = new Thickness(optionRow.Children.Count > 0 && optionRow.Children[^1] is Button { Content: Viewbox } ? 12 : 0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }.Named(id).On(o.Click);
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
        trouble = problem;
        ShowLight();
        if (alone) ShowPill(text); // the status bar is hidden then
    }

    bool trouble;

    /// <summary>The little light next to the message: green, gold while something is running, red after a problem.</summary>
    void ShowLight() => light.Fill = Ui.Brush(Editor.Busy || fileWork is not null ? "Gold" : trouble ? "Danger" : "Good");

    /// <summary>For screen readers (and the tests): whether something is running, and the last step that was finished.</summary>
    void TellProgress()
    {
        AutomationProperties.SetItemStatus(message, Editor.Busy ? $"Working on {Editor.BusyLabel}" : $"Ready. Last step: {Editor.History.UndoLabel ?? "none"}");
        ShowLight();
    }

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
        if (View.Instead is not null) Compare(false);
        if ((change & Change.Document) != 0)
        {
            ShowRulers();
            KeepOriginal();
            if (alone && Editor.Doc is null) OnlyPicture();
        }
        if ((change & (Change.Title | Change.Document | Change.Size | Change.History)) != 0) UpdateDocumentState();
        if ((change & (Change.Layers | Change.Document)) != 0)
        {
            ShowMaskState();
            // Clicking an adjustment brings its sliders. While the AI is at work, its answer stays in sight.
            var now = Editor.Doc?.ActiveLayer;
            if (now?.Id != lastActive && now?.Adjustment is not null && !assistant.Running) ShowSide("adjust");
            lastActive = now?.Id;
        }
    }

    string? lastActive;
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
        string words = Editor.Doc?.MaskActive == true && ActiveTool.PaintsOnMask ? Editor.Doc.ActiveLayer.Adjustment is null ? "You are working on the mask: black hides, white shows. X swaps them. To go back, click the layer's own picture." : "Paint where this adjustment works: white shows it, black hides it. X swaps them." : ActiveTool.Hint;
        if (hint.Text != words) (hint.Text, hint.ToolTip) = (words, words);
    }

    void UpdateDocumentState()
    {
        var d = Editor.Doc;
        Title = d is null ? $"Mnemosyne {Version}" : $"{(d.Dirty ? "* " : "")}{d.Name} - Mnemosyne {Version}";
        (documentName.Text, documentState.Text) = (d?.Name ?? "", d is { Dirty: true } ? "Not saved" : "");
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
        Look.Size = s.Size / 100.0;
        ArrangePanels();
        Editor.History.Configure(s.UndoSteps, s.UndoMemoryMB * 1024L * 1024);
        autosave.Stop();
        if (s.AutosaveMinutes <= 0) return;
        // Tests can't wait a minute, so they may ask for seconds.
        autosave.Interval = double.TryParse(Environment.GetEnvironmentVariable("MNEMOSYNE_AUTOSAVE_SECONDS"), out double seconds) && seconds > 0 ? TimeSpan.FromSeconds(seconds) : TimeSpan.FromMinutes(s.AutosaveMinutes);
        autosave.Start();
    }
}
