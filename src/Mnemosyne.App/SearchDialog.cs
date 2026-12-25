using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mnemosyne.Core;

namespace Mnemosyne.App;

/// <summary>Something the search can find. Why says what is missing when it can't be used now.</summary>
public sealed record Findable(string Id, string Name, string Where, string Keys, string? Why, Geometry? Icon = null, string Also = "");

/// <summary>One box to find every command and tool. Enter does the first one.</summary>
public sealed class SearchDialog : Dialog
{
    readonly IReadOnlyList<Findable> all;
    readonly IReadOnlyList<string> first;
    readonly TextBox box = new TextBox { Height = 40, FontSize = 15, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center, Tag = "What do you want to do?" }.Named("search-box", "What do you want to do?");
    readonly ListBox list = new ListBox { Height = 310, BorderThickness = default, Background = Brushes.Transparent, Focusable = false }.Named("search-list", "What was found");
    readonly TextBlock heading = Ui.Words("", "Help");

    /// <summary>What was chosen, or null.</summary>
    public string? Chosen { get; private set; }
    public string Typed => box.Text.Trim();

    /// <summary>The name of the line that hands the words to the AI Assistant.</summary>
    public const string AskAi = "ask-ai";

    /// <param name="first">What to show before anything is typed: what was used last, then things many people look for.</param>
    public SearchDialog(Window owner, IReadOnlyList<Findable> all, IReadOnlyList<string> first) : base(owner, "Search", 560)
    {
        (this.all, this.first) = (all, first);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        Body.Child = Ui.Column(box, heading.Margin(2, 12, 0, 6), list);
        AddLeft(Ui.Words("Enter does it. Up and Down choose. Esc closes.", "Help"));
        box.TextChanged += (_, _) => Fill();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Down or Key.Up) Step(e.Key == Key.Down ? 1 : -1);
            else if (e.Key == Key.Enter) Choose();
            else return;
            e.Handled = true;
        };
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is ListBoxItem { IsEnabled: true }) Choose();
        };
        Loaded += (_, _) => box.Focus();
        Fill();
    }

    void Fill()
    {
        list.Items.Clear();
        string typed = Typed;
        heading.Text = typed.Length == 0 ? "Used last, and often looked for" : "";
        var found = typed.Length == 0
            ? first.Distinct().Select(id => all.FirstOrDefault(f => f.Id == id)).OfType<Findable>().OrderBy(f => f.Why is not null).Take(7)
            : all.Select(f => (Item: f, Score: Finder.Score(typed, f.Name, f.Where + " " + f.Also))).Where(x => x.Score > 0).OrderBy(x => x.Item.Why is not null).ThenByDescending(x => x.Score).Take(6).Select(x => x.Item);
        foreach (var f in found) list.Items.Add(Row(f));
        if (typed.Length > 0)
        {
            heading.Text = list.Items.Count switch { 0 => "No command has that name", 1 => "1 command", var n => $"{n} commands" };
            list.Items.Add(Row(new Findable(AskAi, $"Ask the AI: \"{typed}\"", "Puts your words in the AI Assistant", "", null, Icons.Spark)));
        }
        list.SelectedIndex = -1;
        Step(1);
    }

    static ListBoxItem Row(Findable f)
    {
        bool ai = f.Id == AskAi;
        var icon = f.Icon is null ? new Border() : ai ? Icons.Paint(f.Icon, "Ember", 18) : Icons.Paint(f.Icon, "Dim", 18);
        icon.VerticalAlignment = VerticalAlignment.Center;
        var name = Ui.Words(f.Name);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.TextWrapping = TextWrapping.NoWrap;
        var right = Ui.Words(f.Why ?? f.Keys, color: f.Why is null ? "Link" : "Dim").Margin(10, 0, 4);
        right.VerticalAlignment = VerticalAlignment.Center;
        var row = Ui.Table("30 * Auto", "Auto", icon.At(), Ui.Column(name, Ui.Words(f.Where, "Help")).At(0, 1), right.At(0, 2));
        if (f.Why is not null) row.Opacity = 0.75;
        var item = new ListBoxItem { Content = row, Tag = f, IsEnabled = f.Why is null, Focusable = false }.Named("found-" + f.Id, f.Name);
        AutomationProperties.SetHelpText(item, f.Why ?? f.Where);
        return item;
    }

    void Step(int by)
    {
        for (int i = list.SelectedIndex + by; i >= 0 && i < list.Items.Count; i += by)
        {
            if (!((ListBoxItem)list.Items[i]).IsEnabled) continue;
            list.SelectedIndex = i;
            list.ScrollIntoView(list.Items[i]);
            AutomationProperties.SetItemStatus(box, ((Findable)((ListBoxItem)list.Items[i]).Tag).Name);
            return;
        }
    }

    void Choose()
    {
        if (list.SelectedItem is not ListBoxItem { Tag: Findable f }) return;
        Chosen = f.Id;
        Close();
    }
}
