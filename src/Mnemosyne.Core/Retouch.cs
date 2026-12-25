namespace Mnemosyne.Core;

/// <summary>What the Retouch Brush does to the spots it touches. Photoshop has a tool for each: Dodge, Burn, Sponge, Blur and Sharpen.</summary>
public enum RetouchKind { Lighten, Darken, Vivid, Fade, Soften, Sharpen }

/// <summary>Works out how pixels look with the full effect. A stroke mixes that in as far as the brush has covered them.</summary>
public static class Retouch
{
    // Curves instead of adding a number, so black stays black and white stays white.
    static readonly byte[] lighter = Curve(1 / 1.9), darker = Curve(1.9);

    static byte[] Curve(double power) => [.. Enumerable.Range(0, 256).Select(v => (byte)Math.Round(255 * Math.Pow(v / 255.0, power)))];

    /// <summary>How many pixels around a spot count.</summary>
    public static int Reach(RetouchKind kind, double size) => kind switch { RetouchKind.Soften => (int)Math.Ceiling(Radius(size) * 3 + 3), RetouchKind.Sharpen => 8, _ => 0 };

    /// <summary>A bigger brush softens more, because it is used on bigger things.</summary>
    static double Radius(double size) => Math.Clamp(size / 14, 1.5, 12);

    public static void Run(PixelBuffer img, RetouchKind kind, double size)
    {
        switch (kind)
        {
            case RetouchKind.Lighten: Adjust.ApplyTable(img, lighter); break;
            case RetouchKind.Darken: Adjust.ApplyTable(img, darker); break;
            case RetouchKind.Vivid: Adjust.HueSaturation(img, 0, 60, 0); break;
            case RetouchKind.Fade: Adjust.HueSaturation(img, 0, -100, 0); break;
            case RetouchKind.Soften: Filters.GaussianBlur(img, Radius(size)); break;
            default: Filters.UnsharpMask(img, 160, 1.4, 0); break;
        }
    }
}
