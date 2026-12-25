using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Mnemosyne.Core;
using Mnemosyne.Core.Services;

namespace Mnemosyne.App;

/// <summary>The menus, the keyboard shortcuts, and what each of them does.</summary>
public sealed partial class MainWindow
{
    readonly Menu menu;
    readonly Dictionary<string, Action> actions;
    readonly Dictionary<(Key, ModifierKeys), string> keys = [];
    bool altUsed;
    (WindowState State, WindowStyle Style)? fullScreen;

    enum Needs { Nothing, Image, Selection, Undo, Redo, LayerBelow, KeptWork, Mask, NoMask, NoMaskSelection, Effects }

    // ---------- the menus ----------

    Menu MakeMenu()
    {
        var bar = new Menu().Named("menu", "Menu");
        MenuItem Top(string name, params object[] items) => Fill(new MenuItem { Header = name }.Named("menu-" + name.Replace("_", "").ToLowerInvariant()), items);
        MenuItem Sub(string name, params object[] items) => Fill(new MenuItem { Header = name }, items);
        static MenuItem Fill(MenuItem m, object[] items)
        {
            foreach (var i in items) m.Items.Add(i);
            return m;
        }
        Separator Line() => new();
        MenuItem M(string text, string id, string gesture = "", Needs needs = Needs.Nothing)
        {
            var m = new MenuItem { Header = text, InputGestureText = gesture }.Named("do-" + id);
            m.Click += (_, _) => Do(id);
            if (gesture.Length > 0) keys[Parse(gesture)] = id;
            if (needs != Needs.Nothing) menuNeeds.Add((m, needs));
            menuItems[id] = m;
            return m;
        }
        // A plain letter only counts when nothing is being typed, so OnKeyDown looks at it last.
        static MenuItem Letter(MenuItem m, string key)
        {
            m.InputGestureText = key;
            return m;
        }
        const Needs img = Needs.Image, sel = Needs.Selection;

        var recent = Sub("Open _Recent");
        recent.Items.Add(new MenuItem { Header = "No recent files", IsEnabled = false });
        recent.SubmenuOpened += (_, e) =>
        {
            if (e.OriginalSource != recent) return;
            recent.Items.Clear();
            var files = store.RecentFiles;
            for (int i = 0; i < files.Count; i++)
            {
                string path = files[i];
                var m = new MenuItem { Header = $"{(i < 9 ? "_" : "")}{i + 1}  {Path.GetFileName(path).Replace("_", "__")}", ToolTip = path };
                m.Click += async (_, _) => await OpenPath(path);
                recent.Items.Add(m);
            }
            if (files.Count == 0) recent.Items.Add(new MenuItem { Header = "No recent files", IsEnabled = false });
            else
            {
                recent.Items.Add(Line());
                var clear = new MenuItem { Header = "Clear Recent Files" };
                clear.Click += (_, _) =>
                {
                    store.Update(s => s with { RecentFiles = [] });
                    ShowRecent();
                };
                recent.Items.Add(clear);
            }
        };

        bar.Items.Add(Top("_File", M("_New...", "file.new", "Ctrl+N"), M("_Open...", "file.open", "Ctrl+O"), recent, M("_Place as Layer...", "file.place", "", img), M("Restore _Unsaved Work...", "file.restore", "", Needs.KeptWork), Line(), M("_Save", "file.save", "Ctrl+S", img), M("Save _As...", "file.saveAs", "Ctrl+Shift+S", img), M("Expor_t...", "file.export", "Ctrl+Shift+E", img), Line(), M("E_xit", "file.exit")));
        bar.Items.Add(Top("_Edit", M("_Undo", "edit.undo", "Ctrl+Z", Needs.Undo), M("_Redo", "edit.redo", "Ctrl+Shift+Z", Needs.Redo), M("Undo _History...", "edit.history", "Ctrl+Alt+Z", img), Line(),
            M("Cu_t", "edit.cut", "Ctrl+X", img), M("_Copy", "edit.copy", "Ctrl+C", img), M("_Paste", "edit.paste", "Ctrl+V"), M("_Remove and Fill from Around", "edit.remove", "Shift+Delete", sel), M("Cl_ear", "edit.clear", "Delete", sel), Line(), M("Free _Transform", "edit.transform", "Ctrl+T", img), Line(),
            M("Fill with _Foreground Color", "edit.fillFg", "Alt+Backspace", img), M("Fill with _Background Color", "edit.fillBg", "Ctrl+Backspace", img), Line(), M("Prefere_nces...", "edit.preferences", "Ctrl+,"), M("AI _Settings...", "ai.settings", "Ctrl+K")));
        bar.Items.Add(Top("_Image", M("Li_ght and Color...", "adjust.lightColor", "Ctrl+Shift+A", img),
            Sub("_Adjustments", M("_Levels...", "adjust.levels", "Ctrl+L", img), M("Cur_ves...", "adjust.curves", "Ctrl+M", img), M("_Brightness/Contrast...", "adjust.brightnessContrast", "", img), M("_Hue/Saturation...", "adjust.hueSaturation", "Ctrl+U", img), Line(),
                M("_Invert", "adjust.invert", "Ctrl+I", img), M("_Desaturate", "adjust.desaturate", "Ctrl+Shift+U", img), M("_Posterize...", "adjust.posterize", "", img), M("_Threshold...", "adjust.threshold", "", img)),
            M("Auto _Tone", "image.autoTone", "Ctrl+Shift+L", img), M("Remove _Background...", "image.removeBackground", "", img), Line(), M("_Image Size...", "image.size", "Ctrl+Alt+I", img), M("Canva_s Size...", "image.canvasSize", "Ctrl+Alt+C", img), M("Cro_p", "image.crop", "", img),
            Sub("Image _Rotation", M("_180°", "image.rotate180", "", img), M("_90° Clockwise", "image.rotate90", "", img), M("90° _Counter Clockwise", "image.rotate270", "", img), Line(), M("Flip _Horizontal", "image.flipH", "", img), M("Flip _Vertical", "image.flipV", "", img))));
        bar.Items.Add(Top("_Layer", M("_New Layer", "layer.new", "Ctrl+Shift+N", img), M("_Duplicate Layer", "layer.duplicate", "", img), M("Dele_te Layer", "layer.delete", "", img), M("_Rename Layer...", "layer.rename", "F2", img), Line(),
            Sub("New Ad_justment Layer", [.. AdjustPanel.Kinds.Select(k => M(k.Menu, "adjust-layer." + k.Command, "", img))]), Line(),
            M("Layer via _Copy", "layer.viaCopy", "Ctrl+J", img), M("Layer via C_ut", "layer.viaCut", "Ctrl+Shift+J", img), Line(),
            M("_Outline and Shadow...", "layer.effects", "", img), M("Remove Outline and Shado_w", "layer.noEffects", "", Needs.Effects), Line(),
            Sub("Layer Mas_k", M("_Add Mask", "mask.add", "", Needs.NoMask), M("Add Mask That _Hides the Selection", "mask.hideSelection", "", Needs.NoMaskSelection), M("_Paint on the Mask", "mask.paint", "", Needs.Mask), Line(),
                M("Turn Mask _Off", "mask.onOff", "", Needs.Mask), M("_Invert Mask", "mask.invert", "", Needs.Mask), Line(), M("_Erase the Hidden Parts (Apply Mask)", "mask.apply", "", Needs.Mask), M("_Delete Mask", "mask.delete", "", Needs.Mask)),
            Sub("_Arrange", M("Bring to _Front", "layer.top", "Ctrl+Shift+]", img), M("Bring F_orward", "layer.up", "Ctrl+]", img), M("Send _Backward", "layer.down", "Ctrl+[", img), M("Send to Bac_k", "layer.bottom", "Ctrl+Shift+[", img)),
            M("Cl_ip to Layer Below", "layer.clip", "Ctrl+Alt+G", Needs.LayerBelow), M("_Merge Down", "layer.mergeDown", "Ctrl+E", Needs.LayerBelow), M("_Flatten Image", "layer.flatten", "", img)));
        bar.Items.Add(Top("_Select", M("_All", "select.all", "Ctrl+A", img), M("_Deselect", "select.none", "Ctrl+D", sel), M("_Inverse", "select.inverse", "Ctrl+Shift+I", sel), M("_Subject", "select.subject", "", img), Line(), M("_Edge: Grow, Shrink, Smooth...", "select.edge", "Ctrl+Alt+R", sel), M("_Feather...", "select.feather", "Shift+F6", sel), M("What Is on the _Layer", "select.layer", "", img), M("_Crop to Selection", "select.crop", "", sel)));
        bar.Items.Add(Top("Fil_ter", Sub("_Blur", M("_Gaussian Blur...", "filter.blur", "", img), M("_Motion Blur...", "filter.motionBlur", "", img)), Sub("_Sharpen", M("_Unsharp Mask...", "filter.sharpen", "", img)), Sub("_Noise", M("_Add Noise...", "filter.noise", "", img)),
            Sub("_Pixelate", M("_Mosaic...", "filter.pixelate", "", img)), Sub("St_ylize", M("_Find Edges", "filter.edges", "", img), M("_Emboss", "filter.emboss", "", img))));
        bar.Items.Add(Top("_AI", M("_Ask AI...", "ai.focus", "Ctrl+/"), M("_New AI Chat", "ai.newChat"), M("_Generate Image...", "ai.generate", "", img), Line(), M("AI _Settings...", "ai.settings", "Ctrl+K")));
        bar.Items.Add(Top("_View", M("Zoom _In", "view.zoomIn", "Ctrl+=", img), M("Zoom _Out", "view.zoomOut", "Ctrl+-", img), M("_Fit on Screen", "view.fit", "Ctrl+0", img), M("_Actual Pixels", "view.actual", "Ctrl+1", img), Line(), Letter(M("Only the _Picture", "view.onlyPicture", "", img), "F"), M("F_ull Screen", "view.fullScreen", "F11"), Line(), Letter(M("_Compare with the Original", "view.compare", "", img), "\\"), M("Selection _Bar", "view.selectionBar"), M("_Rulers", "view.rulers", "Ctrl+R"),
            Sub("_Guides", M("_New Guide...", "guides.new", "", img), M("Through the _Middle", "guides.middle", "", img), M("_Clear Guides", "guides.clear", "", img))));
        bar.Items.Add(Top("_Help", M("_Search...", "help.search", "Ctrl+F"), Line(), M("_Getting Started", "help.start", "F1"), M("_Keyboard Shortcuts", "help.shortcuts", "Ctrl+F1"), Line(), M("_Report a Problem...", "help.report"), M("Open Settings _Folder", "help.folder"), M(Installer.IsSetupFile ? "_Install Mnemosyne..." : "_Add to Start Menu and Desktop...", "help.install"), Line(), M("View _Licence", "help.licence"), M("_About Mnemosyne", "help.about")));
        foreach (var (extra, id) in new[] { ("Ctrl+Y", "edit.redo"), ("Ctrl+Shift+=", "view.zoomIn") }) keys[Parse(extra)] = id;
        (keys[(Key.Add, ModifierKeys.Control)], keys[(Key.Subtract, ModifierKeys.Control)]) = ("view.zoomIn", "view.zoomOut");
        (keys[(Key.NumPad0, ModifierKeys.Control)], keys[(Key.NumPad1, ModifierKeys.Control)]) = ("view.fit", "view.actual");
        bar.AddHandler(MenuItem.SubmenuOpenedEvent, new RoutedEventHandler((_, _) => UpdateMenu()));
        return bar;
    }

