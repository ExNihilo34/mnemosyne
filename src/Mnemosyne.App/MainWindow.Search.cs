using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Mnemosyne.App;

/// <summary>Search: finds everything in the menus and the tool bar, also by other words for it.</summary>
public sealed partial class MainWindow
{
    readonly List<string> usedLast = [];

    /// <summary>What people may call it when they don't know its name here.</summary>
    static readonly Dictionary<string, string> otherWords = new()
    {
        ["file.new"] = "create blank canvas start", ["file.open"] = "load photo picture browse import", ["file.place"] = "insert add import picture photo", ["file.save"] = "store keep project", ["file.saveAs"] = "photoshop psd png jpg webp store copy rename project",
        ["file.export"] = "jpg jpeg png webp share convert compress smaller file quality", ["file.restore"] = "recover lost crash", ["file.exit"] = "quit close",
        ["edit.undo"] = "back mistake revert", ["edit.redo"] = "again forward", ["edit.history"] = "steps back versions", ["edit.clear"] = "delete erase remove", ["edit.transform"] = "resize scale turn rotate stretch mirror bigger smaller layer",
        ["edit.preferences"] = "options settings dark light mode theme colors autosave memory", ["ai.settings"] = "key claude local model options", ["ai.focus"] = "chat assistant help", ["ai.generate"] = "create draw stable diffusion picture",
        ["adjust.lightColor"] = "brighter darker exposure warmth warm cool tint vivid looks filters presets shadows highlights", ["adjust.brightnessContrast"] = "brighter darker lighter", ["adjust.hueSaturation"] = "color colour vivid tint recolor",
        ["adjust.desaturate"] = "black and white grey gray monochrome", ["adjust.invert"] = "negative opposite", ["adjust.levels"] = "histogram brighter darker", ["adjust.curves"] = "tone brighter darker contrast", ["adjust.posterize"] = "fewer colors poster", ["adjust.threshold"] = "black and white stamp",
        ["image.autoTone"] = "fix enhance improve automatic", ["image.removeBackground"] = "cut out cutout transparent isolate erase", ["image.size"] = "resize scale pixels bigger smaller dimensions resolution", ["image.canvasSize"] = "border room frame bigger extend", ["image.crop"] = "trim cut",
        ["image.rotate90"] = "turn right", ["image.rotate270"] = "turn left", ["image.rotate180"] = "turn upside down", ["image.flipH"] = "mirror", ["image.flipV"] = "mirror upside down",
        ["layer.effects"] = "stroke border glow drop shadow", ["layer.clip"] = "clipping mask photo inside words text shape texture only this layer", ["layer.mergeDown"] = "combine join", ["layer.flatten"] = "combine all merge", ["layer.duplicate"] = "copy", ["mask.add"] = "hide parts",
        ["select.subject"] = "person object automatic", ["select.feather"] = "soft edge blur", ["select.none"] = "unselect clear", ["select.inverse"] = "opposite other",
        ["filter.blur"] = "soft smooth unsharp", ["filter.motionBlur"] = "speed movement", ["filter.sharpen"] = "sharper crisp clear detail", ["filter.noise"] = "grain film", ["filter.pixelate"] = "pixels censor hide face", ["filter.edges"] = "outline sketch", ["filter.emboss"] = "relief 3d",
        ["select.edge"] = "expand contract modify refine border bigger smaller soften round", ["select.layer"] = "load transparency words shape pixels",
        ["view.rulers"] = "measure pixels ruler guides", ["guides.new"] = "line guide position ruler", ["guides.middle"] = "center centre guide lines", ["guides.clear"] = "remove delete guide lines",
        ["view.selectionBar"] = "show hide floating buttons selection", ["edit.remove"] = "content aware fill erase person object delete thing healing", ["view.compare"] = "before after", ["view.onlyPicture"] = "hide panels focus distraction free", ["view.fullScreen"] = "bigger window", ["help.install"] = "shortcut icon", ["help.report"] = "bug error", ["help.shortcuts"] = "keys keyboard hotkeys",
        ["tool-move"] = "drag align snap", ["tool-marquee"] = "select rectangle ellipse square circle", ["tool-lasso"] = "select free hand draw around", ["tool-wand"] = "select same color", ["tool-crop"] = "straighten trim cut level horizon", ["tool-eyedropper"] = "pick color", ["tool-brush"] = "paint draw pen pencil",
        ["tool-clone"] = "copy stamp", ["tool-heal"] = "remove spot object blemish wrinkle repair fix erase", ["tool-retouch"] = "dodge burn sponge blur sharpen brighten lighten darken soften smooth skin saturate part spot", ["tool-eraser"] = "rub out delete", ["tool-gradient"] = "fade", ["tool-bucket"] = "fill paint", ["tool-text"] = "words write letters font title", ["tool-shape"] = "rectangle ellipse line circle square draw", ["tool-hand"] = "pan scroll move around", ["tool-zoom"] = "closer magnify",
    };

