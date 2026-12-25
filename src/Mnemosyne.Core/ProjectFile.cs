using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mnemosyne.Core;

/// <summary>
/// Reads and writes .mnem project files, which keep every layer editable. The format is the same as in
/// Mnemosyne 0.1 to 1.1: JSON with one PNG picture per layer, so old files open and new files open in 1.x too.
/// A small picture of the whole ("cover") comes first, for the start screen; older versions skip it.
/// Layers with a mask have a second picture; 1.x doesn't know masks and shows the whole layer.
/// </summary>
public static class ProjectFile
{
    /// <summary>A file that keeps the layers.</summary>
    public static bool Is(string? path) => path is not null && path.EndsWith(".mnem", StringComparison.OrdinalIgnoreCase);

    public const long MaxProjectBytes = 500L * 1024 * 1024;
    /// <summary>Version 2 came with adjustment layers. Files without them are still written as version 1, so older versions open them.</summary>
    const int FormatVersion = 3;

    public static bool LooksLikeProject(ReadOnlySpan<byte> file) => file.StartsWith("{\"format\":\"mnemosyne-project\""u8);

    public static byte[] Write(ImageDocument doc, int compression = 6)
    {
        var layers = doc.Layers.ToArray();
        var nothing = ImageFiles.EncodePng(new Raster(1, 1));
        string Picture(Layer? l) => l is { Adjustment: not null } ? Url + Convert.ToBase64String(nothing) : l is null ? "" : Url + Convert.ToBase64String(ImageFiles.EncodePng(l.Pixels, compression));
        var pictures = new string[layers.Length * 2]; // every layer, then its mask
        Parallel.For(0, pictures.Length, i => pictures[i] = Picture(i % 2 == 0 ? layers[i / 2] : layers[i / 2].Mask));
        // Written by hand, because the pictures can be longer than the JSON writer allows.
        var json = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        using var stream = new MemoryStream();
        void Add(string text) => stream.Write(Encoding.UTF8.GetBytes(text));
        // "format" must stay first: that's how a project is recognised.
        Add($"{{\"format\":\"mnemosyne-project\",\"version\":{(layers.Any(l => l.Clipped) ? 3 : layers.Any(l => l.Adjustment is not null) ? 2 : 1)},\"width\":{doc.Width},\"height\":{doc.Height},\"active\":{doc.IndexOf(doc.ActiveLayerId)},{Cover}{Convert.ToBase64String(ImageFiles.EncodePng(Compositor.Small(doc, layers.Length, CoverSide), compression))}\",\"layers\":[");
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
            if (l.Adjustment is { } change) head["adjustment"] = new JsonObject { ["command"] = change.Command, ["settings"] = change.Settings };
            if (l.Clipped) head["clipped"] = true;
            if (l.Effects is not null) head["effects"] = JsonSerializer.SerializeToNode(l.Effects);
            Add(i == 0 ? "" : ",");
            Add(head.ToJsonString(json)[..^1]);
            Add(",\"png\":\"");
            Add(pictures[i * 2]);
            if (l.Mask is not null)
            {
                Add($"\",\"mask_on\":{(l.MaskOn ? "true" : "false")},\"mask\":\"");
                Add(pictures[i * 2 + 1]);
            }
            Add("\"}");
        }
        Add("]");
        if (doc.Lines.Count > 0) Add($",\"guides\":{{\"vertical\":{Editor.LinesJson(doc.Lines, true).ToJsonString()},\"horizontal\":{Editor.LinesJson(doc.Lines, false).ToJsonString()}}}"); // older versions skip this
        Add("}");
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
            throw new CommandException("this project file is damaged and could not be read. Open another copy of it if you have one, such as a backup.");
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
            IEnumerable<RulerLine> Lines(string key, bool upright) => o["guides"]?[key] is JsonArray all ? all.Select(n => new RulerLine(upright, (int)n!.GetValue<double>())) : [];
            return new ImageDocument(w, h, name, [.. layers], (int)(o["active"]?.GetValue<double>() ?? 0)) { Lines = RulerLine.Tidy(Lines("vertical", true).Concat(Lines("horizontal", false)), w, h) };
        }
        catch (AggregateException e) when (e.InnerException is CommandException inner)
        {
            throw new CommandException(inner.Message);
        }
        catch (Exception e) when (e is not CommandException)
        {
            throw new CommandException("this project file is damaged and could not be read. Open another copy of it if you have one, such as a backup.");
        }
    }

    const string Cover = "\"cover\":\"data:image/png;base64,";
    const int CoverSide = 360;

    /// <summary>
    /// A small picture of a project, without reading all of it. Projects from before 4.1.0 have none, so they are read whole
    /// if they are not too big. Null when there is nothing to show.
    /// </summary>
    public static Raster? ReadCover(string path)
    {
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = new byte[Math.Min(file.Length, 1_000_000)]; // the biggest cover there can be fits
            file.ReadExactly(start);
            if (!LooksLikeProject(start)) return null;
            int from = start.AsSpan(0, Math.Min(start.Length, 400)).IndexOf(Encoding.UTF8.GetBytes(Cover));
            if (from >= 0)
            {
                var picture = start.AsSpan(from + Cover.Length);
                int end = picture.IndexOf((byte)'"');
                return end < 0 ? null : ImageFiles.Decode(Convert.FromBase64String(Encoding.ASCII.GetString(picture[..end])));
            }
            if (file.Length > 40_000_000) return null;
            var whole = new byte[file.Length];
            file.Position = 0;
            file.ReadExactly(whole);
            var d = Read(whole, "");
            return Compositor.Small(d, d.Layers.Count, CoverSide);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CommandException or FormatException)
        {
            return null;
        }
    }

    const string Url = "data:image/png;base64,";

    static Raster ReadPicture(string url, int w, int h)
    {
        Raster px;
        try
        {
            if (!url.StartsWith(Url, StringComparison.Ordinal)) throw new FormatException();
            px = ImageFiles.Decode(Convert.FromBase64String(url[Url.Length..]));
        }
        catch (Exception e) when (e is FormatException or CommandException)
        {
            throw new CommandException("one of the layers in this project is damaged. Open another copy of the file if you have one, such as a backup.");
        }
        if (px.Width == w && px.Height == h) return px;
        var full = new Raster(w, h);
        Editor.CopyInto(px, full, 0, 0);
        return full;
    }

    static Layer ReadLayer(JsonObject o, int w, int h)
    {
        var px = ReadPicture(o["png"]?.GetValue<string>() ?? "", w, h);
        string mode = o["blend_mode"]?.GetValue<string>() ?? "normal";
        var layer = new Layer(o["name"]?.GetValue<string>() ?? "Layer", px)
        {
            Visible = o["visible"]?.GetValue<bool>() ?? true,
            Opacity = Math.Clamp(o["opacity"]?.GetValue<double>() ?? 1, 0, 1),
            BlendMode = BlendModes.All.Any(m => m.Id == mode) ? mode : "normal",
            Clipped = o["clipped"]?.GetValue<bool>() ?? false,
        };
        if (o["mask"]?.GetValue<string>() is { } mask) layer.SetMask(new Layer("Mask", ReadPicture(mask, w, h)), o["mask_on"]?.GetValue<bool>() ?? true);
        if (o["adjustment"] is JsonObject change) layer.SetAdjustment(new Adjustment(change["command"]!.GetValue<string>(), change["settings"]?.DeepClone()));
        if (o["effects"] is JsonObject e && e.Deserialize<LayerEffects>()?.Checked() is { Any: true } effects) layer.SetEffects(effects);
        if (o["text"] is JsonObject t)
        {
            var text = t.Deserialize<TextSettings>();
            if (text is not null) layer.Text = text with { Text = text.Text ?? "", Font = text.Font ?? "Segoe UI", Color = text.Color ?? "#000000", Align = text.Align ?? "left" };
        }
        return layer;
    }
}
