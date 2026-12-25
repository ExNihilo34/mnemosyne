using Mnemosyne.Core;
using SkiaSharp;

namespace Mnemosyne.Tests;

/// <summary>Copies of a picture to share.</summary>
public class ExportTests
{
    static Raster Photo(int w, int h)
    {
        var r = new Raster(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                (r.Data[(y * w + x) * 4], r.Data[(y * w + x) * 4 + 1], r.Data[(y * w + x) * 4 + 2], r.Data[(y * w + x) * 4 + 3]) = ((byte)(x * 7 ^ y * 3), (byte)(x + y), (byte)(x * y / 9), 255);
        return r;
    }

    [Theory]
    [InlineData("jpeg", 0xFF)]
    [InlineData("png", 0x89)]
    [InlineData("webp", 0x52)]
    public void Writes_the_chosen_kind_and_size_and_leaves_the_picture_alone(string kind, int first)
    {
        var photo = Photo(120, 80);
        var before = photo.Data.ToArray();
        byte[] file = new ExportSettings(kind, 80, 60, 40, null).Write(photo);
        Assert.Equal(first, file[0]);
        var back = ImageFiles.Decode(file);
        Assert.Equal((60, 40), (back.Width, back.Height));
        Assert.Equal(before, photo.Data);
    }

    [Theory]
    [InlineData("jpeg")]
    [InlineData("webp")]
    public void Less_quality_makes_a_smaller_file(string kind)
    {
        var photo = Photo(200, 200);
        int Size(int quality) => new ExportSettings(kind, quality, 200, 200, null).Write(photo).Length;
        Assert.True(Size(20) < Size(60) && Size(60) < Size(95));
    }

    [Fact]
    public void See_through_parts_stay_or_get_a_color()
    {
        var clear = new Raster(10, 10);
        byte Alpha(string kind, SKColor? behind) => ImageFiles.Decode(new ExportSettings(kind, 90, 10, 10, behind).Write(clear)).Data[3];
        Assert.Equal((0, 0, 255, 255), (Alpha("png", null), Alpha("webp", null), Alpha("png", SKColors.Black), Alpha("jpeg", null)));
        Assert.True(ImageFiles.Decode(new ExportSettings("jpeg", 90, 10, 10, null).Write(clear)).Data[0] > 250); // white, not black
        Assert.True(ImageFiles.Decode(new ExportSettings("jpeg", 90, 10, 10, SKColors.Black).Write(clear)).Data[0] < 5);
    }

    [Fact]
    public void Sizes_that_are_too_big_are_refused_in_words() =>
        Assert.Contains("longest side", Assert.Throws<CommandException>(() => new ExportSettings("png", 100, ImageDocument.MaxSide + 1, 10, null).Write(new Raster(10, 10))).Message);

    [Theory]
    [InlineData(812, "812 bytes")]
    [InlineData(1000, "1 KB")]
    [InlineData(83_400, "83 KB")]
    [InlineData(2_345_000, "2.3 MB")]
    public void File_sizes_read_well(long bytes, string words) => Assert.Equal(words, ExportSettings.SizeText(bytes));
}
