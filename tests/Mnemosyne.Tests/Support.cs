using System.Text.Json.Nodes;
using Mnemosyne.Core;

namespace Mnemosyne.Tests;

public static class Support
{
    public static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    /// <summary>Replays a list of commands, as recorded from version 1.1.0.</summary>
    public static Editor Play(JsonArray steps)
    {
        var ed = new Editor();
        foreach (var step in steps)
        {
            string name = step![0]!.GetValue<string>();
            var args = (JsonObject)step[1]!.DeepClone();
            if (args["layer_id"]?.GetValue<string>() is { } id && id.StartsWith('@'))
                args["layer_id"] = ed.Doc!.Layers.First(l => l.Name == id[1..]).Id;
            ed.Execute(name == "new" ? "new_document" : name, args);
            if (name == "new") ed.Doc!.Dirty = false;
        }
        return ed;
    }

    /// <summary>How different two pictures are, 0-255: the average and the share of pixels that are clearly off.</summary>
    public static (double Mean, double Off, int Max) Compare(Raster a, Raster b)
    {
        Assert.Equal((a.Width, a.Height), (b.Width, b.Height));
        double sum = 0;
        int off = 0, max = 0;
        for (int i = 0; i < a.Data.Length; i += 4)
        {
            int worst = 0;
            for (int c = 0; c < 4; c++)
            {
                int d = Math.Abs(a.Data[i + c] - b.Data[i + c]);
                sum += d;
                worst = Math.Max(worst, d);
            }
            if (worst > 12) off++;
            max = Math.Max(max, worst);
        }
        return (sum / a.Data.Length, off / (a.Data.Length / 4.0), max);
    }

    public static Editor NewPicture(int w = 100, int h = 80, string background = "white")
    {
        var ed = new Editor();
        ed.Open(new ImageDocument(w, h, background));
        return ed;
    }

    public static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    public static void Run(this Editor ed, string name, string json = "{}") => ed.Execute(name, J(json));
}
