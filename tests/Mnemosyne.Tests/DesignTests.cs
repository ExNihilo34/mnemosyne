using System.Globalization;
using System.Text.RegularExpressions;

namespace Mnemosyne.Tests;

/// <summary>Guards the promises in DESIGN.md that can be measured.</summary>
public class DesignTests
{
    static readonly string root = FindRoot();
    static readonly Dictionary<string, string> looks = new[] { "Night", "Day" }.ToDictionary(n => n, n => File.ReadAllText(Path.Combine(root, "src", "Mnemosyne.App", n + ".xaml")));

    static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "DESIGN.md"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("The project folder was not found");
    }

    /// <summary>All colors of a brush: one, or every step of a gradient.</summary>
    static string[] Colors(string look, string name)
    {
        string theme = looks[look];
        var one = Regex.Match(theme, $"<SolidColorBrush x:Key=\"{name}\" Color=\"#([0-9A-F]{{6}})\"");
        if (one.Success) return [one.Groups[1].Value];
        var many = Regex.Match(theme, $"<LinearGradientBrush x:Key=\"{name}\".*?</LinearGradientBrush>", RegexOptions.Singleline);
        Assert.True(many.Success, name + " is not in " + look);
        return [.. Regex.Matches(many.Value, "Color=\"#([0-9A-F]{6})\"").Select(m => m.Groups[1].Value)];
    }

    static double Light(string color)
    {
        double Part(int at)
        {
            double v = int.Parse(color.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Part(0) + 0.7152 * Part(2) + 0.0722 * Part(4);
    }

    /// <summary>The contrast as the accessibility guidelines (WCAG 2) measure it.</summary>
    static double Contrast(string a, string b)
    {
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    [Theory]
    [InlineData("Text", "App,Panel,Bar,Raised,Input,Hover,Press,Chosen")]
    [InlineData("Dim", "App,Panel,Bar,Raised,Input,Workspace")]
    [InlineData("Link", "Panel,Input,Raised,Chosen")]
    [InlineData("Danger", "App,Panel,Bar")]
    [InlineData("Good", "App,Panel")]
    [InlineData("Gold", "App,Panel")]
    [InlineData("Light", "Accent,AccentGlow,EmberDeep")]
    public void Words_are_easy_to_read(string words, string behind)
    {
        foreach (string look in looks.Keys)
            foreach (string b in behind.Split(','))
                foreach (string back in Colors(look, b))
                    foreach (string front in Colors(look, words))
                        Assert.True(Contrast(front, back) >= 4.5, $"{look}: {words} on {b} (#{front} on #{back}) has a contrast of {Contrast(front, back):0.00}; it must be 4.5 or more");
    }

    [Fact]
    public void The_area_around_a_picture_has_no_tint()
    {
        foreach (string look in looks.Keys)
        {
            string gray = Colors(look, "Workspace").Single();
            Assert.Equal(gray[..2], gray[2..4]);
            Assert.Equal(gray[..2], gray[4..]);
        }
    }

    /// <summary>What you need to see to find a control: boxes to type in, chosen things, the AI sign.</summary>
    [Theory]
    [InlineData("InputLine", "Panel,Input")]
    [InlineData("ChosenLine", "Panel")]
    [InlineData("Ember", "Panel")]
    [InlineData("Accent", "Panel")]
    public void Day_shows_where_things_are(string mark, string behind)
    {
        foreach (string b in behind.Split(','))
            foreach (string back in Colors("Day", b))
                foreach (string front in Colors("Day", mark))
                    Assert.True(Contrast(front, back) >= 3, $"{mark} on {b} has a contrast of {Contrast(front, back):0.00}; it must be 3 or more");
    }

    [Fact]
    public void Both_looks_have_the_same_colors_and_nothing_asks_for_another()
    {
        static HashSet<string> Names(string xaml) => [.. Regex.Matches(xaml, "x:Key=\"(\\w+)\"").Select(m => m.Groups[1].Value)];
        var colors = Names(looks["Night"]);
        Assert.True(colors.SetEquals(Names(looks["Day"])));
        string styles = File.ReadAllText(Path.Combine(root, "src", "Mnemosyne.App", "Theme.xaml"));
        var all = colors.Union(Names(styles)).ToHashSet();
        foreach (Match m in Regex.Matches(styles, "\\{StaticResource (\\w+)\\}")) Assert.Contains(m.Groups[1].Value, all);
        foreach (string file in Directory.GetFiles(Path.Combine(root, "src", "Mnemosyne.App"), "*.cs"))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), "Ui\\.Brush\\(\"(\\w+)\"\\)")) Assert.Contains(m.Groups[1].Value, colors);
    }
}
