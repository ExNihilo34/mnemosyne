using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Mnemosyne.Core;

namespace Mnemosyne.App;

/// <summary>The Windows clipboard. Another program can hold it for a moment, so everything tries a few times.</summary>
public static class PictureClipboard
{
    static T? Try<T>(Func<T?> work)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                return work();
            }
            catch (Exception e) when (e is COMException or ExternalException or OutOfMemoryException)
            {
                if (i == 4) return default;
                Thread.Sleep(40);
            }
        }
    }

    public static bool TrySetText(string text) => Try(() =>
    {
        Clipboard.SetText(text);
        return true;
    });

    /// <summary>Puts a picture on the clipboard: as PNG (keeps see-through parts) and as a plain picture for older programs.</summary>
    public static (byte[] Png, BitmapSource Plain) Prepare(Raster picture)
    {
        // Without see-through support, white looks better than black.
        var flat = new Raster(picture.Width, picture.Height, clear: false);
        Par.Rows(picture.Height, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                var s = picture.Data.AsSpan(y * picture.Stride, picture.Stride);
                var d = flat.Data.AsSpan(y * flat.Stride, flat.Stride);
                for (int i = 0; i < s.Length; i += 4)
                {
                    byte white = (byte)(255 - s[i + 3]);
                    (d[i], d[i + 1], d[i + 2], d[i + 3]) = ((byte)(s[i] + white), (byte)(s[i + 1] + white), (byte)(s[i + 2] + white), 255);
                }
            }
        });
        return (ImageFiles.EncodePng(picture, 1), ToBitmap(flat, System.Windows.Media.PixelFormats.Bgr32));
    }

    public static bool TrySet((byte[] Png, BitmapSource Plain) picture)
    {
        var data = new DataObject();
        data.SetData("PNG", new MemoryStream(picture.Png), false);
        data.SetImage(picture.Plain);
        return Try(() =>
        {
            Clipboard.SetDataObject(data, copy: true);
            return true;
        });
    }

    public static BitmapSource ToBitmap(Raster r, System.Windows.Media.PixelFormat? format = null)
    {
        var b = BitmapSource.Create(r.Width, r.Height, 96, 96, format ?? System.Windows.Media.PixelFormats.Pbgra32, null, r.Data, r.Stride);
        b.Freeze();
        return b;
    }

    /// <summary>The picture on the clipboard, or the name of a copied picture file. Null when there is neither.</summary>
    public static (Raster? Picture, string? File) GetPicture() => Try<(Raster?, string?)>(() =>
    {
        var data = Clipboard.GetDataObject();
        if (data is null) return default;
        foreach (string format in new[] { "PNG", "image/png" })
            if (data.GetDataPresent(format) && data.GetData(format) is MemoryStream png)
            {
                try
                {
                    return (ImageFiles.Decode(png.ToArray()), null);
                }
                catch (Exception e) when (e is CommandException or InvalidDataException) { }
            }
        if (data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) return (null, files[0]);
        if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } image)
        {
            var bitmap = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var straight = new PixelBuffer(bitmap.PixelWidth, bitmap.PixelHeight);
            bitmap.CopyPixels(straight.Data, bitmap.PixelWidth * 4, 0);
            // Some programs leave the see-through value at zero everywhere, meaning "not used".
            bool empty = true;
            for (int i = 3; i < straight.Data.Length && empty; i += 4) empty = straight.Data[i] == 0;
            if (empty) for (int i = 3; i < straight.Data.Length; i += 4) straight.Data[i] = 255;
            return (straight.ToRaster(), null);
        }
        return default;
    });
}
