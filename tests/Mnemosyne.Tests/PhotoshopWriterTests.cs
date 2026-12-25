using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>Photoshop files that Mnemosyne writes, read back again.</summary>
public class PhotoshopWriterTests
{
    static Layer Named(Editor ed, string name) => ed.Doc!.Layers.First(l => l.Name == name);

    /// <summary>A bit of everything that Photoshop knows too.</summary>
    static Editor Plain()
    {
        var ed = Support.NewPicture(160, 120, "transparent");
        ed.Run("draw_gradient", """{"type":"linear","start":[0,0],"end":[160,120],"stops":[{"offset":0,"color":"#204080"},{"offset":1,"color":"#f0a02080"}]}""");
        ed.Run("add_layer", """{"name":"Kreis äöü 圆 with a name longer than thirty-one letters"}""");
        ed.Run("draw_ellipse", """{"center_x":80,"center_y":60,"radius_x":40,"radius_y":30,"fill":"#c03060"}""");
        ed.Doc!.ActiveLayer.Opacity = 0.6;
        ed.Run("add_layer", """{"name":"Clipped"}""");
        ed.Run("draw_rectangle", """{"x":80,"y":0,"width":80,"height":120,"fill":"#20c060"}""");
        ed.Doc!.ActiveLayer.BlendMode = "multiply";
        ed.Run("set_layer_clipping", $$"""{"layer_id":"{{ed.Doc!.ActiveLayerId}}","clipped":true}""");
        ed.Run("add_layer", """{"name":"Hidden"}""");
        ed.Run("fill_layer", """{"color":"red"}""");
        ed.Doc!.ActiveLayer.Visible = false;
        ed.Run("add_layer", """{"name":"Empty"}""");
        return ed;
    }

    static ImageDocument Back(PhotoshopWriter.Result r)
    {
        var read = PhotoshopFile.Read(r.File, "x.psd");
        Assert.Empty(read.Missing);
        return read.Document;
    }

    static void Same(ImageDocument a, ImageDocument b, int max = 2) => Assert.InRange(Support.Compare(a.Composite(), b.Composite()).Max, 0, max);

