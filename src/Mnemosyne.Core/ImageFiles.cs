using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>Reads and writes picture files.</summary>
public static class ImageFiles
{
    public const long MaxImageBytes = 200L * 1024 * 1024;
    public static readonly string[] OpenExtensions = [".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".ico", ".psd", ".psb"];

    /// <summary>Opens a picture. Pictures that are too big are shrunk while reading; shrunk says so.</summary>
    public static Raster Decode(byte[] file, out bool shrunk)
    {
        shrunk = false;
        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data) ?? throw new CommandException("this file isn't a picture Mnemosyne can read, or it is damaged. Try another copy, or save it as PNG or JPG in the program it came from.");
        var size = codec.Info;
        if (size.Width < 1 || size.Height < 1) throw new CommandException("this picture is empty");
        if ((long)size.Width * size.Height > 400_000_000) throw new CommandException("this picture is too large to open (more than 400 megapixels)");
        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb());
        var raster = new Raster(size.Width, size.Height);
        var result = codec.GetPixels(info, raster.Pointer, raster.Stride, SKCodecOptions.Default);
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) throw new CommandException("this picture is damaged and could not be read. Try another copy of it.");
        raster = Upright(raster, codec.EncodedOrigin);
        if (ImageDocument.SizeProblem(raster.Width, raster.Height) is not null)
        {
            raster = FitLimits(raster);
            shrunk = true;
        }
        return raster;
    }

    public static Raster Decode(byte[] file) => Decode(file, out _);

    /// <summary>Makes a picture that is too big for Mnemosyne just small enough.</summary>
    public static Raster FitLimits(Raster px)
    {
        double s = Math.Min(ImageDocument.MaxSide / (double)Math.Max(px.Width, px.Height), Math.Sqrt(ImageDocument.MaxPixels / ((double)px.Width * px.Height)));
        return Resample.Resize(px, Math.Max(1, (int)(px.Width * s)), Math.Max(1, (int)(px.Height * s)));
    }

    /// <summary>Phones store photos sideways with a note saying how to turn them. This turns them.</summary>
    static Raster Upright(Raster px, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or 0) return px;
        bool swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int w = px.Width, h = px.Height;
        var result = new Raster(swap ? h : w, swap ? w : h, clear: false);
        Par.Rows(result.Height, (y0, y1) =>
        {
            var src = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(px.Data.AsSpan());
            for (int y = y0; y < y1; y++)
            {
                var row = result.Row(y);
                for (int x = 0; x < row.Length; x++)
                {
                    var (sx, sy) = origin switch
                    {
                        SKEncodedOrigin.TopRight => (w - 1 - x, y),
                        SKEncodedOrigin.BottomRight => (w - 1 - x, h - 1 - y),
                        SKEncodedOrigin.BottomLeft => (x, h - 1 - y),
                        SKEncodedOrigin.LeftTop => (y, x),
                        SKEncodedOrigin.RightTop => (y, h - 1 - x),
                        SKEncodedOrigin.RightBottom => (w - 1 - y, h - 1 - x),
                        _ => (w - 1 - y, x),
                    };
                    row[x] = src[sy * w + sx];
                }
            }
        });
        return result;
    }

    public static byte[] EncodePng(Raster px, int level = 6)
    {
        using var img = SKImage.FromPixels(px.Info.WithColorSpace(SKColorSpace.CreateSrgb()), px.Pointer, px.Stride);
        using var pix = img.PeekPixels();
        using var data = pix.Encode(new SKPngEncoderOptions(level <= 3 ? SKPngEncoderFilterFlags.Sub : SKPngEncoderFilterFlags.AllFilters, level))
            ?? throw new CommandException("the picture could not be written");
        GC.KeepAlive(px);
        return data.ToArray();
    }

    /// <summary>JPEG can't be see-through, so transparent parts become the given background (white, or a checkerboard).</summary>
    public static byte[] EncodeJpeg(Raster px, int quality, bool checker = false)
    {
        var solid = new Raster(px.Width, px.Height);
        solid.Draw(c =>
        {
            c.Clear(SKColors.White);
            if (checker) DrawChecker(c, px.Width, px.Height, 16);
            using var img = px.AsImage();
            c.DrawImage(img, 0, 0, SKSamplingOptions.Default);
        });
        using var result = SKImage.FromPixels(solid.Info.WithAlphaType(SKAlphaType.Opaque).WithColorSpace(SKColorSpace.CreateSrgb()), solid.Pointer, solid.Stride);
        using var data = result.Encode(SKEncodedImageFormat.Jpeg, quality) ?? throw new CommandException("the picture could not be written");
        GC.KeepAlive(solid);
        return data.ToArray();
    }

    public static byte[] EncodeWebp(Raster px, int quality)
    {
        using var img = SKImage.FromPixels(px.Info.WithColorSpace(SKColorSpace.CreateSrgb()), px.Pointer, px.Stride);
        using var data = img.Encode(SKEncodedImageFormat.Webp, quality) ?? throw new CommandException("the picture could not be written");
        GC.KeepAlive(px);
        return data.ToArray();
    }

    static void DrawChecker(SKCanvas c, int w, int h, int size)
    {
        using var p = new SKPaint { Color = new SKColor(0xD6, 0xD6, 0xD6) };
        for (int y = 0; y < h; y += size)
            for (int x = y / size % 2 * size; x < w; x += size * 2)
                c.DrawRect(x, y, size, size, p);
    }

    /// <summary>Writes a file so that a crash or a full disk can never leave a half-written one behind.</summary>
    public static void WriteSafely(string path, byte[] bytes)
    {
        string full = Path.GetFullPath(path);
        string temp = full + ".saving";
        try
        {
            using (var f = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                f.Write(bytes);
                f.Flush(flushToDisk: true);
            }
            if (File.Exists(full)) File.Replace(temp, full, null);
            else File.Move(temp, full);
        }
        finally
        {
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (IOException) { }
        }
    }
}