    readonly List<(MenuItem Item, Needs Needs)> menuNeeds = [];
    readonly Dictionary<string, MenuItem> menuItems = [];

    /// <summary>Gives something a right-click menu with commands from the menu bar; "-" is a line, and "id=Words" gives a command other words.</summary>
    void RightClick(FrameworkElement on, params string[] commands)
    {
        var menu = on.ContextMenu = new ContextMenu();
        on.ContextMenuOpening += (_, e) =>
        {
            if (Editor.Doc is null || View.Dragging)
            {
                e.Handled = true;
                return;
            }
            UpdateMenu();
            menu.Items.Clear();
            foreach (string command in commands)
            {
                if (command == "-")
                {
                    menu.Items.Add(new Separator());
                    continue;
                }
                var parts = command.Split('=');
                string id = parts[0];
                var like = menuItems[id];
                var m = new MenuItem { Header = parts.Length > 1 ? parts[1] : like.Header, InputGestureText = like.InputGestureText, IsEnabled = like.IsEnabled }.Named("right-" + id);
                m.Click += (_, _) => Do(id);
                menu.Items.Add(m);
            }
        };
    }

    /// <summary>Greys out what can't be used now, and names what Undo and Redo will do.</summary>
    void UpdateMenu()
    {
        var d = Editor.Doc;
        bool free = d is not null && !Editor.Busy;
        foreach (var (item, needs) in menuNeeds)
        {
            item.IsEnabled = free && needs switch
            {
                Needs.Selection => d!.Selection is not null, Needs.Undo => Editor.History.UndoLabel is not null, Needs.Redo => Editor.History.RedoLabel is not null, Needs.LayerBelow => d!.IndexOf(d.ActiveLayer.Id) > 0,
                Needs.Mask => d!.ActiveLayer.Mask is not null, Needs.Effects => d!.ActiveLayer.Effects is not null, Needs.NoMask => d!.ActiveLayer.Mask is null, Needs.NoMaskSelection => d!.ActiveLayer.Mask is null && d.Selection is not null, _ => true,
            };
            if (needs == Needs.KeptWork) item.IsEnabled = kept.Count > 0 && !Editor.Busy;
            if (needs == Needs.Undo) item.Header = "_Undo" + (Editor.History.UndoLabel is { } u ? " " + u.Replace("_", "__") : "");
            if (needs == Needs.Redo) item.Header = "_Redo" + (Editor.History.RedoLabel is { } r ? " " + r.Replace("_", "__") : "");
        }
        menuItems["mask.onOff"].Header = d?.ActiveLayer is { Mask: not null, MaskOn: false } ? "Turn Mask _On" : "Turn Mask _Off";
        menuItems["layer.clip"].Header = d?.ActiveLayer.Clipped == true ? "Release from Layer Belo_w" : "Cl_ip to Layer Below";
        menuItems["mask.paint"].Header = d?.MaskActive == true ? "_Paint on the Layer Again" : "_Paint on the Mask";
    }

