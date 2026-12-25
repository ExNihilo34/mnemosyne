using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mnemosyne.Core;
using Mnemosyne.Core.Services;
using SkiaSharp;

namespace Mnemosyne.App;

/// <summary>File > Export: a copy to share. Shows the finished file, exactly as it will be, and how big it is.</summary>
public sealed class ExportDialog : Dialog
{
    static readonly (string Id, string Name, string About)[] kinds =
    [
        ("jpeg", "JPEG", "Best for photos. Small, and opens everywhere. Can't be see-through."),
        ("png", "PNG", "Best for logos, drawings and words. Keeps every detail and see-through parts."),
        ("webp", "WebP", "Best for web pages. Smaller than JPEG and can be see-through. Some older programs can't open it."),
    ];

    readonly Raster picture;
    readonly FieldList sizes, quality, behind;
    readonly TextBlock about = Ui.Words("", "Help"), result = Ui.Words("", size: 20, bold: true), detail = Ui.Words("", "Help"), problem = Ui.Words("", color: "Danger");
    readonly Image shown = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
    readonly ScrollViewer view;
    readonly CheckBox actual;
    readonly DispatcherTimer rest = new() { Interval = TimeSpan.FromMilliseconds(180) };
    readonly Button export;
    string kind;
    ExportSettings? made;
    byte[]? file;
    bool ok, working;