    static readonly string[] oftenLookedFor = ["file.open", "adjust.lightColor", "image.removeBackground", "tool-heal", "tool-crop", "image.size", "tool-text", "file.export", "file.new", "edit.preferences", "help.start"];

    /// <summary>Everything in the menu bar as it is now, and the tools.</summary>
    List<Findable> Findables()
    {
        UpdateMenu();
        var all = tools.Select(t => new Findable("tool-" + t.Id, t.Name, "Tool bar", t.Key.ToString(), null, Icons.Tools[t.Id], otherWords.GetValueOrDefault("tool-" + t.Id, ""))).ToList();
        var ids = menuItems.ToDictionary(p => p.Value, p => p.Key);
        var why = menuNeeds.ToDictionary(n => n.Item, n => Missing(n.Needs));
        void Walk(ItemsControl menu, string where)
        {
            foreach (var m in menu.Items.OfType<MenuItem>())
            {
                string name = Plain((string)m.Header);
                if (ids.TryGetValue(m, out string? id) && id != "help.search")
                    all.Add(new Findable(id, name.TrimEnd('.'), where, m.InputGestureText, m.IsEnabled ? null : why.GetValueOrDefault(m), MenuIcon(where), otherWords.GetValueOrDefault(id, "")));
                else if (m.HasItems) Walk(m, where.Length == 0 ? name : $"{where} > {name}");
            }
        }
        Walk(menu, "");
        return all;
    }

    static Geometry MenuIcon(string where) => where.Split(" > ")[0] switch
    {
        "File" => Icons.Folder, "Edit" => Icons.Refresh, "Image" => Icons.Picture, "Layer" => Icons.Copy, "Select" => Icons.Tools["marquee"], "Filter" => Icons.Contrast, "AI" => Icons.Spark, "View" => Icons.Eye, _ => Icons.Search,
    };

    /// <summary>A name without the underscores that mark its Alt key.</summary>
    static string Plain(string header) => header.Replace("__", "\0").Replace("_", "").Replace('\0', '_');

    string Missing(Needs needs) => Editor.Busy ? "Busy right now" : needs switch
    {
        Needs.KeptWork => "Nothing to restore", _ when Editor.Doc is null => "Open a picture first", Needs.Selection or Needs.NoMaskSelection => "Select something first", Needs.Undo => "Nothing to undo", Needs.Redo => "Nothing to redo",
        Needs.LayerBelow => "No layer below", Needs.Mask => "The layer has no mask", Needs.NoMask => "Has a mask already", Needs.Effects => "No outline or shadow", _ => "Open a picture first",
    };

    readonly StackPanel searchWords = Ui.Line(Ui.Words("Search").Margin(8, 0, 22), Ui.Words("Ctrl+F", color: "Dim"));

    /// <summary>The button in the title bar. In a narrow window it is only the icon.</summary>
    Button MakeSearchButton()
    {
        var b = new Button { Height = 28, MinHeight = 28, Padding = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Focusable = false, Background = Ui.Brush("Panel"), Content = Ui.Line(Icons.Draw(Icons.Search, 14), searchWords) }.Named("search", "Search", "Find any command or tool (Ctrl+F)").On(() => Do("help.search"));
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        return b.Margin(0, 0, 10);
    }

    void Search()
    {
        var dialog = new SearchDialog(this, Findables(), [.. usedLast.AsEnumerable().Reverse(), .. oftenLookedFor]);
        dialog.ShowDialog();
        if (dialog.Chosen is not { } id) return;
        if (id == SearchDialog.AskAi)
        {
            Do("ai.focus");
            aiPanel.Suggest(dialog.Typed);
            return;
        }
        if (id.StartsWith("tool-", StringComparison.Ordinal))
        {
            FinishWork();
            SelectTool(id[5..]);
            View.Focus();
            Used(id);
        }
        else Do(id);
    }

    /// <summary>Remembers the last few commands for the search. Not the ones that are used all the time.</summary>
    void Used(string id)
    {
        if (id is "help.search" or "edit.undo" or "edit.redo" or "file.exit" or "file.save" || id.StartsWith("view.", StringComparison.Ordinal)) return;
        usedLast.Remove(id);
        usedLast.Add(id);
        if (usedLast.Count > 4) usedLast.RemoveAt(0);
    }
}
