using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mnemosyne.Core;

/// <summary>
/// Reads and writes .mnem project files, which keep every layer editable. The format is the same as in
/// Mnemosyne 0.1 to 1.1: JSON with one PNG picture per layer, so old files open and new files open in 1.x too.
/// </summary>
public static class ProjectFile
{
    public const long MaxProjectBytes = 500L * 1024 * 1024;
    const int FormatVersion = 1;

    public static bool LooksLikeProject(ReadOnlySpan<byte> file) => file.StartsWith("{\"format\":\"mnemosyne-project\""u8);

    public static byte[] Write(ImageDocument doc, int compression = 6)
    {
        var layers = doc.Layers.ToArray();
        var pictures = new string[layers.Length];
        Parallel.For(0, layers.Length, i => pictures[i] = "data:image/png;base64," + Convert.ToBase64String(ImageFiles.EncodePng(layers[i].Pixels, compression)));
        // Written by hand, because the pictures can be longer than the JSON writer allows.
        var json = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        using var stream = new MemoryStream();
        void Add(string text) => stream.Write(Encoding.UTF8.GetBytes(text));
        // "format" must stay first: that's how a project is recognised.
        Add($"{{\"format\":\"mnemosyne-project\",\"version\":{FormatVersion},\"width\":{doc.Width},\"height\":{doc.Height},\"active\":{doc.IndexOf(doc.ActiveLayerId)},\"layers\":[");
        long total = pictures.Sum(s => (long)s.Length);
        if (total > MaxProjectBytes)
            throw new CommandException($"this project would be {total / 1048576.0:0} MB, and Mnemosyne can open projects up to 500 MB. Merge some layers or make the image smaller, then save again");
        for (int i = 0; i < layers.Length; i++)
        {
            var l = layers[i];
            var head = new JsonObject
            {
                ["name"] = l.Name, ["visible"] = l.Visible, ["opacity"] = l.Opacity, ["blend_mode"] = l.BlendMode,
                ["text"] = l.Text is null ? null : JsonSerializer.SerializeToNode(l.Text),
            };
            Add(i == 0 ? "" : ",");
            Add(head.ToJsonString(json)[..^1]);
            Add(",\"png\":\"");
            Add(pictures[i]);
            Add("\"}");
        }
        Add("]}");
        return stream.ToArray();
    }

    public static ImageDocument Read(byte[] file, string name)
    {
        JsonObject o;
        try
        {
            o = JsonNode.Parse(file) as JsonObject ?? throw new JsonException();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new CommandException("this project file is damaged and could not be read");
        }
        try
        {
            if (o["format"]?.GetValue<string>() != "mnemosyne-project") throw new CommandException("this isn't a Mnemosyne project file");
            if ((o["version"]?.GetValue<double>() ?? 1) > FormatVersion) throw new CommandException("this project was saved by a newer Mnemosyne. Please update.");
            int w = (int)o["width"]!.GetValue<double>(), h = (int)o["height"]!.GetValue<double>();
            if (ImageDocument.SizeProblem(w, h) is { } problem) throw new CommandException(problem);
            if (o["layers"] is not JsonArray { Count: > 0 } saved) throw new CommandException("this project has no layers");
            var layers = new Layer[saved.Count];
            var entries = saved.Select(n => n!.AsObject()).ToArray();
            Parallel.For(0, entries.Length, i => layers[i] = ReadLayer(entries[i], w, h));
            return new ImageDocument(w, h, name, [.. layers], (int)(o["active"]?.GetValue<double>() ?? 0));
        }
        catch (AggregateException e) when (e.InnerException is CommandException inner)
        {
            throw new CommandException(inner.Message);
        }
        catch (Exception e) when (e is not CommandException)
        {
            throw new CommandException("this project file is damaged and could not be read");
        }
    }

    static Layer ReadLayer(JsonObject o, int w, int h)
    {
        string url = o["png"]?.GetValue<string>() ?? "";
        const string start = "data:image/png;base64,";
        Raster px;
        try
        {
            if (!url.StartsWith(start, StringComparison.Ordinal)) throw new FormatException();
            px = ImageFiles.Decode(Convert.FromBase64String(url[start.Length..]));
        }
        catch (Exception e) when (e is FormatException or CommandException)
        {
            throw new CommandException("a layer picture is damaged");
        }
        if (px.Width != w || px.Height != h)
        {
            var full = new Raster(w, h);
            Editor.CopyInto(px, full, 0, 0);
            px = full;
        }
        string mode = o["blend_mode"]?.GetValue<string>() ?? "normal";
        var layer = new Layer(o["name"]?.GetValue<string>() ?? "Layer", px)
        {
            Visible = o["visible"]?.GetValue<bool>() ?? true,
            Opacity = Math.Clamp(o["opacity"]?.GetValue<double>() ?? 1, 0, 1),
            BlendMode = BlendModes.All.Any(m => m.Id == mode) ? mode : "normal",
        };
        if (o["text"] is JsonObject t)
        {
            var text = t.Deserialize<TextSettings>();
            if (text is not null) layer.Text = text with { Text = text.Text ?? "", Font = text.Font ?? "Segoe UI", Color = text.Color ?? "#000000", Align = text.Align ?? "left" };
        }
        return layer;
    }
}
