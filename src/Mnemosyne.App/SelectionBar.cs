using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Mnemosyne.Core;

namespace Mnemosyne.App;

/// <summary>A small bar over the picture with what people do most with something they have just selected.</summary>
public sealed partial class MainWindow
{
    FrameworkElement selectionBar = null!;

    FrameworkElement MakeSelectionBar()
    {
        Button Step(string id, string words, string tip, System.Windows.Media.Geometry icon) =>
            new Button { Style = Ui.Style("ChipBtn"), Margin = new Thickness(0, 0, 4, 0), Focusable = false, Content = Ui.Line(Icons.Paint(icon, "Link", 14), Ui.Words(words).Margin(6)) }.Named("bar-" + id, words, tip).On(() => Do(id));
        var close = Ui.IconButton("bar-close", "Hide this bar", "Hide this bar. View > Selection Bar brings it back.", Icons.Close, ToggleSelectionBar, 10);
        close.Focusable = false;
        var box = new Border
        {
            Style = Ui.Style("FloatBox"), Padding = new Thickness(6),
            Child = Ui.Line(
                Step("edit.remove", "Remove", "Make this disappear and fill the place with what is around it (Shift+Delete)", Icons.Tools["heal"]),
                Step("select.edge", "Edge", "Make this bigger, smaller, smoother or softer (Ctrl+Alt+R)", Icons.Sliders),
                Step("layer.viaCopy", "To new layer", "Put a copy of this on a layer of its own (Ctrl+J)", Icons.Copy),
                Step("select.inverse", "Invert", "Select everything else instead (Ctrl+Shift+I)", Icons.Swap),
                Step("select.none", "Deselect", "Select nothing (Ctrl+D)", Icons.Tools["marquee"]), close),
        };
        selectionBar = Ui.Table("Auto", "Auto", new Border { Style = Ui.Style("FloatShadow") }.At(), box.At()).Named("selection-bar", "What to do with the selection");
        (selectionBar.HorizontalAlignment, selectionBar.VerticalAlignment, selectionBar.Margin, selectionBar.Visibility) = (HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(8, 0, 8, 16), Visibility.Collapsed);
        selectionBar.Cursor = Cursors.Arrow;
        // Out of the way while the mouse draws, moves or selects something.
        View.PreviewMouseDown += (_, _) => selectionBar.Visibility = Visibility.Collapsed;
        View.PreviewMouseUp += (_, _) => Dispatcher.BeginInvoke(ShowSelectionBar);
        View.LostMouseCapture += (_, _) => Dispatcher.BeginInvoke(ShowSelectionBar);
        Editor.Changed += (change, _) =>
        {
            if ((change & (Change.Selection | Change.Document | Change.Size)) != 0) ShowSelectionBar();
        };
        workspace.SizeChanged += (_, _) => ShowSelectionBar();
        return selectionBar;
    }

    /// <summary>Only when there is something selected, room for it, and no other work on the picture that needs the place.</summary>
    void ShowSelectionBar()
    {
        bool show = store.Current.SelectionBar && !alone && Editor.Doc?.Selection is not null && !View.Dragging && View.Instead is null && transform?.Active != true && workspace.ActualWidth >= 550;
        if (show == (selectionBar.Visibility == Visibility.Visible)) return;
        selectionBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) Motion.FadeIn(selectionBar);
    }

    /// <summary>Grow, shrink, smooth and soften in one window. The outline on the picture follows the sliders.</summary>
    void SelectionEdgeWindow()
    {
        if (!Ready()) return;
        if (Editor.Doc!.Selection is not { } was)
        {
            Status("Select something first.");
            return;
        }
        (double Smooth, double Grow, double Soften)? wanted = null;
        bool working = false, open = true;
        static (double, double, double) Read(JsonObject v) => (v["smooth"]!.GetValue<double>(), v["grow"]!.GetValue<double>(), v["soften"]!.GetValue<double>());
        async void Follow()
        {
            if (working) return; // it goes on with the newest settings when it is done
            working = true;
            while (open && wanted is { } w)
            {
                wanted = null;
                var next = await Task.Run(() => Selection.From(SelectionEdge.Change(was.Mask, w.Smooth, w.Grow, w.Soften)));
                if (open) View.Overlay.Trial = next ?? was;
            }
            working = false;
        }
        NumberField Slider(string id, string label, double min, double max) => new(id, label, min, max, 0, 1, Slide: true);
        var form = new Form(this, "Selection Edge", [Slider("grow", "Grow or shrink (px)", -100, 100), Slider("smooth", "Smooth (px)", 0, 100), Slider("soften", "Soften (px)", 0, 100)], canReset: true)
        {
            OnChange = (v, _) =>
            {
                wanted = Read(v);
                Follow();
            },
        };
        PlaceBeside(form);
        var result = form.Ask();
        open = false;
        if (result is null) View.Overlay.Trial = null;
        else _ = Apply(result);

        async Task Apply(JsonObject v)
        {
            await Run("change_selection", v);
            View.Overlay.Trial = null; // only now, so the outline doesn't jump back for a moment
        }
    }

    void ToggleSelectionBar()
    {
        store.Update(s => s with { SelectionBar = !s.SelectionBar });
        ShowSelectionBar();
        Status(store.Current.SelectionBar ? "The bar comes back whenever something is selected." : "The bar stays hidden. View > Selection Bar brings it back.");
    }
}
