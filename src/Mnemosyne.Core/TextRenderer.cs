using System.Text;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Mnemosyne.Core;

/// <summary>Draws words: picks the font, places the letters properly, and borrows other fonts for letters it lacks.</summary>
public static class TextRenderer
{
    /// <summary>Common fonts, shown first in the font list.</summary>
    public static readonly string[] CommonFonts =
        ["Segoe UI", "Arial", "Georgia", "Times New Roman", "Verdana", "Trebuchet MS", "Courier New", "Impact", "Comic Sans MS", "Palatino Linotype"];

    static readonly Lazy<string[]> families = new(() =>
        SKFontManager.Default.FontFamilies.Where(f => !string.IsNullOrWhiteSpace(f) && f[0] != '@').Distinct().OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToArray());

    /// <summary>Every font installed on this computer.</summary>
    public static IReadOnlyList<string> InstalledFonts => families.Value;

    static readonly Dictionary<(string, bool, bool), SKTypeface> faces = [];
    static readonly Dictionary<SKTypeface, SKShaper> shapers = [];
    static readonly object gate = new();

    static SKTypeface Face(string family, bool bold, bool italic)
    {
        if (faces.TryGetValue((family, bold, italic), out var face)) return face;
        var style = new SKFontStyle(bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        string wanted = family.ToLowerInvariant() switch
        {
            "serif" => "Times New Roman",
            "sans-serif" or "system-ui" => "Segoe UI",
            "monospace" => "Consolas",
            "cursive" => "Comic Sans MS",
            "fantasy" => "Impact",
            _ => family,
        };
        face = SKFontManager.Default.MatchFamily(wanted, style) ?? SKFontManager.Default.MatchFamily("Arial", style) ?? SKTypeface.Default;
        faces[(family, bold, italic)] = face;
        return face;
    }

    static readonly Dictionary<SKTypeface, SKFont> probes = [];

    static bool Has(SKTypeface face, int character)
    {
        if (!probes.TryGetValue(face, out var font)) probes[face] = font = new SKFont(face);
        return font.GetGlyph(character) != 0;
    }

    static SKFont MakeFont(SKTypeface face, float size, bool bold, bool italic, bool upright = true) => new(face, size)
    {
        Edging = SKFontEdging.Antialias,
        Subpixel = true,
        // Letters standing straight line up with the pixel rows, so they look crisp; turned ones must not.
        Hinting = upright ? SKFontHinting.Slight : SKFontHinting.None,
        LinearMetrics = true,
        // Fonts without a bold or italic version get a drawn one.
        Embolden = bold && face.FontWeight < 600,
        SkewX = italic && !face.IsItalic ? -0.25f : 0,
    };

    /// <summary>Splits a line into pieces that one font can draw.</summary>
    static List<(string Text, SKTypeface Face)> Runs(string line, SKTypeface main)
    {
        var runs = new List<(string, SKTypeface)>();
        var current = new StringBuilder();
        SKTypeface? face = null;
        foreach (var rune in line.EnumerateRunes())
        {
            SKTypeface use;
            bool joins = rune.Value is 0x200D or (>= 0xFE00 and <= 0xFE0F) or (>= 0x1F3FB and <= 0x1F3FF) || Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.NonSpacingMark;
            if (joins && face is not null) use = face;
            else if (Has(main, rune.Value) || Rune.IsControl(rune)) use = main;
            else if (face is not null && face != main && Has(face, rune.Value)) use = face;
            else use = SKFontManager.Default.MatchCharacter(main.FamilyName, main.FontStyle, null, rune.Value) ?? main;
            if (face is not null && use != face)
            {
                runs.Add((current.ToString(), face));
                current.Clear();
            }
            face = use;
            current.Append(rune.ToString());
        }
        if (face is not null) runs.Add((current.ToString(), face));
        return runs;
    }

    static List<(SKTextBlob? Blob, float X)> Shape(string line, SKTypeface main, float size, bool bold, bool italic, out float width, bool upright = true)
    {
        var parts = new List<(SKTextBlob?, float)>();
        width = 0;
        foreach (var (text, face) in Runs(line, main))
        {
            using var font = MakeFont(face, size, bold, italic, upright);
            if (!shapers.TryGetValue(face, out var shaper)) shapers[face] = shaper = new SKShaper(face);
            var shaped = shaper.Shape(text, font);
            using var builder = new SKTextBlobBuilder();
            if (shaped.Codepoints.Length > 0)
            {
                var glyphs = new ushort[shaped.Codepoints.Length];
                for (int i = 0; i < glyphs.Length; i++) glyphs[i] = (ushort)shaped.Codepoints[i];
                builder.AddPositionedRun(glyphs, font, shaped.Points);
            }
            parts.Add((builder.Build(), width));
            width += shaped.Width;
        }
        return parts;
    }

    /// <summary>Draws one line with its baseline at y. The outline (if any) goes behind the letters.</summary>
    public static void DrawLine(SKCanvas canvas, string line, double x, double y, double size, string font, bool bold, bool italic, string align, SKColor color, SKColor? outline, double outlineWidth, double opacity = 1)
    {
        lock (gate)
        {
            var parts = Shape(line, Face(font, bold, italic), (float)size, bold, italic, out float width, canvas.TotalMatrix.SkewX == 0);
            float left = (float)x - (align == "center" ? width / 2 : align == "right" ? width : 0);
            using var paint = new SKPaint { IsAntialias = true, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round };
            if (outline is { } o)
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = (float)outlineWidth;
                paint.Color = o.WithAlpha((byte)Math.Round(o.Alpha * opacity));
                foreach (var (blob, dx) in parts) if (blob is not null) canvas.DrawText(blob, left + dx, (float)y, paint);
            }
            paint.Style = SKPaintStyle.Fill;
            paint.Color = color.WithAlpha((byte)Math.Round(color.Alpha * opacity));
            foreach (var (blob, dx) in parts)
            {
                if (blob is null) continue;
                canvas.DrawText(blob, left + dx, (float)y, paint);
                blob.Dispose();
            }
        }
    }

