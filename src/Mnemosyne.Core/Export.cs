using System.Globalization;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>How a copy of the picture is written for sharing.</summary>
/// <param name="Kind">png, jpeg or webp.</param>
/// <param name="Quality">1 to 100. PNG keeps everything and doesn't use it.</param>
/// <param name="Behind">What comes behind see-through parts. JPEG always needs it; for the others, null keeps them see-through.</param>
public sealed record ExportSettings(string Kind, int Quality, int Width, int Height, SKColor? Behind)
{
    public string Extension => Kind == "jpeg" ? "jpg" : Kind;

    /// <summary>The finished file. The picture itself is not changed.</summary>
    public byte[] Write(Raster picture)
    {
        if (ImageDocument.SizeProblem(Width, Height) is { } problem) throw new CommandException(problem);
        var px = picture.Width == Width && picture.Height == Height ? picture : Resample.Resize(picture, Width, Height);
        if (Behind is { } color || Kind == "jpeg") px = On(px, Behind ?? SKColors.White);
        return Kind switch
        {
            "jpeg" => ImageFiles.EncodeJpeg(px, Quality),
            "webp" => ImageFiles.EncodeWebp(px, Quality),
            _ => ImageFiles.EncodePng(px),
        };
    }

    static Raster On(Raster px, SKColor color)
    {
        var solid = new Raster(px.Width, px.Height);
        solid.Draw(c =>
        {
            c.Clear(color);
            using var img = px.AsImage();
            c.DrawImage(img, 0, 0, SKSamplingOptions.Default);
        });
        return solid;
    }

    /// <summary>A file size in the words people use.</summary>
    public static string SizeText(long bytes) => bytes switch
    {
        < 1000 => $"{bytes} bytes",
        < 1_000_000 => $"{Math.Max(1, Math.Round(bytes / 1000.0)).ToString(CultureInfo.InvariantCulture)} KB",
        _ => $"{(bytes / 1e6).ToString("0.0", CultureInfo.InvariantCulture)} MB",
    };
}
