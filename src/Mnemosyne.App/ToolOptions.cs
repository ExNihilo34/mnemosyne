using Mnemosyne.Core;
using SkiaSharp;

namespace Mnemosyne.App;

/// <summary>The foreground (painting) and background colors.</summary>
public sealed class Palette
{
    public string Foreground { get; private set; } = "#000000";
    public string Background { get; private set; } = "#ffffff";
    public event Action? Changed;

    public void Set(string? foreground = null, string? background = null)
    {
        Foreground = foreground ?? Foreground;
        Background = background ?? Background;
        Changed?.Invoke();
    }

    public void Swap() => Set(Background, Foreground);
    public void Reset() => Set("#000000", "#ffffff");
}

/// <summary>A setting shown in the bar above the picture.</summary>
public abstract record Option(string Label);

public sealed record SliderOption(string Label, double Min, double Max, double Step, Func<double> Get, Action<double> Set, Func<double, string> Format, bool Curved = false, double? Home = null) : Option(Label);

public sealed record CheckOption(string Label, Func<bool> Get, Action<bool> Set, string? Tip = null) : Option(Label);

public sealed record ChoiceOption(string Label, IReadOnlyList<(string Id, string Name)> Choices, Func<string> Get, Action<string> Set, double Width = 0, bool Fonts = false) : Option(Label);

public sealed record ButtonOption(string Label, Action Click, bool Primary = false, string? Tip = null, System.Windows.Media.Geometry? Icon = null) : Option(Label);

public sealed class BrushOptions(double size)
{
    public double Size = size, Hardness = 0.8, Opacity = 1;

    /// <summary>One step of the [ and ] keys: small brushes change slowly, big ones quickly.</summary>
    public void Step(bool bigger)
    {
        double step = Size < 10 ? 1 : Size < 50 ? 5 : Size < 100 ? 10 : 25;
        Size = Math.Clamp(Math.Round(Size + (bigger ? step : -step)), 1, 500);
    }

    public SliderOption SizeOption => new("Size", 1, 500, 1, () => Size, v => Size = v, v => $"{v:0} px", Curved: true);

    public IReadOnlyList<Option> List() =>
    [
        SizeOption,
        new SliderOption("Hardness", 0, 1, 0.01, () => Hardness, v => Hardness = v, v => $"{v * 100:0}%"),
        new SliderOption("Opacity", 0.01, 1, 0.01, () => Opacity, v => Opacity = v, v => $"{v * 100:0}%", Home: 1),
    ];

    public Option HardnessOption => List()[1];
}

public sealed class ToolSettings
{
    public readonly BrushOptions Brush = new(20), Eraser = new(40), Clone = new(40), Heal = new(40), Retouch = new(80) { Hardness = 0, Opacity = 0.4 };
    public string RetouchEffect = "lighten";

    // Move and Free Transform
    public bool Snap = true, PickLayer;

    // Selection tools
    public string SelectShape = "rectangle";
    public double Feather, WandTolerance = 32;
    public bool WandContiguous = true, WandAllLayers;

    // Shape
    public string Shape = "rectangle";
    public bool Fill = true, Stroke;
    public double StrokeWidth = 4, Radius = 20;

    // Type
    public string Font = "Segoe UI", Align = "left";
    public double TextSize = 48;
    public bool Bold, Italic;

    // Gradient
    public string GradientType = "linear";
    public bool GradientToTransparent;

    // Paint Bucket
    public double BucketTolerance = 32;
    public bool BucketContiguous = true, BucketAllLayers;
}