    ExportDialog(Window owner, Raster picture, AppSettings last) : base(owner, "Export", 860)
    {
        this.picture = picture;
        kind = last.ExportKind;
        (sizes, quality) = (new FieldList(
        [
            new NumberField("scale", "Size (%)", 1, 400, 100, Slide: true), new NumberField("width", "Width (px)", 1, ImageDocument.MaxSide, picture.Width), new NumberField("height", "Height (px)", 1, ImageDocument.MaxSide, picture.Height),
        ], "export-", 8), new FieldList([new NumberField("quality", "Quality", 1, 100, last.ExportQuality, Slide: true)], "export-"));
        behind = new FieldList([new ChoiceField("behind", "Behind see-through parts", "white", ("white", "White"), ("black", "Black"), ("keep", "Nothing, keep them see-through"))], "export-");

        var choose = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        foreach (var (id, name, _) in kinds)
        {
            var b = new RadioButton { Style = Ui.Style("TabBtn"), GroupName = "export-kind", Content = new TextBlock { Text = name, HorizontalAlignment = HorizontalAlignment.Center }, IsChecked = id == kind, Margin = new Thickness(0, 0, 4, 0) }.Named("export-" + id, name);
            b.Checked += (_, _) =>
            {
                kind = id;
                ShowKind();
                Soon();
            };
            choose.Children.Add(b);
        }

        view = new ScrollViewer { Content = new Border { Child = shown, Background = Ui.Checker, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Focusable = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        actual = new CheckBox { Content = "Actual pixels" }.Named("export-actual", "Actual pixels", "Shows every pixel, to judge the quality");
        actual.Click += (_, _) => ShowSize();
        RenderOptions.SetBitmapScalingMode(shown, BitmapScalingMode.HighQuality);
        shown.Named("export-preview", "The finished picture");
        var stage = new Border { Height = 400, Background = Ui.Brush("Workspace"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(10), Child = view };
        AutomationProperties.SetLiveSetting(result, AutomationLiveSetting.Polite);
        result.Named("export-size");
        var right = Ui.Column(choose, about.Margin(0, 10, 0, 14), quality, behind.Margin(0, 14), sizes.Margin(0, 14), problem.Margin(0, 10));
        Body.Child = Ui.Table("* 18 270", "* Auto",
            stage.At(), new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, MaxHeight = 400 }.At(0, 2),
            Ui.Line(result, detail.Margin(10, 5)).Margin(2, 12, 0, 0).At(1), actual.Margin(0, 14).At(1, 2));

        sizes.Changed += OnSize;
        quality.Changed += _ => Soon();
        behind.Changed += _ => Soon();
        rest.Tick += (_, _) =>
        {
            rest.Stop();
            Make();
        };
        AddLeft(Ui.Words("A copy to share. Your own work stays as it is.", "Help"));
        AddButton("Cancel", Close);
        export = AddButton("Export...", () =>
        {
            ok = true;
            Close();
        }, main: true);
        ShowKind();
        ShowSize();
        Soon();
        Closed += (_, _) => rest.Stop();
        Loaded += (_, _) => choose.Children.OfType<RadioButton>().First(b => b.IsChecked == true).Focus();
    }

    /// <summary>Shows the window. Null when it was cancelled.</summary>
    public static (ExportSettings How, byte[] File)? Ask(Window owner, Raster picture, AppSettings last)
    {
        var d = new ExportDialog(owner, picture, last);
        d.ShowDialog();
        return d.ok && d.made is { } how && d.file is { } bytes ? (how, bytes) : null;
    }

    void ShowKind()
    {
        about.Text = kinds.First(k => k.Id == kind).About;
        quality.Visibility = kind == "png" ? Visibility.Collapsed : Visibility.Visible;
        behind.Visibility = Holes.Value ? Visibility.Visible : Visibility.Collapsed;
        if (kind == "jpeg" && behind.Read()?["behind"]?.GetValue<string>() == "keep") behind.Set("behind", "white");
        else if (kind != "jpeg") behind.Set("behind", "keep");
    }

    Lazy<bool> Holes => holes ??= new(() =>
    {
        for (int i = 3; i < picture.Data.Length; i += 4)
            if (picture.Data[i] != 255) return true;
        return false;
    });
    Lazy<bool>? holes;

    void ShowSize()
    {
        bool all = actual.IsChecked != true;
        shown.Stretch = all ? Stretch.Uniform : Stretch.None;
        view.HorizontalScrollBarVisibility = view.VerticalScrollBarVisibility = all ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    }

    /// <summary>The three numbers follow each other, so the picture keeps its shape.</summary>
    void OnSize(string id)
    {
        // Only the box being changed counts. The others may hold something odd for a moment, such as 0.5% after the first digit.
        if (sizes.NumberIn(id) is not { } v || v <= 0)
        {
            Complain("Type a size of 1 pixel or more.");
            return;
        }
        double w = picture.Width, h = picture.Height;
        double scale = id switch { "width" => v / w, "height" => v / h, _ => v / 100 };
        if (id != "scale") sizes.Set("scale", Math.Round(scale * 100, 1));
        if (id != "width") sizes.Set("width", Math.Max(1.0, Math.Round(w * scale)));
        if (id != "height") sizes.Set("height", Math.Max(1.0, Math.Round(h * scale)));
        Soon();
    }

    void Complain(string text)
    {
        problem.Text = text;
        problem.Visibility = Visibility.Visible;
        rest.Stop();
        (file, made, export.IsEnabled) = (null, null, false);
        result.Text = "";
        detail.Text = "";
    }

    /// <summary>What is chosen now, or null (with the reason on screen).</summary>
    ExportSettings? Read()
    {
        if (sizes.NumberIn("width") is not { } wide || sizes.NumberIn("height") is not { } high || wide < 0.5 || high < 0.5)
        {
            Complain("Type a size of 1 pixel or more.");
            return null;
        }
        int q = 100;
        if (kind != "png")
        {
            if (quality.Read(Complain) is not { } v) return null;
            q = (int)Math.Round(v["quality"]!.GetValue<double>());
        }
        long w = (long)Math.Min(1e9, Math.Round(wide)), h = (long)Math.Min(1e9, Math.Round(high));
        if (ImageDocument.SizeProblem(w, h) is { } wrong)
        {
            Complain(char.ToUpperInvariant(wrong[0]) + wrong[1..] + ".");
            return null;
        }
        SKColor? color = !Holes.Value ? null : behind.Read()!["behind"]!.GetValue<string>() switch { "white" => SKColors.White, "black" => SKColors.Black, _ => kind == "jpeg" ? SKColors.White : null };
        return new ExportSettings(kind, q, (int)w, (int)h, color);
    }

    void Soon()
    {
        if (export is null) return; // the window is still being made
        problem.Visibility = Visibility.Collapsed;
        export.IsEnabled = false;
        result.Text = "...";
        rest.Stop();
        rest.Start();
    }

    async void Make()
    {
        if (working || Read() is not { } how) return;
        working = true;
        byte[]? bytes = null;
        BitmapSource? seen = null;
        string? wrong = null;
        try
        {
            (bytes, seen) = await Task.Run(() =>
            {
                byte[] b = how.Write(picture);
                return (b, (BitmapSource)PictureClipboard.ToBitmap(ImageFiles.Decode(b))); // the file itself, so what you see is what others get
            });
        }
        catch (Exception e) when (e is CommandException or OutOfMemoryException or ArgumentException)
        {
            wrong = e is OutOfMemoryException ? "There isn't enough free memory for this size." : e.Message;
        }
        working = false;
        if (!IsLoaded && PresentationSource.FromVisual(this) is null) return;
        if (rest.IsEnabled) return; // something newer is about to start
        if (Read() is not { } now) return;
        if (now != how)
        {
            Soon();
            return;
        }
        if (wrong is not null)
        {
            Complain(wrong);
            return;
        }
        (made, file) = (how, bytes);
        shown.Source = seen;
        result.Text = ExportSettings.SizeText(bytes!.Length);
        detail.Text = $"{how.Width} x {how.Height} px";
        export.IsEnabled = true;
    }
}
