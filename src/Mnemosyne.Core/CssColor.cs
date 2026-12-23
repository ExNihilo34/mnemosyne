using System.Globalization;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>Reads colors written the way web pages write them: #f80, rgb(255,136,0), hsl(30 100% 50%), skyblue.</summary>
public static class CssColor
{
    public static bool TryParse(string? text, out SKColor color)
    {
        color = SKColors.Black;
        if (string.IsNullOrWhiteSpace(text) || text.Length >= 64) return false;
        text = text.Trim().ToLowerInvariant();
        if (text[0] == '#') return TryHex(text.AsSpan(1), out color);
        if (text == "transparent")
        {
            color = new SKColor(0, 0, 0, 0);
            return true;
        }
        int open = text.IndexOf('(');
        if (open > 0 && text[^1] == ')') return TryFunction(text[..open].Trim(), text[(open + 1)..^1], out color);
        if (Names.TryGetValue(text, out uint rgb))
        {
            color = new SKColor(0xFF000000 | rgb);
            return true;
        }
        return false;
    }

    public static SKColor Parse(string? text, string fallback = "#000000") =>
        TryParse(text, out var c) ? c : TryParse(fallback, out c) ? c : SKColors.Black;

    public static string ToHex(byte r, byte g, byte b) => $"#{r:x2}{g:x2}{b:x2}";
    public static string ToHex(SKColor c) => ToHex(c.Red, c.Green, c.Blue);

    static bool TryHex(ReadOnlySpan<char> hex, out SKColor color)
    {
        color = SKColors.Black;
        if (hex.Length is not (3 or 4 or 6 or 8)) return false;
        Span<byte> v = [0, 0, 0, 255];
        bool shortForm = hex.Length <= 4;
        int parts = shortForm ? hex.Length : hex.Length / 2;
        for (int i = 0; i < parts; i++)
        {
            var piece = shortForm ? hex.Slice(i, 1) : hex.Slice(i * 2, 2);
            if (!byte.TryParse(piece, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte b)) return false;
            v[i] = shortForm ? (byte)(b * 17) : b;
        }
        color = new SKColor(v[0], v[1], v[2], v[3]);
        return true;
    }