    /// <summary>
    /// From the top of the letter box to the baseline, where the box is exactly as tall as the font size.
    /// Mnemosyne 1.x measured it this way, so text in old projects stays in the same place.
    /// </summary>
    public static double Ascent(string font, bool bold, bool italic, double size)
    {
        var face = Face(font, bold, italic);
        // The designer's own letter height from the font file ("typographic" ascender and descender).
        if (face.TryGetTableData(0x4F532F32, out byte[]? os2) && os2 is { Length: >= 72 })
        {
            double up = (short)(os2[68] << 8 | os2[69]), down = -(short)(os2[70] << 8 | os2[71]);
            if (up > 0 && up + down > 0) return up / (up + down) * size;
        }
        using var f = MakeFont(face, (float)size, bold, italic);
        var m = f.Metrics;
        double height = m.Descent - m.Ascent;
        return height <= 0 ? size : -m.Ascent / height * size;
    }

    static string[] Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    /// <summary>The rectangle the text covers, in image pixels.</summary>
    public static (double X, double Y, double Width, double Height) Box(TextSettings t)
    {
        lock (gate)
        {
            var lines = Lines(t.Text);
            float width = 1;
            foreach (var line in lines)
            {
                var parts = Shape(line, Face(t.Font, t.Bold, t.Italic), (float)t.Size, t.Bold, t.Italic, out float w);
                foreach (var (blob, _) in parts) blob?.Dispose();
                width = Math.Max(width, w);
            }
            double left = t.Align == "center" ? t.X - width / 2 : t.Align == "right" ? t.X - width : t.X;
            return (left, t.Y, width, lines.Length * t.Size * t.LineHeight);
        }
    }

    public static void Draw(SKCanvas canvas, TextSettings t)
    {
        lock (gate)
        {
            double ascent = Ascent(t.Font, t.Bold, t.Italic, t.Size);
            SKColor? outline = t.Outline is { } o ? CssColor.Parse(o) : null;
            var lines = Lines(t.Text);
            for (int i = 0; i < lines.Length; i++)
                DrawLine(canvas, lines[i], t.X, t.Y + ascent + i * t.Size * t.LineHeight, t.Size, t.Font, t.Bold, t.Italic, t.Align, CssColor.Parse(t.Color), outline, t.OutlineWidth);
        }
    }

    /// <summary>Paints a text layer's words onto fresh pixels.</summary>
    public static Raster Render(TextSettings t, int width, int height)
    {
        var px = new Raster(width, height);
        px.Draw(c => Draw(c, t));
        return px;
    }
}