    [Fact]
    public void Layers_come_back_as_they_were()
    {
        var d = Plain().Doc!;
        var r = PhotoshopWriter.Write(d);
        Assert.Empty(r.Changed);
        Assert.True(PhotoshopWriter.MadeHere(r.File));
        var b = Back(r);
        Assert.Equal(d.Layers.Select(l => (l.Name, l.BlendMode, l.Visible, l.Clipped, Math.Round(l.Opacity, 2))), b.Layers.Select(l => (l.Name, l.BlendMode, l.Visible, l.Clipped, Math.Round(l.Opacity, 2))));
        for (int i = 0; i < d.Layers.Count; i++) Assert.InRange(Support.Compare(d.Layers[i].Pixels, b.Layers[i].Pixels).Max, 0, 1);
        Same(d, b);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void Every_way_of_mixing_is_kept(string mode)
    {
        var ed = Support.NewPicture(8, 8);
        ed.Run("add_layer");
        ed.Doc!.ActiveLayer.BlendMode = mode;
        Assert.Equal(mode, Back(PhotoshopWriter.Write(ed.Doc)).Layers[1].BlendMode);
    }

    public static TheoryData<string> Modes => [.. BlendModes.All.Select(m => m.Id)];

    [Fact]
    public void Masks_are_kept_on_or_off()
    {
        var ed = Support.NewPicture(100, 80);
        ed.Run("add_layer", """{"name":"Masked"}""");
        ed.Run("fill_layer", """{"color":"red"}""");
        ed.Run("select_rectangle", """{"x":10,"y":10,"width":30,"height":20}""");
        ed.Run("add_layer_mask");
        foreach (bool on in new[] { true, false })
        {
            Named(ed, "Masked").SetMask(Named(ed, "Masked").Mask, on);
            var b = Back(PhotoshopWriter.Write(ed.Doc!));
            Assert.Equal((true, on), (b.Layers[1].Mask is not null, b.Layers[1].MaskOn));
            Assert.Equal(0, Support.Compare(ed.Doc!.Layers[1].Mask!.Pixels, b.Layers[1].Mask!.Pixels).Max);
            Same(ed.Doc, b, 0);
        }
    }

    [Theory]
    [InlineData("white")]
    [InlineData("transparent")]
    public void What_photoshop_has_no_match_for_still_looks_the_same(string background)
    {
        var ed = Support.NewPicture(200, 120, background);
        ed.Run("add_text_layer", """{"text":"Sea","x":20,"y":20,"size":60,"color":"#803020"}""");
        string words = ed.Doc!.ActiveLayerId;
        ed.Run("set_layer_effects", $$"""{"layer_id":"{{words}}","outline_width":4,"outline_color":"black"}""");
        ed.Run("add_layer", """{"name":"Color"}""");
        ed.Run("fill_layer", """{"color":"#2080f0"}""");
        ed.Run("set_layer_clipping", $$"""{"layer_id":"{{ed.Doc.ActiveLayerId}}","clipped":true}""");
        ed.Run("add_adjustment_layer", """{"adjustment":"invert_colors"}""");
        ed.Run("add_layer", """{"name":"Top"}""");
        ed.Run("draw_rectangle", """{"x":0,"y":0,"width":20,"height":20,"fill":"lime"}""");
        var r = PhotoshopWriter.Write(ed.Doc);
        Assert.Equal(["adjustment layers", "clipped layers", "outlines and shadows", "words"], r.Changed);
        Same(ed.Doc, Back(r));
        Assert.Equal("Top", Back(r).Layers[^1].Name);
    }

    [Fact]
    public void An_adjustment_for_one_layer_leaves_the_others_as_layers()
    {
        var ed = Plain();
        ed.Run("select_layer", $$"""{"layer_id":"{{Named(ed, "Clipped").Id}}"}""");
        ed.Run("add_adjustment_layer", """{"adjustment":"invert_colors"}""");
        Assert.True(ed.Doc!.ActiveLayer.Clipped || Compositor.BaseOf(ed.Doc.Layers, ed.Doc.ActiveLayer) is null);
        ed.Run("set_layer_clipping", $$"""{"layer_id":"{{ed.Doc.ActiveLayerId}}","clipped":true}""");
        var b = Back(PhotoshopWriter.Write(ed.Doc));
        Assert.Equal(4, b.Layers.Count);
        Same(ed.Doc, b);
    }

    [Fact]
    public void The_finished_picture_is_in_it_for_other_programs()
    {
        var d = Plain().Doc!;
        var file = PhotoshopWriter.Write(d).File;
        // Without its layers, a reader is left with the finished picture alone.
        int at = 26 + 4;
        int resources = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
        at += 4 + resources;
        int layers = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
        byte[] flat = [.. file[..at], 0, 0, 0, 0, .. file[(at + 4 + layers)..]];
        var b = PhotoshopFile.Read(flat, "x.psd").Document;
        Assert.Single(b.Layers);
        var white = new ExportSettings("png", 100, d.Width, d.Height, SkiaSharp.SKColors.White).Write(d.Composite());
        Assert.InRange(Support.Compare(ImageFiles.Decode(white, out _), b.Composite()).Max, 0, 2);
    }

    [Fact]
    public void Knows_its_own_files_from_those_of_others()
    {
        foreach (var path in Directory.GetFiles(Path.GetDirectoryName(Support.Fixture("photoshop/layers-8bit.psd"))!, "*.psd")) Assert.False(PhotoshopWriter.MadeHere(File.ReadAllBytes(path)));
        Assert.False(PhotoshopWriter.MadeHere([]));
        Assert.False(PhotoshopWriter.MadeHere("Mnemosyne"u8.ToArray()));
    }

    /// <summary>Leaves files for a check with another program that reads Photoshop files, when asked to.</summary>
    [Fact]
    public void Files_for_another_reader()
    {
        if (Environment.GetEnvironmentVariable("MNEMOSYNE_PSD_FOLDER") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        var ed = Plain();
        ed.Run("select_layer", $$"""{"layer_id":"{{ed.Doc!.Layers[0].Id}}"}""");
        ed.Run("select_rectangle", """{"x":10,"y":10,"width":130,"height":90}""");
        ed.Run("add_layer_mask");
        File.WriteAllBytes(Path.Combine(folder, "all.psd"), PhotoshopWriter.Write(ed.Doc).File);
        File.WriteAllBytes(Path.Combine(folder, "all.png"), ImageFiles.EncodePng(ed.Doc.Composite()));
    }
}
