namespace Mnemosyne.Core;

/// <summary>
/// A filter or adjustment with its settings filled in. The same object does the real change
/// and the live preview in its dialog.
/// </summary>
/// <param name="Pad">How many extra pixels around the area it needs to see.</param>
/// <param name="WholeLayer">True when it measures the whole layer first (Auto Tone).</param>
public sealed record PixelOp(string Label, int Pad, bool WholeLayer, Action<PixelBuffer> Run)
{
    public static readonly IReadOnlySet<string> Names = new HashSet<string>
    {
        "adjust_light_color", "adjust_brightness_contrast", "adjust_hue_saturation", "invert_colors", "desaturate", "adjust_levels", "adjust_curves", "auto_tone",
        "filter_gaussian_blur", "filter_motion_blur", "filter_sharpen", "filter_add_noise", "filter_pixelate", "filter_find_edges", "filter_emboss",
        "adjust_posterize", "adjust_threshold",
    };

    public static PixelOp Create(string name, Args a)
    {
        PixelOp Simple(string label, Action<PixelBuffer> run) => new(label, 0, false, run);
        switch (name)
        {
            case "adjust_light_color":
                return Simple("Light and Color", new LightColor(a.Num("exposure"), a.Num("contrast"), a.Num("highlights"), a.Num("shadows"), a.Num("warmth"), a.Num("tint"), a.Num("vibrance")).Run);
            case "adjust_brightness_contrast":
                return Simple("Brightness/Contrast", b => Adjust.BrightnessContrast(b, a.Num("brightness"), a.Num("contrast")));
            case "adjust_hue_saturation":
                return Simple("Hue/Saturation", b => Adjust.HueSaturation(b, a.Num("hue"), a.Num("saturation"), a.Num("lightness")));
            case "invert_colors":
                return Simple("Invert", Adjust.Invert);
            case "desaturate":
                return Simple("Desaturate", Adjust.Desaturate);
            case "adjust_levels":
            {
                if (a.Num("black") >= a.Num("white", 255)) throw new CommandException("the white point must be above the black point");
                var table = Adjust.LevelsTable(a.Num("black"), a.Num("white", 255), a.Num("gamma", 1), a.Num("output_black"), a.Num("output_white", 255));
                return Simple("Levels", b => Adjust.ApplyTable(b, table, a.Text("channel", "rgb")));
            }
            case "adjust_curves":
            {
                var table = Adjust.CurveTable(a.Points("points"));
                return Simple("Curves", b => Adjust.ApplyTable(b, table, a.Text("channel", "rgb")));
            }
            case "auto_tone":
                return new PixelOp("Auto Tone", 0, true, Adjust.AutoTone);
            case "filter_gaussian_blur":
            {
                double r = a.Num("radius");
                return new PixelOp("Gaussian Blur", (int)Math.Ceiling(r * 3 + 3), false, b => Filters.GaussianBlur(b, r * b.Scale));
            }
            case "filter_motion_blur":
            {
                double d = a.Num("distance");
                return new PixelOp("Motion Blur", (int)Math.Ceiling(d), false, b => Filters.MotionBlur(b, a.Num("angle"), d * b.Scale));
            }
            case "filter_sharpen":
            {
                double r = a.Num("radius", 1);
                return new PixelOp("Unsharp Mask", (int)Math.Ceiling(r * 3 + 3), false, b => Filters.UnsharpMask(b, a.Num("amount", 100), r * b.Scale, a.Num("threshold")));
            }
            case "filter_add_noise":
                return Simple("Add Noise", b => Filters.AddNoise(b, a.Num("amount", 10), a.Flag("monochrome")));
            case "filter_pixelate":
            {
                double size = a.Num("cell_size", 10);
                return new PixelOp("Mosaic", (int)Math.Ceiling(size) + 1, false, b => Filters.Pixelate(b, size));
            }
            case "filter_find_edges":
                return new PixelOp("Find Edges", 2, false, Filters.FindEdges);
            case "filter_emboss":
                return new PixelOp("Emboss", 2, false, Filters.Emboss);
            case "adjust_posterize":
                return Simple("Posterize", b => Adjust.Posterize(b, a.Num("levels", 4)));
            case "adjust_threshold":
                return Simple("Threshold", b => Adjust.Threshold(b, a.Num("level", 128)));
            default:
                throw new CommandException($"there is no command called \"{name}\"");
        }
    }
}
