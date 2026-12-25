using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>Guide lines: putting them down, keeping them with the picture, and lining things up with them.</summary>
public class GuideTests
{
    /// <summary>A box from 30, 20 to 70, 50 with a guide along each of its left and top edges.</summary>
    static Editor WithBox()
    {
        var ed = Support.NewPicture(200, 100);
        ed.Run("add_layer");
        ed.Run("draw_rectangle", """{"x":30,"y":20,"width":40,"height":30,"fill":"red"}""");
        ed.Run("set_guides", """{"vertical":[30],"horizontal":[20]}""");
        return ed;
    }

    static string Lines(Editor ed) => string.Join(" ", ed.Doc!.Lines.Select(l => (l.Upright ? "x" : "y") + l.At));

    [Fact]
    public void Set_clear_and_undo()
    {
        var ed = Support.NewPicture(200, 100);
        ed.Run("set_guides", """{"vertical":[60,30,30,500,-4,200],"horizontal":[100,0,101]}""");
        Assert.Equal("x30 x60 x200 y0 y100", Lines(ed));
        Assert.Equal("""{"vertical":[30,60,200],"horizontal":[0,100]}""", ed.Doc!.Describe()["guides"]!.ToJsonString());
        ed.Run("set_guides", """{"vertical":[]}""");
        Assert.Equal("y0 y100", Lines(ed));
        ed.Undo();
        Assert.Equal("x30 x60 x200 y0 y100", Lines(ed));
        ed.Undo();
        Assert.Equal("", Lines(ed));
        int edits = ed.Doc!.Changes;
        ed.Run("set_guides", """{"vertical":[]}""");
        Assert.Equal(edits, ed.Doc.Changes); // nothing changed, so nothing to undo
    }

    [Theory]
    [InlineData("rotate_image", """{"degrees":90}""")]
    [InlineData("rotate_image", """{"degrees":180}""")]
    [InlineData("rotate_image", """{"degrees":270}""")]
    [InlineData("flip_image", """{"direction":"horizontal"}""")]
    [InlineData("flip_image", """{"direction":"vertical"}""")]
    [InlineData("crop_image", """{"x":10,"y":5,"width":150,"height":80}""")]
    [InlineData("resize_canvas", """{"width":260,"height":140}""")]
    [InlineData("resize_image", """{"width":400,"height":200}""")]
    public void They_stay_on_the_same_place_of_the_picture(string command, string args)
    {
        var ed = WithBox();
        ed.Run(command, args);
        var box = ed.SeenBox(ed.Doc!.ActiveLayer);
        Assert.Equal(2, ed.Doc.Lines.Count);
        if (command == "resize_image") Assert.Equal("x60 y40", Lines(ed)); // the edges of the box get soft, so it is a pixel bigger
        else
            foreach (var l in ed.Doc.Lines) Assert.Contains(l.At, l.Upright ? new[] { box.X, box.Right } : new[] { box.Y, box.Bottom });
        ed.Undo();
        Assert.Equal("x30 y20", Lines(ed));
        ed.Redo();
        Assert.Equal(2, ed.Doc.Lines.Count);
    }

    [Fact]
    public void A_crop_drops_the_ones_outside()
    {
        var ed = WithBox();
        ed.Run("crop_image", """{"x":50,"y":10,"width":100,"height":80}""");
        Assert.Equal("y10", Lines(ed));
        ed.Undo();
        Assert.Equal("x30 y20", Lines(ed));
    }

    [Fact]
    public void Projects_and_photoshop_files_keep_them()
    {
        var ed = WithBox();
        Assert.Equal(ed.Doc!.Lines, ProjectFile.Read(ProjectFile.Write(ed.Doc), "x").Lines);
        Assert.Equal(ed.Doc.Lines, PhotoshopFile.Read(PhotoshopWriter.Write(ed.Doc).File, "x.psd").Document.Lines);
        ed.Run("set_guides", """{"vertical":[],"horizontal":[]}""");
        var plain = ProjectFile.Write(ed.Doc);
        Assert.DoesNotContain("guides", System.Text.Encoding.UTF8.GetString(plain));
        Assert.Empty(ProjectFile.Read(plain, "x").Lines);
    }

    [Fact]
    public void They_are_never_in_the_picture()
    {
        var ed = WithBox();
        var with = ed.Doc!.Composite().Data.ToArray();
        ed.Undo();
        Assert.Equal(ed.Doc.Composite().Data, with);
    }

    [Fact]
    public void Things_snap_to_them_with_edges_and_middles()
    {
        var snaps = new Snapping(new IntRect(0, 0, 800, 600), [], [new RulerLine(true, 130), new RulerLine(false, 470)]);
        Assert.Equal(-3, snaps.Find(133, 200, 50, 40, 6).Dx); // left edge
        Assert.Equal(4, snaps.Find(76, 200, 50, 40, 6).Dx); // right edge
        var (dx, dy, lines) = snaps.Find(103, 452, 50, 40, 6); // both middles
        Assert.Equal((2, -2), (dx, dy));
        Assert.Equal([new Guide(true, 130, 0, 600), new Guide(false, 470, 0, 800)], lines);
        Assert.Empty(snaps.Find(150, 200, 50, 40, 6).Guides);
    }
}