    // ---------- the keyboard ----------

    static (Key, ModifierKeys) Parse(string gesture)
    {
        var parts = gesture.Split('+');
        var m = ModifierKeys.None;
        foreach (string p in parts[..^1]) m |= p switch { "Ctrl" => ModifierKeys.Control, "Shift" => ModifierKeys.Shift, _ => ModifierKeys.Alt };
        return (parts[^1] switch
        {
            "]" => Key.OemCloseBrackets, "[" => Key.OemOpenBrackets, "=" => Key.OemPlus, "-" => Key.OemMinus, "," => Key.OemComma, "/" => Key.OemQuestion, "Backspace" => Key.Back,
            [>= '0' and <= '9'] digit => Key.D0 + (digit[0] - '0'), var name => Enum.Parse<Key>(name),
        }, m);
    }

    /// <summary>Text boxes keep the keys they need. An empty box lets Ctrl+Z through to the picture.</summary>
    static bool TextBoxNeeds(Key key, ModifierKeys m)
    {
        bool empty;
        switch (Keyboard.FocusedElement)
        {
            case TextBox { IsReadOnly: false } t:
                // The numbers of an adjustment are already on the picture, so there Ctrl+Z means the picture too.
                string id = System.Windows.Automation.AutomationProperties.GetAutomationId(t);
                empty = id.StartsWith("adjust-", StringComparison.Ordinal) || t.Text.Length == 0 && id != "typing-box";
                break;
            case TextBox: return m == ModifierKeys.None || (m == ModifierKeys.Control && key is Key.C or Key.A);
            case PasswordBox: empty = false; break;
            default: return false;
        }
        if (key is >= Key.F1 and <= Key.F24) return false;
        if ((m & ModifierKeys.Control) == 0) return true;
        if (key is Key.Z or Key.Y) return !empty;
        return key is Key.X or Key.C or Key.V or Key.A or Key.Back or Key.Delete or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.Enter or Key.LeftCtrl or Key.RightCtrl;
    }

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var m = Keyboard.Modifiers;
        if (key is Key.LeftAlt or Key.RightAlt)
        {
            if (!e.IsRepeat) altUsed = Mouse.LeftButton == MouseButtonState.Pressed;
            return;
        }
        if (TextBoxNeeds(key, m)) return;
        if (Keyboard.FocusedElement is MenuItem or ComboBoxItem) return;
        if (key == Key.Escape && Escape())
        {
            e.Handled = true;
            return;
        }
        if (keys.TryGetValue((key, m), out string? id))
        {
            e.Handled = true;
            Do(id);
            return;
        }
        bool plain = m is ModifierKeys.None or ModifierKeys.Shift;
        if (key == Key.Space && plain && Keyboard.FocusedElement is not (System.Windows.Controls.Primitives.ButtonBase or ComboBox))
        {
            View.SpaceHeld = true;
            e.Handled = true;
            return;
        }
        // Arrow keys belong to a slider or list when it has the keyboard.
        bool arrows = key is Key.Left or Key.Right or Key.Up or Key.Down;
        if (!(arrows && Keyboard.FocusedElement is Slider or ListBoxItem or ComboBox or RadioButton) && Editor.Doc is not null && ActiveTool.KeyDown(key, m))
        {
            e.Handled = true;
            return;
        }
        if (Keyboard.FocusedElement is ComboBox) return; // letters pick an entry there
        if (!plain) return;
        if (key is Key.OemOpenBrackets or Key.OemCloseBrackets && ActiveTool.Brush is { } brush)
        {
            brush.Step(bigger: key == Key.OemCloseBrackets);
            foreach (var u in optionUpdates) u();
            View.Overlay.InvalidateVisual();
        }
        else if (m != ModifierKeys.None) return;
        else if (key == Key.X) Palette.Swap();
        else if (key == Key.D) Palette.Reset();
        else if (key == Key.F && !View.Dragging) Do("view.onlyPicture");
        else if (IsCompareKey(key)) Compare(true);
        else if (tools.FirstOrDefault(t => t.Key == key) is { } tool)
        {
            if (!View.Dragging) SelectTool(tool.Id);
        }
        else return;
        e.Handled = true;
    }

    /// <summary>Esc gives up whatever is going on.</summary>
    bool Escape()
    {
        if (View.CancelDrag()) return true;
        if (View.Lines.Dragging) // out of a ruler
        {
            System.Windows.Input.Mouse.Capture(null);
            Status("Ready");
            return true;
        }
        if (Editor.Doc is not null && ActiveTool.KeyDown(Key.Escape, ModifierKeys.None)) return true;
        if (View.Instead is not null)
        {
            Compare(false);
            return true;
        }
        if (alone)
        {
            OnlyPicture();
            return true;
        }
        if (fullScreen is not null)
        {
            ToggleFullScreen();
            return true;
        }
        return false;
    }

    void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && View.SpaceHeld)
        {
            View.SpaceHeld = false;
            e.Handled = true;
        }
        if (IsCompareKey(e.Key) && View.Instead is not null)
        {
            Compare(false);
            e.Handled = true;
        }
        // Alt+click and Alt+wheel are for the tools, so letting go of Alt must not open the menu.
        if (e.Key == Key.System && e.SystemKey is Key.LeftAlt or Key.RightAlt && altUsed)
        {
            altUsed = false;
            e.Handled = true;
        }
    }

    // ---------- what everything does ----------

    /// <summary>Does what a menu item, button or shortcut stands for.</summary>
    public void Do(string id)
    {
        if (Dialog.OpenCount > 0 || !IsEnabled) return;
        if (View.Dragging) return;
        // Words being typed on the picture are finished first, so nothing gets lost.
        if (transform.Active && id is "edit.undo" or "edit.transform")
        {
            if (id == "edit.undo") transform.StepBack();
            return;
        }
        if (!id.StartsWith("view.", StringComparison.Ordinal) && !id.StartsWith("help.", StringComparison.Ordinal)) FinishWork();
        Used(id);
        actions[id]();
    }

    static JsonObject J(params (string Key, JsonNode? Value)[] values)
    {
        var o = new JsonObject();
        foreach (var (k, v) in values) o[k] = v;
        return o;
    }

    Dictionary<string, Action> MakeActions()
    {
        Action Cmd(string command, params (string Key, JsonNode? Value)[] args) => () => _ = Run(command, J([.. args.Select(a => (a.Key, a.Value?.DeepClone()))]));
        NumberField Slide(string id, string label, double min, double max, double value, double step = 1) => new(id, label, min, max, value, step, Slide: true);
        var all = new Dictionary<string, Action>
        {
            ["file.new"] = NewDialog,
            ["file.open"] = () => _ = OpenDialog(),
            ["file.place"] = () => _ = OpenDialog(asLayer: true),
            ["file.save"] = () => _ = Save(),
            ["file.saveAs"] = () => _ = Save(askWhere: true),
            ["file.export"] = () => _ = Export(),
            ["file.restore"] = RestoreWork,
            ["file.exit"] = Close,

            ["edit.transform"] = StartTransform,
            ["edit.undo"] = () => Step(back: true),
            ["edit.redo"] = () => Step(back: false),
            ["edit.history"] = () =>
            {
                if (MayUndo()) Info.UndoHistory(this, Editor);
            },
            ["edit.cut"] = () => _ = Copy(cut: true),
            ["edit.copy"] = () => _ = Copy(cut: false),
            ["edit.paste"] = () => _ = Paste(),
            ["edit.clear"] = () =>
            {
                if (!Ready()) return;
                if (Editor.Doc!.Selection is null) Status("Select an area first (or use Layer > Delete Layer to remove the whole layer).");
                else _ = Run("clear_layer");
            },
            ["edit.remove"] = Cmd("remove_selected"),
            ["edit.fillFg"] = () => _ = Run("fill_layer", J(("color", Palette.Foreground))),
            ["edit.fillBg"] = () => _ = Run("fill_layer", J(("color", Palette.Background))),
            ["edit.preferences"] = Preferences,

            ["adjust.lightColor"] = LightAndColor,
            ["adjust.levels"] = Levels,
            ["adjust.curves"] = Curves,
            ["adjust.brightnessContrast"] = () => Adjustment("Brightness/Contrast", "adjust_brightness_contrast", [Slide("brightness", "Brightness", -100, 100, 0), Slide("contrast", "Contrast", -100, 100, 0)]),
            ["adjust.hueSaturation"] = () => Adjustment("Hue/Saturation", "adjust_hue_saturation", [Slide("hue", "Hue", -180, 180, 0), Slide("saturation", "Saturation", -100, 100, 0), Slide("lightness", "Lightness", -100, 100, 0)]),
            ["adjust.invert"] = Cmd("invert_colors"),
            ["adjust.desaturate"] = Cmd("desaturate"),
            ["adjust.posterize"] = () => Adjustment("Posterize", "adjust_posterize", [Slide("levels", "Levels", 2, 32, 4)]),
            ["adjust.threshold"] = () => Adjustment("Threshold", "adjust_threshold", [Slide("level", "Level", 1, 255, 128)]),
            ["image.autoTone"] = Cmd("auto_tone"),
            ["image.removeBackground"] = () => Adjustment("Remove Background", "remove_background", [Slide("tolerance", "Tolerance (how much may change in color)", 1, 150, 32), new CheckField("as_mask", "Hide it with a mask, so you can bring parts back", false)]),
            ["image.size"] = ImageSize,
            ["image.canvasSize"] = CanvasSize,
            ["image.crop"] = () =>
            {
                if (!Ready()) return;
                SelectTool("crop");
                ((CropTool)ActiveTool).Apply();
            },
            ["image.rotate90"] = Cmd("rotate_image", ("degrees", 90)),
            ["image.rotate180"] = Cmd("rotate_image", ("degrees", 180)),
            ["image.rotate270"] = Cmd("rotate_image", ("degrees", 270)),
            ["image.flipH"] = Cmd("flip_image", ("direction", "horizontal")),
            ["image.flipV"] = Cmd("flip_image", ("direction", "vertical")),

            ["layer.new"] = Cmd("add_layer"),
            ["layer.duplicate"] = Cmd("duplicate_layer"),
            ["layer.delete"] = () =>
            {
                if (Ready()) _ = Run("delete_layer", J(("layer_id", Editor.Doc!.ActiveLayer.Id)));
            },
            ["layer.rename"] = () =>
            {
                if (Ready()) layersPanel.RenameActive();
            },
            ["layer.effects"] = OutlineAndShadow,
            ["layer.noEffects"] = Cmd("set_layer_effects"),
            ["mask.add"] = () => _ = AddMask(),
            ["mask.hideSelection"] = () => _ = AddMask("outside_selection"),
            ["mask.paint"] = () =>
            {
                if (!Ready()) return;
                if (Editor.Doc!.MaskActive) Editor.WorkOnMask(false);
                else PaintOnMask();
            },
            ["mask.onOff"] = () =>
            {
                if (Ready()) _ = Run("set_layer_mask", J(("on", !Editor.Doc!.ActiveLayer.MaskOn)));
            },
            ["mask.invert"] = Cmd("invert_layer_mask"),
            ["mask.apply"] = Cmd("remove_layer_mask", ("apply", true)),
            ["mask.delete"] = Cmd("remove_layer_mask"),
            ["layer.viaCopy"] = Cmd("layer_via_copy"),
            ["layer.viaCut"] = Cmd("layer_via_copy", ("cut", true)),
            ["layer.up"] = Cmd("move_layer_in_stack", ("direction", "up")),
            ["layer.down"] = Cmd("move_layer_in_stack", ("direction", "down")),
            ["layer.top"] = Cmd("move_layer_in_stack", ("direction", "top")),
            ["layer.bottom"] = Cmd("move_layer_in_stack", ("direction", "bottom")),
            ["layer.clip"] = () =>
            {
                if (Ready()) _ = Run("set_layer_clipping", J(("layer_id", Editor.Doc!.ActiveLayer.Id), ("clipped", !Editor.Doc.ActiveLayer.Clipped)));
            },
            ["layer.mergeDown"] = Cmd("merge_down"),
            ["layer.flatten"] = Cmd("flatten_image"),

            ["select.all"] = Cmd("select_all"),
            ["select.none"] = Cmd("deselect"),
            ["select.inverse"] = Cmd("invert_selection"),
            ["select.subject"] = async () =>
            {
                if (await Run("select_subject") is not null && Editor.Doc?.Selection is { } s) Status($"Selected {s.Bounds.W} x {s.Bounds.H} px");
            },
            ["select.feather"] = () =>
            {
                if (!Ready()) return;
                if (Editor.Doc!.Selection is null) Status("Select something first.");
                else if (new Form(this, "Feather Selection", [new NumberField("radius", "Feather radius (px)", 0.5, 500, 5)]).Ask() is { } v) _ = Run("feather_selection", v);
            },
            ["select.edge"] = SelectionEdgeWindow,
            ["select.layer"] = Cmd("select_layer_pixels"),
            ["select.crop"] = Cmd("crop_to_selection"),

            ["filter.blur"] = () => Adjustment("Gaussian Blur", "filter_gaussian_blur", [Slide("radius", "Radius (px)", 0.5, 100, 4, 0.5)]),
            ["filter.motionBlur"] = () => Adjustment("Motion Blur", "filter_motion_blur", [Slide("angle", "Angle", -90, 90, 0), Slide("distance", "Distance (px)", 1, 200, 20)]),
            ["filter.sharpen"] = () => Adjustment("Unsharp Mask", "filter_sharpen", [Slide("amount", "Amount (%)", 1, 500, 100), Slide("radius", "Radius (px)", 0.1, 50, 1, 0.1), Slide("threshold", "Threshold", 0, 255, 0)]),
            ["filter.noise"] = () => Adjustment("Add Noise", "filter_add_noise", [Slide("amount", "Amount (%)", 1, 100, 10), new CheckField("monochrome", "Monochromatic", false)]),
            ["filter.pixelate"] = () => Adjustment("Mosaic", "filter_pixelate", [Slide("cell_size", "Cell size (px)", 2, 200, 10)]),
            ["filter.edges"] = Cmd("filter_find_edges"),
            ["filter.emboss"] = Cmd("filter_emboss"),

            ["ai.focus"] = () =>
            {
                ShowSide("ai");
                aiPanel.FocusInput();
            },
            ["ai.newChat"] = () =>
            {
                ShowSide("ai");
                aiPanel.NewChat();
            },
            ["ai.generate"] = Generate,
            ["ai.settings"] = () =>
            {
                bool before = AiIsSetUp;
                if (!AiSettings.Show(this, store, local, pictures, on => SetConnector(on), () => connector.Running)) return;
                aiPanel.ShowReadiness();
                if (!before && AiIsSetUp) ShowSide("ai"); // ready to be asked
            },

            ["view.zoomIn"] = () => View.ZoomIn(),
            ["view.zoomOut"] = () => View.ZoomOut(),
            ["view.fit"] = () => View.Fit(),
            ["view.actual"] = () => View.ActualPixels(),
            ["view.fullScreen"] = ToggleFullScreen,
            ["view.onlyPicture"] = OnlyPicture,
            ["view.selectionBar"] = ToggleSelectionBar,
            ["view.rulers"] = ToggleRulers,
            ["guides.new"] = NewGuide,
            ["guides.middle"] = () =>
            {
                if (Ready()) _ = AddGuides(new RulerLine(true, Editor.Doc!.Width / 2), new RulerLine(false, Editor.Doc!.Height / 2));
            },
            ["guides.clear"] = Cmd("set_guides", ("vertical", new JsonArray()), ("horizontal", new JsonArray())),
            ["view.compare"] = () => Compare(View.Instead is null),

            ["help.start"] = () => Info.GettingStarted(this),
            ["help.search"] = Search,
            ["help.shortcuts"] = () => Info.Shortcuts(this),
            ["help.report"] = () => AiSettings.OpenLink("https://github.com/ExNihilo34/mnemosyne/issues"),
            ["help.folder"] = () => Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { store.Folder } })?.Dispose(),
            ["help.install"] = InstallDialog,
            ["help.licence"] = Licence,
            ["help.about"] = () =>
            {
                if (Ask.Show(this, "About Mnemosyne", $"Mnemosyne {Version}",
                        $"A free, AI-first desktop image editor.\n\nFree and open source under the MIT licence: anyone may use, change and share it.\n\n{RuntimeInformation.FrameworkDescription}, SkiaSharp {typeof(SkiaSharp.SKCanvas).Assembly.GetName().Version!.ToString(3)}", "View Licence", "OK") == 0) Licence();
            },
        };
        foreach (var k in AdjustPanel.Kinds) all["adjust-layer." + k.Command] = () => _ = adjustPanel.Add(k);
        return all;
    }

    void Licence()
    {
        static string Read(string name)
        {
            using var reader = new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream(name)!);
            return reader.ReadToEnd();
        }
        new Info(this, "Licence", new TextBlock { Text = Read("licence.txt") + "\n\n" + Read("notices.txt"), TextWrapping = TextWrapping.Wrap, LineHeight = 17 }, 640).ShowDialog();
    }

    bool MayUndo()
    {
        if (!Ready()) return false;
        if (!assistant.Running) return true;
        Status("Wait for the AI to finish (or press Stop) before undoing.");
        return false;
    }

    void Step(bool back)
    {
        if (!MayUndo()) return;
        string? label = back ? Editor.Undo() : Editor.Redo();
        Status(label is null ? $"Nothing to {(back ? "undo" : "redo")}." : $"{(back ? "Undid" : "Redid")}: {label}");
    }

    async Task Copy(bool cut)
    {
        if (!Ready()) return;
        if (!Editor.Doc!.ActiveLayer.Visible)
        {
            Status("The active layer is hidden. Show it (click its eye) to work on it.", problem: true);
            return;
        }
        var piece = Editor.CopyPiece(cut: false);
        var data = await WithNote("Copying...", () => PictureClipboard.Prepare(piece));
        if (!PictureClipboard.TrySet(data)) Status("Windows did not let Mnemosyne use the clipboard. Please try again.", problem: true);
        else
        {
            // Nothing is removed until the copy is safely on the clipboard.
            if (cut && Editor.Doc is not null && !Editor.Busy) Editor.CopyPiece(cut: true);
            Status(cut ? "Cut to the clipboard" : "Copied to the clipboard");
        }
    }

    async Task Paste()
    {
        if (Editor.Doc is not null && !Ready()) return;
        var (picture, file) = PictureClipboard.GetPicture();
        if (file is not null) await OpenPath(file, asLayer: Editor.Doc is not null);
        else if (picture is null) Status("There is no picture on the clipboard. Copy one first.");
        else if (Editor.Doc is null)
        {
            if (ImageDocument.SizeProblem(picture.Width, picture.Height) is { } problem) Status($"Can't paste that: {problem}", problem: true);
            else
            {
                Open(new ImageDocument(picture.Width, picture.Height, "Pasted picture", [new Layer("Background", picture)], 0));
                Status($"Pasted as a new image, {picture.Width} x {picture.Height}");
            }
        }
        else
        {
            bool big = picture.Width > Editor.Doc.Width || picture.Height > Editor.Doc.Height;
            Editor.PasteAsLayer(picture, shrinkToFit: true);
            SelectTool("move"); // the next thing is nearly always to put it in place
            Status($"Pasted as a new layer{(big ? ", made smaller to fit" : "")}. Drag it where you want it. Ctrl+T resizes or turns it.");
        }
    }

    void ToggleFullScreen()
    {
        if (fullScreen is { } before)
        {
            fullScreen = null;
            WindowState = WindowState.Normal;
            WindowStyle = before.Style;
            ShowChrome(true);
            WindowState = before.State;
            Status("Back in the window. F11 fills the screen again.");
            return;
        }
        fullScreen = (WindowState, WindowStyle);
        WindowState = WindowState.Normal; // otherwise the taskbar stays in front
        ShowChrome(false);
        WindowStyle = WindowStyle.None;
        WindowState = WindowState.Maximized;
        Status("Full screen. Press F11 or Esc to go back.");
    }

    // ---------- dialogs ----------

    /// <summary>A dialog whose effect shows on the picture while you change it.</summary>
    void Adjustment(string title, string command, IReadOnlyList<Field> fields, Action<JsonObject>? tidy = null, Action<Form>? made = null, Action<JsonObject, string>? changed = null)
    {
        if (!Ready()) return;
        var layer = Editor.Doc!.ActiveLayer;
        if (layer.Adjustment is not null)
        {
            Status($"\"{layer.Name}\" is an adjustment layer. Change it in the Adjust panel, or click a layer with a picture first.", problem: true);
            return;
        }
        if (!layer.Visible)
        {
            Status("The active layer is hidden. Show it (click its eye) first.", problem: true);
            return;
        }
        using var preview = new LivePreview(View, Editor.Doc, layer);
        void Show(JsonObject values)
        {
            var v = values.DeepClone().AsObject();
            bool on = v["preview"]!.GetValue<bool>();
            v.Remove("preview");
            tidy?.Invoke(v);
            if (!on) preview.Show(run: null);
            else if (command == "remove_background") preview.Show(b => RemoveBackground(b, v["tolerance"]!.GetValue<double>()), whole: true);
            else preview.Show(PixelOp.Create(command, new Args(v)));
        }
        var form = new Form(this, title, [.. fields, new CheckField("preview", "Show on the picture", true)], canReset: true) 
        {
            OnChange = (v, id) =>
            {
                changed?.Invoke(v, id);
                Show(v);
            },
        };
        made?.Invoke(form);
        PlaceBeside(form);
        form.Loaded += (_, _) => form.Changed("");
        if (form.Ask() is not { } result) return;
        result.Remove("preview");
        tidy?.Invoke(result);
        result["layer_id"] = layer.Id;
        _ = Apply();

        async Task Apply()
        {
            // The preview stays until the real result is there, so nothing flickers.
            var shown = View.Preview;
            var work = Run(command, result);
            _ = Dispatcher.BeginInvoke(() => View.Preview = shown, DispatcherPriority.Send);
            await work;
            View.Preview = null;
        }
    }

    static void RemoveBackground(PixelBuffer b, double tolerance)
    {
        var (mask, _) = Selection.Background(b, tolerance);
        for (int i = 0; i < mask.Data.Length; i++)
            if (mask.Data[i] != 0) b.Data[i * 4 + 3] = 0;
    }

    /// <summary>Gives the active layer a mask, ready to paint on.</summary>
    async Task AddMask(string? show = null)
    {
        if (!Ready()) return;
        if (Editor.Doc!.ActiveLayer.Mask is null)
        {
            bool part = Editor.Doc.Selection is not null;
            if (await Run("add_layer_mask", show is null ? null : J(("show", show))) is null) return;
            if (part)
            {
                Editor.WorkOnMask(true);
                Status("The rest of the layer is hidden, not erased. Paint on the mask with white to bring parts back.");
                return;
            }
        }
        PaintOnMask();
    }

    void PaintOnMask()
    {
        Editor.WorkOnMask(true);
        if (!ActiveTool.PaintsOnMask) SelectTool("brush");
        Status("Paint with black to hide parts of the layer. White brings them back.");
    }

    /// <summary>Puts a dialog at the right edge of the picture, so it covers as little as possible.</summary>
    void PlaceBeside(Dialog d)
    {
        d.WindowStartupLocation = WindowStartupLocation.Manual;
        var from = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var corner = from.Transform(workspace.PointToScreen(new Point(workspace.ActualWidth, 0)));
        (d.Left, d.Top) = (corner.X - d.Width - 24, corner.Y + 24);
    }

    static readonly ChoiceField channel = new("channel", "Colors", "rgb", ("rgb", "All (RGB)"), ("red", "Red only"), ("green", "Green only"), ("blue", "Blue only"));

    void LightAndColor()
    {
        static NumberField Slide(string id, string label, string tip) => new(id, label, -100, 100, 0, 1, Slide: true, Tip: tip);
        Form? form = null;
        string look = "none";
        Adjustment("Light and Color", "adjust_light_color",
        [
            new ChoiceField("look", "Look", "none", [.. LightColor.Looks.Select(l => (l.Id, l.Name))]),
            Slide("exposure", "Brightness", "Darker or brighter, without burning out the bright parts"), Slide("contrast", "Contrast", "More or less difference between dark and light"),
            Slide("highlights", "Bright parts", "Only the bright parts. To the left brings back a pale sky"), Slide("shadows", "Dark parts", "Only the dark parts. To the right shows what is hidden in the shadows"),
            Slide("warmth", "Warmth", "Bluer like a winter morning, or more golden like an evening"), Slide("tint", "Tint", "Greener or pinker. Fixes the color of lamps in a photo"),
            Slide("vibrance", "Vividness", "Paler or stronger colors. All the way to the left is black and white"),
        ], v => v.Remove("look"), f => form = f, (v, id) =>
        {
            string now = v["look"]!.GetValue<string>();
            if (id == "look" && now != look && now != "none")
            {
                // A look only sets the sliders, so everything can be fine-tuned from there.
                var how = LightColor.Looks.First(l => l.Id == now).How;
                foreach (var (name, value) in new[] { ("exposure", how.Exposure), ("contrast", how.Contrast), ("highlights", how.Highlights), ("shadows", how.Shadows), ("warmth", how.Warmth), ("tint", how.Tint), ("vibrance", how.Vibrance) })
                {
                    form!.SetNumber(name, value);
                    v[name] = value;
                }
            }
            else if (id is not ("look" or "preview" or "") && now != "none") form!.SetChoice("look", now = "none");
            look = now;
        });
    }

    void Levels()
    {
        if (!Ready()) return;
        var graph = new ToneGraph(Adjust.Histogram(Editor.Doc!.ActiveLayer.Pixels), 84);
        NumberField Slide(string id, string label, double min, double max, double value, double step = 1) => new(id, label, min, max, value, step, Slide: true);
        Adjustment("Levels", "adjust_levels",
        [
            new CustomField("graph", _ => graph, () => null), Slide("black", "Black point (darker shadows)", 0, 254, 0), Slide("gamma", "Midtones (above 1 = brighter)", 0.1, 3, 1, 0.01), Slide("white", "White point (brighter highlights)", 1, 255, 255), channel,
        ], v =>
        {
            // The black point always stays below the white point.
            double black = v["black"]!.GetValue<double>(), white = Math.Max(v["white"]!.GetValue<double>(), black + 1);
            v["white"] = white;
            graph.Mark(black, white);
        });
    }

    void Curves()
    {
        if (!Ready()) return;
        var curve = new CurveEditor(Adjust.Histogram(Editor.Doc!.ActiveLayer.Pixels));
        var help = Ui.Words("Click the line to add a point, then drag it. Up is brighter, down is darker. Drag a point out of the box to remove it.", "Help").Margin(0, 8);
        Adjustment("Curves", "adjust_curves",
        [
            new CustomField("points", form =>
            {
                curve.Changed += () => form.Tell("points");
                return Ui.Column(curve, help);
            }, () => curve.Points, curve.Reset), channel,
        ]);
    }

    void ImageSize()
    {
        if (!Ready()) return;
        var d = Editor.Doc!;
        double ratio = d.Width / (double)d.Height;
        Form form = null!;
        form = new Form(this, "Image Size", [new NumberField("width", "Width (px)", 1, ImageDocument.MaxSide, d.Width), new NumberField("height", "Height (px)", 1, ImageDocument.MaxSide, d.Height), new CheckField("keep", "Keep proportions", true)])
        {
            OnChange = (v, id) =>
            {
                if (!v["keep"]!.GetValue<bool>()) return;
                if (id is "width" or "keep") form.SetNumber("height", Math.Max(1, Math.Round(v["width"]!.GetValue<double>() / ratio)));
                if (id == "height") form.SetNumber("width", Math.Max(1, Math.Round(v["height"]!.GetValue<double>() * ratio)));
            },
        };
        if (form.Ask() is { } r) _ = Run("resize_image", J(("width", Whole(r, "width")), ("height", Whole(r, "height"))));
    }

    static int Whole(JsonObject o, string key) => (int)Math.Round(o[key]!.GetValue<double>());

    void CanvasSize()
    {
        if (!Ready()) return;
        var d = Editor.Doc!;
        var r = new Form(this, "Canvas Size",
        [
            new NumberField("width", "Width (px)", 1, ImageDocument.MaxSide, d.Width), new NumberField("height", "Height (px)", 1, ImageDocument.MaxSide, d.Height),
            new ChoiceField("anchor", "Keep the image at", "center", ("center", "Center"), ("top-left", "Top left"), ("top", "Top"), ("top-right", "Top right"), ("left", "Left"), ("right", "Right"), ("bottom-left", "Bottom left"), ("bottom", "Bottom"), ("bottom-right", "Bottom right")),
        ]).Ask();
        if (r is not null) _ = Run("resize_canvas", J(("width", Whole(r, "width")), ("height", Whole(r, "height")), ("anchor", r["anchor"]!.DeepClone())));
    }

    async void Generate()
    {
        if (!Ready()) return;
        var r = new Form(this, "Generate Image",
            [new WordsField("prompt", "Describe the picture", "", "e.g. a lighthouse at sunset, oil painting", Lines: 3, Required: true), new WordsField("negative_prompt", "Avoid (optional)", "blurry, text, watermark"), new NumberField("steps", "Quality steps (more is slower)", 1, 150, 25)], "Generate", 440).Ask();
        if (r is null) return;
        r["steps"] = Whole(r, "steps");
        if (string.IsNullOrWhiteSpace(r["negative_prompt"]!.GetValue<string>())) r.Remove("negative_prompt");
        Status("Generating... this can take a while.");
        if (await Run("generate_image", r) is not null) Status("Generated a new layer.");
    }

    /// <summary>Mnemosyne opens again by itself after closing, with the new colors.</summary>
    public bool StartAgain { get; private set; }

    void Preferences()
    {
        var s = store.Current;
        string minutes = new[] { 0, 1, 2, 5, 10 }.Contains(s.AutosaveMinutes) ? s.AutosaveMinutes.ToString() : "5";
        var r = new Form(this, "Preferences",
        [
            new ChoiceField("look", "Colors", s.Look, ("night", "Night (dark)"), ("day", "Day (light)"), ("windows", "The same as Windows")),
            new ChoiceField("size", "Size of text and buttons", s.Size.ToString(), ("100", "Normal"), ("115", "A little bigger"), ("130", "Bigger"), ("150", "Biggest")),
            new NumberField("steps", "Undo steps to remember (10 to 1000)", 10, 1000, s.UndoSteps), new NumberField("memory", "Memory Undo may use, in MB (128 to 8192)", 128, 8192, s.UndoMemoryMB, 128),
            new ChoiceField("minutes", "Keep a recovery copy of unsaved work", minutes, ("1", "Every minute"), ("2", "Every 2 minutes"), ("5", "Every 5 minutes"), ("10", "Every 10 minutes"), ("0", "Never (not recommended)")),
        ], "Save").Ask();
        if (r is null) return;
        bool ok = store.Update(x => x with { UndoSteps = Whole(r, "steps"), UndoMemoryMB = Whole(r, "memory"), AutosaveMinutes = int.Parse(r["minutes"]!.GetValue<string>()), Look = r["look"]!.GetValue<string>(), Size = int.Parse(r["size"]!.GetValue<string>()) });
        ApplyPreferences();
        if (!ok)
        {
            Status(store.Problem ?? "The preferences could not be saved.", problem: true);
            return;
        }
        Status("Preferences saved");
        if (store.Current.Look == s.Look) return;
        Status("Preferences saved. The new colors show the next time Mnemosyne starts.");
        if (Ask.Show(this, "New colors", "Start Mnemosyne again now to see the new colors?", Editor.Doc is { Dirty: true } ? "It first asks what to do with your unsaved work." : null, "Later", "Start again") != 1) return;
        StartAgain = true;
        Close();
    }
}