    static bool TryFunction(string name, string inside, out SKColor color)
    {
        color = SKColors.Black;
        var parts = inside.Replace('/', ' ').Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is not (3 or 4)) return false;
        double alpha = 1;
        if (parts.Length == 4 && !TryNumber(parts[3], 1, out alpha)) return false;
        alpha = Math.Clamp(alpha, 0, 1);
        byte a = (byte)Math.Round(alpha * 255);
        if (name is "rgb" or "rgba")
        {
            if (!TryNumber(parts[0], 255, out double r) || !TryNumber(parts[1], 255, out double g) || !TryNumber(parts[2], 255, out double b)) return false;
            color = new SKColor(Byte(r), Byte(g), Byte(b), a);
            return true;
        }
        if (name is "hsl" or "hsla")
        {
            if (!TryNumber(parts[0].Replace("deg", ""), 360, out double h) || !TryNumber(parts[1], 1, out double s) || !TryNumber(parts[2], 1, out double l)) return false;
            if (!parts[1].EndsWith('%')) s /= 100;
            if (!parts[2].EndsWith('%')) l /= 100;
            h = ((h % 360) + 360) % 360 / 360;
            s = Math.Clamp(s, 0, 1);
            l = Math.Clamp(l, 0, 1);
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            color = new SKColor(Byte(Adjust.Hue(p, q, h + 1.0 / 3) * 255), Byte(Adjust.Hue(p, q, h) * 255), Byte(Adjust.Hue(p, q, h - 1.0 / 3) * 255), a);
            return true;
        }
        return false;
    }

    static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v, MidpointRounding.AwayFromZero), 0, 255);

    static bool TryNumber(string s, double percentOf, out double v)
    {
        bool pct = s.EndsWith('%');
        if (!double.TryParse(pct ? s[..^1] : s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || !double.IsFinite(v)) return false;
        if (pct) v = v / 100 * percentOf;
        return true;
    }

    static readonly Dictionary<string, uint> Names = Build(
        "aliceblue f0f8ff antiquewhite faebd7 aqua 00ffff aquamarine 7fffd4 azure f0ffff beige f5f5dc bisque ffe4c4 black 000000 blanchedalmond ffebcd blue 0000ff blueviolet 8a2be2 brown a52a2a burlywood deb887 cadetblue 5f9ea0 chartreuse 7fff00 chocolate d2691e coral ff7f50 cornflowerblue 6495ed cornsilk fff8dc crimson dc143c cyan 00ffff darkblue 00008b darkcyan 008b8b darkgoldenrod b8860b darkgray a9a9a9 darkgreen 006400 darkgrey a9a9a9 darkkhaki bdb76b darkmagenta 8b008b darkolivegreen 556b2f darkorange ff8c00 darkorchid 9932cc darkred 8b0000 darksalmon e9967a darkseagreen 8fbc8f darkslateblue 483d8b darkslategray 2f4f4f darkslategrey 2f4f4f darkturquoise 00ced1 darkviolet 9400d3 deeppink ff1493 deepskyblue 00bfff dimgray 696969 dimgrey 696969 dodgerblue 1e90ff firebrick b22222 floralwhite fffaf0 forestgreen 228b22 fuchsia ff00ff gainsboro dcdcdc ghostwhite f8f8ff gold ffd700 goldenrod daa520 gray 808080 green 008000 greenyellow adff2f grey 808080 honeydew f0fff0 hotpink ff69b4 indianred cd5c5c indigo 4b0082 ivory fffff0 khaki f0e68c lavender e6e6fa lavenderblush fff0f5 lawngreen 7cfc00 lemonchiffon fffacd lightblue add8e6 lightcoral f08080 lightcyan e0ffff lightgoldenrodyellow fafad2 lightgray d3d3d3 lightgreen 90ee90 lightgrey d3d3d3 lightpink ffb6c1 lightsalmon ffa07a lightseagreen 20b2aa lightskyblue 87cefa lightslategray 778899 lightslategrey 778899 lightsteelblue b0c4de lightyellow ffffe0 lime 00ff00 limegreen 32cd32 linen faf0e6 magenta ff00ff maroon 800000 mediumaquamarine 66cdaa mediumblue 0000cd mediumorchid ba55d3 mediumpurple 9370db mediumseagreen 3cb371 mediumslateblue 7b68ee mediumspringgreen 00fa9a mediumturquoise 48d1cc mediumvioletred c71585 midnightblue 191970 mintcream f5fffa mistyrose ffe4e1 moccasin ffe4b5 navajowhite ffdead navy 000080 oldlace fdf5e6 olive 808000 olivedrab 6b8e23 orange ffa500 orangered ff4500 orchid da70d6 palegoldenrod eee8aa palegreen 98fb98 paleturquoise afeeee palevioletred db7093 papayawhip ffefd5 peachpuff ffdab9 peru cd853f pink ffc0cb plum dda0dd powderblue b0e0e6 purple 800080 rebeccapurple 663399 red ff0000 rosybrown bc8f8f royalblue 4169e1 saddlebrown 8b4513 salmon fa8072 sandybrown f4a460 seagreen 2e8b57 seashell fff5ee sienna a0522d silver c0c0c0 skyblue 87ceeb slateblue 6a5acd slategray 708090 slategrey 708090 snow fffafa springgreen 00ff7f steelblue 4682b4 tan d2b48c teal 008080 thistle d8bfd8 tomato ff6347 turquoise 40e0d0 violet ee82ee wheat f5deb3 white ffffff whitesmoke f5f5f5 yellow ffff00 yellowgreen 9acd32");

    static Dictionary<string, uint> Build(string list)
    {
        var words = list.Split(' ');
        var d = new Dictionary<string, uint>();
        for (int i = 0; i + 1 < words.Length; i += 2) d[words[i]] = Convert.ToUInt32(words[i + 1], 16);
        return d;
    }
}
