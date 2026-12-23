using System.Text.Json.Nodes;
using Mnemosyne.Core;
using Xunit.Abstractions;

namespace Mnemosyne.Tests;

/// <summary>The new engine must draw the same pictures as Mnemosyne 1.1.0 did, and open its files.</summary>
public class OldVersionTests(ITestOutputHelper output)
{
    static readonly JsonObject scenes = JsonNode.Parse(File.ReadAllText(Support.Fixture("scenes.json")))!.AsObject();

    public static TheoryData<string> Scenes => [.. scenes.Select(s => s.Key)];

    [Theory]
    [MemberData(nameof(Scenes))]
    public void Draws_the_same_picture_as_1_1_0(string scene)
    {
        var ed = Support.Play(scenes[scene]!.AsArray());
        var now = ed.Doc!.Composite();
        var then = ImageFiles.Decode(File.ReadAllBytes(Support.Fixture(scene + ".png")));
        var (mean, off, max) = Support.Compare(now, then);
        output.WriteLine($"{scene}: mean {mean:0.000}, off {off:P2}, max {max}");
        if (Environment.GetEnvironmentVariable("MNEMOSYNE_KEEP") is { } dir) File.WriteAllBytes(Path.Combine(dir, scene + ".png"), ImageFiles.EncodePng(now));
        // The edges of small letters are smoothed a little differently (1.1.0 used Chromium's own text
        // smoothing), so words may differ in more edge pixels. A shift of one pixel would still fail:
        // it gives a mean above 1.5.
        double allowed = scene == "text" ? 0.05 : 0.02;
        Assert.True(mean < 1.0 && off < allowed, $"mean {mean:0.000}, off {off:P2}, max {max}");
    }
}
