using System.Text;
using Mnemosyne.Core;
using SkiaSharp;

namespace Mnemosyne.Tests;

/// <summary>Opening and saving: projects from every version, pictures, and files that are broken.</summary>
public sealed class FileTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("mnemosyne-test-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void A_project_saved_by_version_1_1_opens_with_everything_in_it()
    {
        var doc = ProjectFile.Read(File.ReadAllBytes(Support.Fixture("legacy-1.1.0.mnem")), "old");
        var expected = ImageFiles.Decode(File.ReadAllBytes(Support.Fixture("legacy-1.1.0.png")));
        var (mean, off, _) = Support.Compare(doc.Composite(), expected);
        Assert.True(mean < 0.5 && off < 0.01, $"mean {mean}, off {off}");
        Assert.True(doc.Layers.Count > 1);
        Assert.Contains(doc.Layers, l => l.Text is not null);
    }

    [Fact]
    public void A_project_keeps_every_layer_setting()
    {
        var ed = Support.NewPicture(64, 48, "transparent");
        ed.Run("draw_ellipse", """{"center_x":30,"center_y":20,"radius_x":15,"radius_y":10,"fill":"#ff880077"}""");
        ed.Run("add_text_layer", """{"text":"Línea \"1\"\nzwei 😀","x":4,"y":4,"size":12,"font":"Georgia","color":"#123456","bold":true,"align":"right","line_height":1.5,"outline":"white","outline_width":3}""");
        ed.Run("set_layer_opacity", $$"""{"layer_id":"{{ed.Doc!.ActiveLayerId}}","opacity":0.35}""");
        ed.Run("set_layer_blend_mode", $$"""{"layer_id":"{{ed.Doc.ActiveLayerId}}","blend_mode":"overlay"}""");
        ed.Run("set_layer_visibility", $$"""{"layer_id":"{{ed.Doc.Layers[0].Id}}","visible":false}""");
        ed.Run("select_layer", $$"""{"layer_id":"{{ed.Doc.Layers[0].Id}}"}""");
        var a = ed.Doc;
        var b = ProjectFile.Read(ProjectFile.Write(a), "copy");
        Assert.Equal((a.Width, a.Height, 0), (b.Width, b.Height, b.IndexOf(b.ActiveLayerId)));
        foreach (var (x, y) in a.Layers.Zip(b.Layers))
        {
            Assert.Equal((x.Name, x.Visible, x.Opacity, x.BlendMode, x.Text), (y.Name, y.Visible, y.Opacity, y.BlendMode, y.Text));
            Assert.True(Support.Compare(x.Pixels, y.Pixels).Max <= 2); // see-through colors are rounded in a PNG
        }
    }

    [Fact]
    public void A_project_has_a_small_picture_for_the_start_screen()
    {
        var ed = Support.NewPicture(900, 600, "transparent");
        ed.Run("draw_rectangle", """{"x":0,"y":0,"width":450,"height":600,"fill":"#cc2222"}""");
        string file = Path.Combine(folder, "a.mnem");
        File.WriteAllBytes(file, ProjectFile.Write(ed.Doc!));
        var cover = ProjectFile.ReadCover(file)!;
        Assert.Equal((360, 240), (cover.Width, cover.Height));
        Assert.True(Support.Compare(cover, Compositor.Small(ed.Doc!, 1, 360)).Max <= 1);
        // Projects from earlier versions have none, so it is made from the layers.
        string old = Support.Fixture("legacy-1.1.0.mnem");
        var whole = ProjectFile.Read(File.ReadAllBytes(old), "old");
        Assert.True(Support.Compare(ProjectFile.ReadCover(old)!, Compositor.Small(whole, whole.Layers.Count, 360)).Max <= 1);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"format":"mnemosyne-project","version":1,"active":0,"cover":"data:image/png;base64,AAAA","layers":[]}""")]
    [InlineData("""{"format":"mnemosyne-project","version":1,"active":0,"cover":"data:image/png;base64,no end""")]
    [InlineData("""{"format":"mnemosyne-project","version":1,"active":0,"cover":"data:image/png;base64,%%%","layers":[]}""")]
    public void A_broken_small_picture_is_left_out(string text)
    {
        string file = Path.Combine(folder, "b.mnem");
        File.WriteAllText(file, text);
        Assert.Null(ProjectFile.ReadCover(file));
        Assert.Null(ProjectFile.ReadCover(Path.Combine(folder, "nothing there.mnem")));
    }

    [Theory]
    [InlineData("", "damaged")]
    [InlineData("not json", "damaged")]
    [InlineData("""{"format":"something-else"}""", "isn't a Mnemosyne project")]
    [InlineData("""{"format":"mnemosyne-project","version":99}""", "newer Mnemosyne")]
    [InlineData("""{"format":"mnemosyne-project","version":1,"width":10,"height":10,"layers":[]}""", "no layers")]
    [InlineData("""{"format":"mnemosyne-project","version":1,"width":99999,"height":99999,"layers":[{}]}""", "")]
    [InlineData("""{"format":"mnemosyne-project","version":1,"width":10,"height":10,"layers":[{"png":"data:image/png;base64,AAAA"}]}""", "damaged")]
    [InlineData("""{"format":"mnemosyne-project","version":1,"width":"x","height":10,"layers":[{}]}""", "damaged")]
    [InlineData("""{"format":"mnemosyne-project","version":1,"width":10,"height":10,"layers":[null]}""", "damaged")]
    public void Broken_projects_give_a_clear_message(string text, string part)
    {
        var e = Assert.Throws<CommandException>(() => ProjectFile.Read(Encoding.UTF8.GetBytes(text), "x"));
        Assert.Contains(part, e.Message);
    }

    [Fact]
    public void A_project_cut_off_halfway_gives_a_clear_message()
    {
        byte[] file = ProjectFile.Write(Support.NewPicture().Doc!);
        Assert.Throws<CommandException>(() => ProjectFile.Read(file[..(file.Length / 2)], "x"));
    }

    [Fact]
    public void Pictures_survive_saving_and_opening()
    {
        var ed = Support.NewPicture(90, 60);
        ed.Run("draw_gradient", """{"type":"linear","start":[0,0],"end":[90,60],"stops":[{"offset":0,"color":"#204080"},{"offset":1,"color":"#ffcc33"}]}""");
        var px = ed.Doc!.Composite();
        Assert.Equal(0, Support.Compare(px, ImageFiles.Decode(ImageFiles.EncodePng(px))).Max);
        Assert.True(Support.Compare(px, ImageFiles.Decode(ImageFiles.EncodeJpeg(px, 92))).Mean < 2);
        Assert.True(Support.Compare(px, ImageFiles.Decode(ImageFiles.EncodeWebp(px, 92))).Mean < 3);
    }

    [Fact]
    public void Transparent_parts_become_white_in_a_jpeg()
    {
        var px = ImageFiles.Decode(ImageFiles.EncodeJpeg(Support.NewPicture(20, 20, "transparent").Doc!.Composite(), 95));
        Assert.Equal(0xFFFFFFFF, px.Row(10)[10]);
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(3, 39, 19)] // upside down
    [InlineData(6, 19, 0)] // the camera was turned: top left ends up top right
    [InlineData(8, 0, 39)]
    public void Phone_photos_are_turned_upright(int orientation, int x, int y)
    {
        // A 40 x 20 picture with a red corner at the top left.
        using var bmp = new SKBitmap(40, 20);
        bmp.Erase(SKColors.White);
        for (int i = 0; i < 64; i++) bmp.SetPixel(i % 8, i / 8, SKColors.Red);
        using var data = bmp.Encode(SKEncodedImageFormat.Jpeg, 100);
        byte[] jpeg = data.ToArray();
        byte[] exif = [0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. "MM\0*"u8, 0, 0, 0, 8, 0, 1, 1, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0];
        var px = ImageFiles.Decode([.. jpeg[..2], .. exif, .. jpeg[2..]]);
        Assert.Equal(orientation >= 5 ? (20, 40) : (40, 20), (px.Width, px.Height));
        uint c = px.Row(y == 0 ? 2 : y - 2)[x == 0 ? 2 : x - 2];
        Assert.True((c >> 16 & 255) > 200 && (c & 255) < 90, $"{c:x}");
    }

    [Fact]
    public void Things_that_are_not_pictures_give_a_clear_message()
    {
        foreach (var file in new byte[][] { [], [1, 2, 3], "hello, I am text"u8.ToArray() })
            Assert.Contains("isn't a picture", Assert.Throws<CommandException>(() => ImageFiles.Decode(file)).Message);
    }

    [Fact]
    public void A_failed_save_leaves_the_old_file_alone()
    {
        string file = Path.Combine(folder, "a.txt");
        ImageFiles.WriteSafely(file, "one"u8.ToArray());
        ImageFiles.WriteSafely(file, "two"u8.ToArray());
        Assert.Equal("two", File.ReadAllText(file));
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<Exception>(() => ImageFiles.WriteSafely(file, "three"u8.ToArray()));
        Assert.Equal("two", File.ReadAllText(file));
        Assert.Single(Directory.GetFiles(folder));
    }
}
