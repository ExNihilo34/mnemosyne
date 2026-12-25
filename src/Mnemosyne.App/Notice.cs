using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Mnemosyne.App;

/// <summary>
/// A small card in the corner of the picture that says what was just done and offers the next step.
/// It goes away by itself, or as soon as you go on working. The status bar says the same, so nothing is missed.
/// </summary>
public sealed class Notice : Grid
{
    readonly DispatcherTimer time = new() { Interval = TimeSpan.FromSeconds(10) };
    readonly TextBlock title = Ui.Words("", bold: true), more = Ui.Words("", size: 12, color: "Dim");
    readonly Button next = new();
    Action? work;

    /// <summary>The keys were on this card when it went away, so they need another place to go.</summary>
    public event Action? LostKeys;

    public Notice()
    {
        (HorizontalAlignment, VerticalAlignment, Margin, MaxWidth, Visibility) = (HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(16), 380, Visibility.Collapsed);
        foreach (var t in new[] { title, more }) (t.TextWrapping, t.TextTrimming) = (TextWrapping.Wrap, TextTrimming.CharacterEllipsis);
        title.MaxHeight = 40;
        next.Named("notice-next").On(() =>
        {
            var todo = work;
            Hide();
            todo?.Invoke();
        });
        next.HorizontalAlignment = HorizontalAlignment.Left;
        var close = Ui.IconButton("notice-close", "Close this message", "Close", Icons.Close, Hide, 11);
        close.VerticalAlignment = VerticalAlignment.Top;
        var mark = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Ui.Brush("Input"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0),
            Child = Icons.Paint(Icons.Done, "Good", 15),
        };
        Children.Add(new Border { Style = Ui.Style("FloatShadow") });
        Children.Add(new Border
        {
            Style = Ui.Style("FloatBox"), Padding = new Thickness(14, 13, 9, 14),
            Child = Ui.Table("Auto * Auto", "Auto", mark.At(), Ui.Column(title, more.Margin(0, 3), next.Margin(0, 11)).At(0, 1), close.At(0, 2)),
        });
        this.Named("notice");
        AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite);
        time.Tick += (_, _) =>
        {
            if (!IsMouseOver && !IsKeyboardFocusWithin) Hide(); // never while someone is reading or using it
        };
    }

    public void Show(string what, string? about, string button, Action then)
    {
        (title.Text, more.Text, next.Content, work) = (what, about ?? "", button, then);
        more.Visibility = about is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(next, button);
        AutomationProperties.SetName(this, about is null ? what : $"{what}. {about}");
        Visibility = Visibility.Visible;
        Motion.FadeIn(this);
        time.Stop();
        time.Start();
    }

    public void Hide()
    {
        time.Stop();
        work = null;
        bool keys = IsKeyboardFocusWithin;
        Visibility = Visibility.Collapsed;
        if (keys) LostKeys?.Invoke();
    }
}
