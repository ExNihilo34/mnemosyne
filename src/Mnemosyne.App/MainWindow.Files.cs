using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Mnemosyne.Core;
using Mnemosyne.Core.Services;

namespace Mnemosyne.App;

/// <summary>Opening, saving, recent files, and the copy kept in case of a crash.</summary>
public sealed partial class MainWindow
{
    readonly Recovery recovery;
    readonly DispatcherTimer autosave;
    readonly FrameworkElement welcome;
    WrapPanel recentList = null!;
    StackPanel recentBox = null!;
    Border recoveryCard = null!;
    TextBlock recoveryText = null!;
    readonly Border recoveryPicture = new() { Width = 116, Height = 78, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 15, 0), Visibility = Visibility.Collapsed };
    string? fileWork; // what is happening to a file right now
    bool recoveryOnDisk, autosaving, closeNow;
    IReadOnlyList<KeptWork> kept = [];
    int autosavedAt = -1;
    ImageDocument? autosavedDoc;

    // ---------- the welcome screen ----------

    FrameworkElement MakeWelcome()
    {
        var icon = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/icon.png")), Width = 72, Height = 72, HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        TextBlock Middle(TextBlock t)
        {
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.TextAlignment = TextAlignment.Center;
            return t;
        }
        Button Big(string id, string words, Geometry sign, string style, string command)
        {
            var b = new Button { Style = Ui.Style(style), MinWidth = 148, MinHeight = 40, FontSize = 13 }.Named(id, words).On(() => Do(command));
            b.Content = Ui.Line(Icons.Draw(sign, 16), Ui.Words(words).Margin(8, 0, 2));
            return b;
        }
        var both = Ui.Line(Big("welcome-new", "New image", Icons.Plus, "Primary", "file.new"), Big("welcome-open", "Open image", Icons.Folder, "Btn", "file.open").Margin(10)).Margin(0, 20, 0, 14);
        both.HorizontalAlignment = HorizontalAlignment.Center;
        var title = Middle(Ui.Words("Mnemosyne", size: 34, bold: true)).Margin(0, 8);
        title.FontFamily = Ui.Font("Titles");

        recoveryText = Ui.Words("").Named("recovery-text");
        recoveryCard = new Border
        {
            BorderBrush = Ui.Brush("Gold"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 13, 16, 15), Margin = new Thickness(0, 14, 0, 0), Visibility = Visibility.Collapsed, Background = Ui.Brush("Panel"),
            Child = Ui.Table("Auto *", "Auto", recoveryPicture.At(), Ui.Column(recoveryText, Ui.Line(new Button { Content = "Restore it", Style = Ui.Style("Primary") }.Named("recovery-restore").On(RestoreWork), new Button { Content = "Discard" }.Named("recovery-discard").On(DiscardWork).Margin(8)).Margin(0, 10)).At(0, 1)),
        };
        recentList = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        recentBox = Ui.Column(Middle(Ui.Words("Recent", "PanelTitle")).Margin(0, 0, 0, 8), recentList).Margin(0, 22);
        var page = Ui.Column(icon, title, Middle(Ui.Words($"Version {Version}", "Help")).Named("version"), both,
            Middle(Ui.Words("You can also drop a picture here. New to this? Press F1 for a short guide.", "Help")), recoveryCard, recentBox);
        page.Width = 3 * CardWidth;
        page.VerticalAlignment = VerticalAlignment.Center;
        page.Margin = new Thickness(0, 24, 0, 24);
        // Two faint lights in the colors of the icon.
        static Border Glow(byte r, byte g, byte b, double x, double y) => new()
        {
            IsHitTestVisible = false,
            Background = new RadialGradientBrush { GradientOrigin = new Point(x, y), Center = new Point(x, y), RadiusX = 0.5, RadiusY = 0.62, GradientStops = { new(Color.FromArgb(40, r, g, b), 0), new(Color.FromArgb(15, r, g, b), 0.5), new(Color.FromArgb(0, r, g, b), 1) } },
        };
        var lights = new Grid { Children = { Glow(74, 100, 238, 0.3, 0.22), Glow(240, 120, 138, 0.74, 0.36) } };
        return new Grid { Background = Ui.Brush("Workspace"), Children = { lights, new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false } } }.Named("welcome");
    }

    const double CardWidth = 186;

    /// <summary>A small picture of a file, made in the background. Null when it can't be read.</summary>
    static BitmapSource? SmallPicture(string path)
    {
        if (ProjectFile.Is(path)) return ProjectFile.ReadCover(path) is { } cover ? PictureClipboard.ToBitmap(cover) : null;
        try
        {
            using var s = new MemoryStream(File.ReadAllBytes(path)); // the file itself is free again at once
            var frame = BitmapFrame.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            int wide = frame.PixelWidth, turned = 1;
            try
            {
                if (frame.Metadata is BitmapMetadata m && m.GetQuery("/app1/ifd/{ushort=274}") is ushort way) turned = way; // phones save photos on their side
            }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException) { } // this kind of file can't say so
            s.Position = 0;
            var small = new BitmapImage();
            small.BeginInit();
            (small.CacheOption, small.CreateOptions, small.StreamSource) = (BitmapCacheOption.OnLoad, BitmapCreateOptions.IgnoreColorProfile, s);
            if (wide > 360) small.DecodePixelWidth = 360;
            small.Rotation = turned switch { 3 => Rotation.Rotate180, 6 => Rotation.Rotate90, 8 => Rotation.Rotate270, _ => Rotation.Rotate0 };
            small.EndInit();
            small.Freeze();
            return small;
        }
        catch (Exception)
        {
            return null; // whatever is wrong with the file, the card then shows a sign instead of a picture
        }
    }

    /// <summary>Fills a box with a picture. Behind a see-through one comes the checkerboard, so dark words on it can be read.</summary>
    static void ShowIn(Border box, BitmapSource small)
    {
        box.Background = Ui.Checker;
        box.Child = new Border { CornerRadius = box.CornerRadius, Background = new ImageBrush(small) { Stretch = Stretch.UniformToFill } };
    }

    /// <summary>How long ago, in the words people use.</summary>
    static string Ago(DateTime t, DateTime now) => (now - t) switch
    {
        { TotalMinutes: < 2 } => "Just now",
        { TotalMinutes: < 60 } d => $"{d.TotalMinutes:0} min ago",
        _ when t.Date == now.Date => t.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture),
        _ when t.Date == now.Date.AddDays(-1) => "Yesterday",
        _ when t.Year == now.Year => t.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture),
        _ => t.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture),
    };

    void ShowRecent()
    {
        recentList.Children.Clear();
        foreach (string path in store.RecentFiles.Take(6))
        {
            bool project = ProjectFile.Is(path);
            FrameworkElement sign = project ? new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/icon.png")), Width = 36, Height = 36, Opacity = 0.85 } : Icons.Paint(Icons.Picture, "Off", 30);
            RenderOptions.SetBitmapScalingMode(sign, BitmapScalingMode.HighQuality);
            var picture = new Border { Height = 92, CornerRadius = new CornerRadius(5), Background = Ui.Brush("Input"), Child = sign };
            var where = new TextBlock { Text = Path.GetFileName(Path.GetDirectoryName(path)), TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Ui.Brush("Dim"), FontSize = 11, Margin = new Thickness(4, 1, 4, 2) };
            var words = Ui.Column(picture, new TextBlock { Text = Path.GetFileName(path), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 7, 4, 0) }, where);
            var card = new Button { Style = Ui.Style("CardBtn"), Width = CardWidth - 12, Margin = new Thickness(6), Content = words, ToolTip = path }.Named("recent-" + recentList.Children.Count, Path.GetFileName(path)).On(async () => await OpenPath(path));
            recentList.Children.Add(card);
            // Not with "await": at the start this runs before the window's own loop, and the rest would then run on another thread.
            Task.Run(() =>
            {
                // Looking for a file on a disk that is not there can take long, so that waits here too.
                DateTime? changed = File.Exists(path) ? File.GetLastWriteTime(path) : null;
                Dispatcher.BeginInvoke(() =>
                {
                    if (changed is { } t) where.Text = $"{Ago(t, DateTime.Now)} · {where.Text}";
                    else
                    {
                        where.Text = "Moved or deleted";
                        picture.Opacity = 0.45;
                    }
                });
                if (changed is not null && SmallPicture(path) is { } small) Dispatcher.BeginInvoke(() => Fill(small));
            });

            void Fill(BitmapSource small)
            {
                ShowIn(picture, small);
                AutomationProperties.SetItemStatus(card, "With picture");
                Motion.FadeIn(picture);
            }
        }
        recentBox.Visibility = recentList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- opening ----------

    static string Friendly(Exception e, string name) => e switch
    {
        FileNotFoundException or DirectoryNotFoundException => $"{name}: it isn't there any more. It may have been moved, renamed or deleted.",
        UnauthorizedAccessException => $"{name}: Windows doesn't allow it. Check that the file isn't read-only and that you may use its folder.",
        IOException io when (io.HResult & 0xFFFF) is 32 or 33 => $"{name}: another program is using it. Close it there and try again.",
        IOException io when (io.HResult & 0xFFFF) is 39 or 112 => $"{name}: the disk is full. Free some space or choose another disk.",
        OutOfMemoryException => $"{name}: there isn't enough free memory. Close other programs and try again.",
        CommandException => $"{name}: {e.Message}",
        _ => $"{name}: {e.Message}",
    };

    /// <summary>Works on a file in the background and shows a note if it takes a moment.</summary>
    async Task<T> WithNote<T>(string note, Func<T> work)
    {
        fileWork = note;
        busyTimer.Start();
        try
        {
            return await Task.Run(work);
        }
        finally
        {
            fileWork = null;
            HideBusy();
            CloseIfAsked();
        }
    }

    sealed record Opened(ImageDocument? Project, Raster? Picture, bool Shrunk, PhotoshopFile.Result? Photoshop = null);

    static Opened ReadFile(string path, bool asLayer)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException();
        string name = Path.GetFileName(path);
        bool mnem = path.EndsWith(".mnem", StringComparison.OrdinalIgnoreCase);
        if (info.Length == 0) throw new CommandException("the file is empty.");
        bool big = mnem || Path.GetExtension(path).ToLowerInvariant() is ".psd" or ".psb"; // these hold many layers
        if (info.Length > (big ? ProjectFile.MaxProjectBytes : ImageFiles.MaxImageBytes))
            throw new CommandException($"the file is too big ({info.Length / 1048576} MB). Mnemosyne opens {(big ? "projects up to 500" : "pictures up to 200")} MB.");
        var bytes = File.ReadAllBytes(path);
        if (PhotoshopFile.LooksLikePhotoshop(bytes))
        {
            var ps = PhotoshopFile.Read(bytes, name);
            return new Opened(null, asLayer ? ps.Document.Composite() : null, ps.Shrunk, ps);
        }
        if (mnem || ProjectFile.LooksLikeProject(bytes)) return new Opened(ProjectFile.Read(bytes, name), null, false);
        var picture = ImageFiles.Decode(bytes, out bool shrunk);
        return new Opened(null, picture, shrunk);
    }

    public async Task<bool> OpenPath(string path, bool asLayer = false)
    {
        if (fileWork is not null || Editor.Busy)
        {
            Status("One moment, Mnemosyne is still busy. Then try again.");
            return false;
        }
        string name = Path.GetFileName(path);
        Opened file;
        try
        {
            file = await WithNote($"Opening {name}...", () => ReadFile(path, asLayer && Editor.Doc is not null));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CommandException or OutOfMemoryException or ArgumentException or NotSupportedException or System.Text.Json.JsonException or FormatException)
        {
            Status("Couldn't open " + Friendly(e, name), problem: true);
            return false;
        }
        if (asLayer && Editor.Doc is not null && file.Picture is { } picture)
        {
            string layer = Path.GetFileNameWithoutExtension(name);
            Editor.PasteAsLayer(picture, layer.Length > 80 ? layer[..80] : layer.Length > 0 ? layer : "Placed", "Place", shrinkToFit: true);
            Status($"Placed {name} as a new layer");
            return true;
        }
        if (!await MayReplace()) return false;
        if (file.Project is { } project)
        {
            project.Path = path;
            Open(project);
            Status($"Opened {name} ({project.Width} x {project.Height}, {project.Layers.Count} layer{(project.Layers.Count == 1 ? "" : "s")})");
        }
        else if (file.Photoshop is { } ps)
        {
            // It keeps no place to save to: Mnemosyne writes its own kind of project, never over a Photoshop file.
            Open(ps.Document);
            var d = ps.Document;
            Status($"Opened {name} ({d.Width} x {d.Height}, {d.Layers.Count} layer{(d.Layers.Count == 1 ? "" : "s")})"
                + (ps.Shrunk ? ". It is bigger than Mnemosyne can edit, so it opened smaller and as one picture. Your original file is unchanged."
                    : ps.Flat ? ". It has more layers than fit in memory, so it opened as one picture."
                    : ps.Missing.Count > 0 ? $". Not taken over: {string.Join(", ", ps.Missing)}.{(ps.HasOriginalLook ? " The hidden top layer shows how it looked in Photoshop." : "")}" : ""));
        }
        else
        {
            var px = file.Picture!;
            var doc = new ImageDocument(px.Width, px.Height, file.Shrunk ? $"{Path.GetFileNameWithoutExtension(name)} (smaller){Path.GetExtension(name)}" : name, [new Layer("Background", px)], 0);
            // Only kinds Mnemosyne can write keep their place, so Save can't put PNG data into a .gif or .bmp file; for those, Save asks where to save.
            if (!file.Shrunk && KindOf(path) is not null) doc.Path = path;
            Open(doc);
            Status(file.Shrunk ? $"{name} is bigger than Mnemosyne can edit, so it opened at {px.Width} x {px.Height}. Your original file is unchanged." : $"Opened {name} ({px.Width} x {px.Height})");
        }
        store.Remember(path);
        return true;
    }

    /// <summary>Mnemosyne was started again, perhaps with a file: come to the front and open it.</summary>
    public async void Welcome(string path)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (path.Length == 0) return;
        if (Dialog.OpenCount > 0) Status($"Close the open window first, then open {Path.GetFileName(path)} again.");
        else await OpenPath(path);
    }

    void Open(ImageDocument doc)
    {
        notice.Hide();
        typeTool.Close(keep: false);
        (autosavedAt, autosavedDoc) = (-1, null);
        Editor.Open(doc);
        View.Focus();
    }

    async Task OpenDialog(bool asLayer = false)
    {
        if (asLayer) FinishWork();
        string pictures = string.Join(';', ImageFiles.OpenExtensions.Select(x => "*" + x));
        var d = new OpenFileDialog
        {
            Title = asLayer ? "Place as Layer" : "Open", CheckFileExists = true,
            Filter = asLayer ? $"Pictures|{pictures}" : $"Images and projects|*.mnem;{pictures}|Mnemosyne project|*.mnem|Photoshop file|*.psd;*.psb|All Files|*.*",
        };
        if (d.ShowDialog(this) == true) await OpenPath(d.FileName, asLayer);
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        Activate();
        // The first picture opens when nothing is open; the rest become layers.
        foreach (string f in files.Take(20))
            if (!await OpenPath(f, asLayer: Editor.Doc is not null)) return;
    }

    /// <summary>Asks before replacing an image that has unsaved changes.</summary>
    async Task<bool> MayReplace()
    {
        FinishWork();
        return await MayLeave("Unsaved changes", "Do you want to save them first?");
    }

    /// <summary>Asks what to do with unsaved work. True when it is safe, or not wanted.</summary>
    async Task<bool> MayLeave(string title, string question)
    {
        while (Editor.Doc is { Dirty: true } d)
        {
            // Saved as a PNG or JPEG since the last change: then only the separate layers would be lost.
            bool onlyLayers = d.Combined is { } c && c.Changes == d.Changes && d.HasLayers;
            int a = onlyLayers
                ? Ask.Show(this, title, $"The layers of \"{d.Name}\" are not saved.", KindOf(d.Combined!.Value.Name) == "psd" ? $"\"{d.Combined.Value.Name}\" is saved, but not everything can be changed again there. To change all of it later, save the project too." : $"\"{d.Combined.Value.Name}\" is saved, with everything combined into one picture. To change words or layers later, save the project too.", "Cancel", "Only the picture", "Save project")
                : Ask.Show(this, title, $"\"{d.Name}\" has unsaved changes.", question, "Cancel", "Don't save", "Save");
            if (a == 1) return true;
            if (a != 2 || !await Save(askWhere: onlyLayers && !ProjectFile.Is(d.Path), asProject: onlyLayers)) return false;
        }
        return true;
    }

    void NewDialog()
    {
        (string Id, string Name)[] presets =
        [
            ("1920x1080", "Full HD (1920 x 1080)"), ("1280x720", "HD (1280 x 720)"), ("1080x1080", "Square (1080 x 1080)"), ("1080x1920", "Phone (1080 x 1920)"), ("2480x3508", "A4 paper, 300 dpi (2480 x 3508)"), ("custom", "Custom"),
        ];
        Form form = null!;
        form = new Form(this, "New Image",
        [
            new ChoiceField("preset", "Preset", "1920x1080", presets), new NumberField("width", "Width (px)", 1, ImageDocument.MaxSide, 1920), new NumberField("height", "Height (px)", 1, ImageDocument.MaxSide, 1080),
            new ChoiceField("background", "Background", "white", ("white", "White"), ("black", "Black"), ("transparent", "Transparent")),
        ], "Create")
        {
            OnChange = (v, id) =>
            {
                string p = v["preset"]!.GetValue<string>();
                if (id == "preset" && p != "custom")
                {
                    form.SetNumber("width", double.Parse(p.Split('x')[0]));
                    form.SetNumber("height", double.Parse(p.Split('x')[1]));
                }
                else if (id is "width" or "height") form.SetChoice("preset", "custom");
            },
        };
        if (form.Ask() is { } r) _ = NewDocument((int)Math.Round(r["width"]!.GetValue<double>()), (int)Math.Round(r["height"]!.GetValue<double>()), r["background"]!.GetValue<string>());
    }

    async Task NewDocument(int width, int height, string background)
    {
        if (ImageDocument.SizeProblem(width, height) is { } problem)
        {
            Status($"Can't make that image: {problem.TrimEnd('.')}.", problem: true);
            return;
        }
        if (Editor.Busy || !await MayReplace()) return;
        Open(new ImageDocument(width, height, background));
        Status($"New image, {width} x {height}");
    }

    // ---------- saving ----------

    static string? KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch { ".mnem" => "mnem", ".png" => "png", ".jpg" or ".jpeg" => "jpeg", ".webp" => "webp", ".psd" => "psd", _ => null };

    /// <summary>A copy that can be written in the background while you keep working.</summary>
    static ImageDocument Snapshot(ImageDocument d)
    {
        var layers = d.Layers.Select(l => l.Copy()).ToList();
        return new ImageDocument(d.Width, d.Height, d.Name, layers, d.IndexOf(d.ActiveLayer.Id)) { Lines = d.Lines };
    }

    static byte[] Encode(ImageDocument d, string kind) => kind switch
    {
        "mnem" => ProjectFile.Write(d),
        "jpeg" => ImageFiles.EncodeJpeg(d.Composite(), 92),
        "webp" => ImageFiles.EncodeWebp(d.Composite(), 92),
        _ => ImageFiles.EncodePng(d.Composite()),
    };

    /// <summary>Saves the image. True when it is safely on disk.</summary>
    async Task<bool> Save(bool askWhere = false, bool asProject = false)
    {
        FinishWork();
        if (!Ready()) return false;
        var d = Editor.Doc!;
        string? target = d.Path;
        if (askWhere || target is null)
        {
            // Layered work is suggested as a project file so nothing is lost.
            bool layered = d.HasLayers || asProject;
            string kindNow = target is not null && !layered ? KindOf(target) ?? "png" : layered ? "mnem" : "png";
            var dialog = new SaveFileDialog
            {
                Title = asProject ? "Save Project" : "Save As", FileName = Path.GetFileNameWithoutExtension(d.Name), AddExtension = true, OverwritePrompt = true,
                Filter = "Mnemosyne project (keeps everything)|*.mnem|PNG image|*.png|JPEG image|*.jpg;*.jpeg|WebP image|*.webp|Photoshop file (keeps layers)|*.psd",
                FilterIndex = kindNow switch { "mnem" => 1, "png" => 2, "jpeg" => 3, "psd" => 5, _ => 4 }, DefaultExt = kindNow == "jpeg" ? "jpg" : kindNow,
            };
            if (target is not null) dialog.InitialDirectory = Path.GetDirectoryName(target);
            if (dialog.ShowDialog(this) != true) return false;
            target = dialog.FileName;
            if (KindOf(target) is null)
            {
                Status("Not saved: Mnemosyne can save as .mnem, .png, .jpg, .webp or .psd. Choose one of those kinds.", problem: true);
                return false;
            }
        }
        string kind = KindOf(target)!, name = Path.GetFileName(target);
        int changes = d.Changes;
        Status($"Saving {name}...");
        var copy = Snapshot(d);
        IReadOnlyList<string> changed = [];
        try
        {
            await WithNote($"Saving {name}...", () =>
            {
                byte[] bytes;
                if (kind == "psd")
                {
                    if (File.Exists(target))
                    {
                        using var there = File.OpenRead(target);
                        var start = new byte[400];
                        start = start[..there.ReadAtLeast(start, 400, throwOnEndOfStream: false)];
                        if (PhotoshopFile.LooksLikePhotoshop(start) && !PhotoshopWriter.MadeHere(start)) throw new CommandException("that Photoshop file was made by another program and can hold things Mnemosyne doesn't know. Choose another name, so nothing in it is lost.");
                    }
                    (bytes, changed) = PhotoshopWriter.Write(copy);
                }
                else bytes = Encode(copy, kind);
                if (kind == "mnem" && bytes.LongLength > ProjectFile.MaxProjectBytes)
                    throw new CommandException("this project would be over 500 MB, too big for Mnemosyne to open again. Merge or delete some layers, or save it as a PNG or JPEG picture instead.");
                ImageFiles.WriteSafely(target, bytes);
                return true;
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CommandException or OutOfMemoryException or ArgumentException or NotSupportedException)
        {
            Status("Not saved. " + Friendly(e, name), problem: true);
            return false;
        }
        if (Editor.Doc != d) return true;
        bool combined = kind == "psd" ? changed.Count > 0 : kind != "mnem" && copy.HasLayers;
        if (combined) Editor.MarkCombined(target, name, changes);
        else Editor.MarkSaved(target, name, changes);
        store.Remember(target);
        Status($"Saved {name}" + (combined ? kind == "psd" ? $" with its layers. Now part of the picture there: {string.Join(", ", changed)}. Keep a Mnemosyne project too to go on editing those." : " (layers combined into one picture; use Save As > Mnemosyne project to keep them)" : ""));
        if (combined && !alone && !ProjectFile.Is(d.Path))
            notice.Show($"Saved {name}", kind == "psd" ? $"The {string.Join(", ", changed)} are part of the picture there. A project keeps everything as it is." : "All layers are one picture there. A project keeps them, so you can go on later.",
                "Save a project too", () => _ = Save(askWhere: true, asProject: true));
        return true;
    }

    /// <summary>Opens the folder of a file, with the file chosen in it.</summary>
    void ShowInFolder(string path)
    {
        if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""))?.Dispose();
        else Status($"{Path.GetFileName(path)} is not there any more.", problem: true);
    }

    /// <summary>Writes a copy to share. The open work keeps its own file, its layers and its "Not saved".</summary>
    async Task Export()
    {
        FinishWork();
        if (!Ready()) return;
        var d = Editor.Doc!;
        var copy = Snapshot(d);
        var picture = await WithNote("Preparing the export...", () => copy.Composite());
        if (Editor.Doc != d || ExportDialog.Ask(this, picture, store.Current) is not { } made) return;
        store.Update(s => s with { ExportKind = made.How.Kind, ExportQuality = made.How.Kind == "png" ? s.ExportQuality : made.How.Quality });
        string kind = made.How.Extension;
        var dialog = new SaveFileDialog
        {
            Title = "Export", FileName = Path.GetFileNameWithoutExtension(d.Name), AddExtension = true, OverwritePrompt = true, DefaultExt = kind,
            Filter = kind switch { "jpg" => "JPEG image|*.jpg;*.jpeg", "webp" => "WebP image|*.webp", _ => "PNG image|*.png" },
        };
        if (d.Path is { } home) dialog.InitialDirectory = Path.GetDirectoryName(home);
        if (dialog.ShowDialog(this) != true) return;
        string target = dialog.FileName, name = Path.GetFileName(target);
        try
        {
            if (KindOf(target) != made.How.Kind)
            {
                // Another ending would make a file that lies about itself. Windows didn't ask about this name, so it must be free.
                (target, name) = (target + "." + kind, name + "." + kind);
                if (File.Exists(target)) throw new CommandException("a file with this name is there already. Choose another name.");
            }
            if (d.Path is { } own && string.Equals(Path.GetFullPath(own), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                throw new CommandException("that is the picture you are working on. Choose another name, or use Save.");
            await WithNote($"Exporting {name}...", () =>
            {
                ImageFiles.WriteSafely(target, made.File);
                return true;
            });
            string size = $"{made.How.Width} x {made.How.Height}, {ExportSettings.SizeText(made.File.Length)}";
            Status($"Exported {name} ({size})");
            if (!alone) notice.Show($"Exported {name}", size, "Show in folder", () => ShowInFolder(target));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CommandException or ArgumentException or NotSupportedException)
        {
            Status("Not exported. " + Friendly(e, name), problem: true);
        }
    }

    // ---------- the copy kept in case of a crash ----------

    async Task Autosave()
    {
        if (Editor.Doc is not { Dirty: true } d || autosaving || fileWork is not null || Editor.Busy || Editor.InStroke || View.Dragging) return;
        if (autosavedDoc == d && autosavedAt == d.Changes) return;
        autosaving = true;
        int changes = d.Changes;
        try
        {
            var copy = Snapshot(d);
            await Task.Run(() => recovery.Save(ProjectFile.Write(copy, 1), copy.Name));
            (autosavedDoc, autosavedAt, recoveryOnDisk) = (d, changes, true);
            if (Editor.Doc is not { Dirty: true }) ClearRecovery(); // saved meanwhile
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CommandException or OutOfMemoryException)
        {
            Status("The recovery copy could not be written: " + Friendly(e, d.Name) + " Save your work soon.", problem: true);
        }
        finally
        {
            autosaving = false;
        }
    }

    void ClearRecovery()
    {
        recoveryOnDisk = false;
        try
        {
            recovery.Clear();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Shows on the welcome screen that unsaved work from an earlier time was kept.</summary>
    void OfferRecovery()
    {
        kept = recovery.Kept();
        recoveryCard.Visibility = kept.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (kept.Count == 0) return;
        var k = kept[0];
        recoveryPicture.Visibility = Visibility.Collapsed;
        Task.Run(() =>
        {
            if (SmallPicture(k.File) is { } small) Dispatcher.BeginInvoke(() =>
            {
                ShowIn(recoveryPicture, small);
                recoveryPicture.Visibility = Visibility.Visible;
            });
        });
        recoveryText.Text = $"Mnemosyne closed before \"{k.Name}\" was saved. A copy from {k.Time.LocalDateTime:MMM d, yyyy, h:mm tt} was kept." + (kept.Count > 1 ? $" ({kept.Count - 1} older {(kept.Count == 2 ? "copy" : "copies")} after this one.)" : "");
    }

    async void RestoreWork()
    {
        if (kept.Count == 0 || !Ready() && Editor.Doc is not null || !await MayReplace()) return;
        var k = kept[0];
        ImageDocument doc;
        try
        {
            string name = Path.GetFileNameWithoutExtension(k.Name) + " (recovered)";
            doc = await WithNote("Restoring your work...", () => ProjectFile.Read(File.ReadAllBytes(k.File), name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CommandException or OutOfMemoryException)
        {
            Status("The kept copy could not be read: " + Friendly(e, k.Name), problem: true);
            return;
        }
        Open(doc);
        Editor.MarkDirty(); // still unsaved
        try
        {
            recovery.TakeBack(k);
            recoveryOnDisk = true; // so saving the restored work removes the copy
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // it just stays in the list
        OfferRecovery();
        Status("Your work is back. Save it to keep it.");
    }

    void DiscardWork()
    {
        if (kept.Count == 0 || Ask.Show(this, "Discard the kept copy", $"Discard the kept copy of \"{kept[0].Name}\"?", "It can't be brought back afterwards.", "Cancel", "Discard") != 1) return;
        recovery.Remove(kept[0]);
        OfferRecovery();
    }

    // ---------- closing ----------

    bool closeWhenDone;

    /// <summary>After a slow task: closes the window if that was asked for meanwhile.</summary>
    void CloseIfAsked()
    {
        if (!closeWhenDone || fileWork is not null || Editor.Busy) return;
        closeWhenDone = false;
        Dispatcher.BeginInvoke(Close, System.Windows.Threading.DispatcherPriority.Background);
    }

    async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!closeNow)
        {
            if (fileWork is not null || Editor.Busy)
            {
                e.Cancel = true;
                closeWhenDone = true;
                Status($"Mnemosyne closes as soon as this is done: {(Editor.BusyLabel ?? fileWork)!.TrimEnd('.')}.");
                return;
            }
            FinishWork();
            if (Editor.Doc is { Dirty: true })
            {
                e.Cancel = true; // saving takes a moment, so the window closes afterwards
                if (!await MayLeave("Close Mnemosyne", "If you don't save, your changes will be lost."))
                {
                    StartAgain = false;
                    return;
                }
                closeNow = true;
                _ = Dispatcher.BeginInvoke(Close);
                return;
            }
        }
        if (recoveryOnDisk && !ending) ClearRecovery();
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!r.IsEmpty && fullScreen is null) store.Update(s => s with { WindowBounds = new WindowPlace(r.X, r.Y, r.Width, r.Height, WindowState == WindowState.Maximized) });
    }

    bool ending;

    /// <summary>Windows is shutting down: keep a copy of unsaved work instead of holding everything up with a question.</summary>
    public void SessionEnding()
    {
        ending = closeNow = true;
        // Windows gives a program about five seconds. If a slow task needs longer, the last automatic copy has to do.
        if (!Editor.WaitForWork(TimeSpan.FromSeconds(3))) return;
        FinishWork();
        View.CancelDrag();
        if (Editor.Doc is not { Dirty: true } d) return;
        try
        {
            recovery.Save(ProjectFile.Write(d, 1), d.Name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CommandException or OutOfMemoryException) { }
    }
}
