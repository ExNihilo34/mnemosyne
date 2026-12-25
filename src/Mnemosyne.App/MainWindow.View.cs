using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Mnemosyne.Core;

namespace Mnemosyne.App;

/// <summary>Looking at the picture: without the panels around it, and compared with how it was when it was opened.</summary>
public sealed partial class MainWindow
{
    readonly TextBlock pillText = Ui.Words("");
    readonly DispatcherTimer pillTime = new() { Interval = TimeSpan.FromSeconds(4) };
    Border pill = null!;
    UIElement[] around = []; // everything that goes away in "Only the Picture"
    bool alone;

    /// <summary>Words that float over the picture for a moment.</summary>
    Border MakePill()
    {
        pillTime.Tick += (_, _) => HidePill();
        return pill = new Border
        {
            Background = Ui.Brush("Raised"), BorderBrush = Ui.Brush("InputLine"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 7, 16, 8), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(20, 0, 20, 22), Visibility = Visibility.Collapsed, Child = pillText.Named("pill"),
        };
    }

    void ShowPill(string text, bool stay = false)
    {
        bool hidden = pill.Visibility != Visibility.Visible;
        pillText.Text = text;
        pill.Visibility = Visibility.Visible;
        if (hidden) Motion.FadeIn(pill);
        pillTime.Stop();
        if (!stay) pillTime.Start();
    }

    void HidePill()
    {
        pillTime.Stop();
        pill.Visibility = Visibility.Collapsed;
    }

    /// <summary>F: hides the panels, so there is nothing but the picture. All keys and the tool in hand keep working.</summary>
    void OnlyPicture()
    {
        if (!alone && Editor.Doc is null) return;
        alone = !alone;
        notice.Hide();
        foreach (var e in around) e.Visibility = alone ? Visibility.Collapsed : Visibility.Visible;
        ArrangeAround();
        ShowRulers();
        ShowSelectionBar();
        View.Focus(); // the keyboard may have been in a panel that is gone now
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => View.Fit(allowEnlarge: false));
        if (alone) ShowPill("Only the picture. Press F or Esc to bring everything back.");
        else
        {
            HidePill();
            Status("Everything is back. F shows only the picture.");
        }
    }

    // ---------- before and after ----------

    /// <summary>The picture as it was when it was opened, at most 3000 pixels wide or high. That is enough to compare, and takes little memory.</summary>
    Raster? original;

    void KeepOriginal() => original = Editor.Doc is { } d ? Editor.Small(d.Layers.Count, 3000) : null;

    void Compare(bool on)
    {
        if (on == View.Instead is not null) return;
        if (on && (original is null || View.Dragging || Editor.Busy)) return;
        View.Instead = on ? original : null;
        if (on) ShowPill("Before: how it was when you opened it", stay: true);
        else HidePill();
        ShowSelectionBar();
    }

    /// <summary>The button in the status bar shows the old picture for as long as it is held down.</summary>
    Button MakeCompareButton()
    {
        var b = Ui.IconButton("compare", "Compare with the original", "Hold down to see how the picture was when you opened it ( \\ )", Icons.Compare, () => { }, 13);
        b.PreviewMouseLeftButtonDown += (_, _) => Compare(true);
        b.LostMouseCapture += (_, _) => Compare(false);
        b.PreviewMouseLeftButtonUp += (_, _) => Compare(false);
        return b;
    }

    static bool IsCompareKey(Key key) => key is Key.OemPipe or Key.OemBackslash;
}
