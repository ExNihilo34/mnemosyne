using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>The checked settings of one command.</summary>
public sealed class Args(JsonObject values)
{
    public JsonObject Json { get; } = values;

    public bool Has(string key) => Json[key] is not null;
    public double Num(string key, double fallback = 0) => Json[key] is { } v ? v.GetValue<double>() : fallback;
    public int Int(string key, int fallback = 0) => Json[key] is { } v ? (int)Math.Round(v.GetValue<double>()) : fallback;
    public string? Text(string key) => Json[key]?.GetValue<string>();
    public string Text(string key, string fallback) => Text(key) ?? fallback;
    public bool Flag(string key, bool fallback = false) => Json[key] is { } v ? v.GetValue<bool>() : fallback;
    public SKColor Color(string key, string fallback = "#000000") => CssColor.Parse(Text(key), fallback);

    public SKPoint Point(string key)
    {
        var a = Json[key]!.AsArray();
        return new SKPoint((float)a[0]!.GetValue<double>(), (float)a[1]!.GetValue<double>());
    }

    public List<double> Numbers(string key) => [.. Json[key]!.AsArray().Select(n => n!.GetValue<double>())];

    public List<(double X, double Y)> Points(string key) =>
        Json[key]!.AsArray().Select(p => (p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList();
}

/// <summary>
/// Checks the settings given to a command against its description, so a mistake
/// (from a person or an AI) gives a clear message instead of a crash.
/// </summary>
public static class Validator
{
    public static JsonObject Check(JsonObject schema, JsonNode? args, string where = "input")
    {
        if (args is null) args = new JsonObject();
        if (args is not JsonObject given) throw new CommandException($"{where} must be an object");
        var props = schema["properties"] as JsonObject;
        if (schema["required"] is JsonArray required)
            foreach (var r in required)
                if (given[r!.GetValue<string>()] is null) throw new CommandException($"missing required setting \"{r}\"");
        var result = new JsonObject();
        foreach (var (key, value) in given)
        {
            if (props?[key] is not JsonObject spec) throw new CommandException($"unknown setting \"{key}\"");
            if (value is null) continue;
            result[key] = CheckValue(spec, value, key);
        }
        return result;
    }

    static string Show(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    static JsonNode CheckValue(JsonObject spec, JsonNode value, string path)
    {
        string type = spec["type"]?.GetValue<string>() ?? "";
        var kind = value.GetValueKind();
        switch (type)
        {
            case "number" or "integer":
            {
                double n;
                if (kind == JsonValueKind.Number) n = ToDouble(value);
                // Local AI models sometimes send "12" instead of 12.
                else if (kind != JsonValueKind.String || !double.TryParse(value.GetValue<string>().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out n))
                    throw new CommandException($"\"{path}\" must be a number");
                if (!double.IsFinite(n)) throw new CommandException($"\"{path}\" must be a number");
                if (type == "integer") n = Math.Floor(n + 0.5);
                if (spec["maximum"] is null && spec["type"]!.GetValue<string>() == "number" && Math.Abs(n) > 1_000_000) throw new CommandException($"\"{path}\" must be between -1000000 and 1000000");
                if (spec["minimum"] is { } min && n < ToDouble(min)) throw new CommandException($"\"{path}\" must be at least {Show(ToDouble(min))}");
                if (spec["maximum"] is { } max && n > ToDouble(max)) throw new CommandException($"\"{path}\" must be at most {Show(ToDouble(max))}");
                return JsonValue.Create(n);
            }
            case "string":
            {
                if (kind != JsonValueKind.String) throw new CommandException($"\"{path}\" must be text");
                string s = value.GetValue<string>();
                if (spec["enum"] is JsonArray options && !options.Any(o => o!.GetValue<string>() == s))
                    throw new CommandException($"\"{path}\" must be one of: {string.Join(", ", options.Select(o => o!.GetValue<string>()))}");
                if (spec["maxLength"] is { } longest && s.Length > ToDouble(longest)) throw new CommandException($"\"{path}\" is too long");
                if (spec["format"]?.GetValue<string>() == "color" && !CssColor.TryParse(s, out _))
                    throw new CommandException($"\"{path}\" is not a color Mnemosyne understands: {s}");
                return JsonValue.Create(s);
            }
            case "boolean":
            {
                if (kind is JsonValueKind.True or JsonValueKind.False) return JsonValue.Create(kind == JsonValueKind.True);
                if (kind == JsonValueKind.String && value.GetValue<string>() is "true" or "false") return JsonValue.Create(value.GetValue<string>() == "true");
                throw new CommandException($"\"{path}\" must be true or false");
            }
            case "array":
            {
                if (value is not JsonArray list) throw new CommandException($"\"{path}\" must be a list");
                if (spec["minItems"] is { } few && list.Count < ToDouble(few)) throw new CommandException($"\"{path}\" needs at least {few} items");
                if (spec["maxItems"] is { } many && list.Count > ToDouble(many)) throw new CommandException($"\"{path}\" can have at most {many} items");
                var items = (JsonObject)spec["items"]!;
                var result = new JsonArray();
                for (int i = 0; i < list.Count; i++)
                    result.Add(CheckValue(items, list[i] ?? throw new CommandException($"\"{path}[{i}]\" is empty"), $"{path}[{i}]"));
                return result;
            }
            case "object":
                return Check(spec, value, path);
            default:
                return value.DeepClone();
        }
    }

    static double ToDouble(JsonNode n)
    {
        var v = n.AsValue();
        if (v.TryGetValue(out double d)) return d;
        if (v.TryGetValue(out int i)) return i;
        if (v.TryGetValue(out long l)) return l;
        if (v.TryGetValue(out float f)) return f;
        if (v.TryGetValue(out decimal m)) return (double)m;
        return double.Parse(n.ToJsonString(), CultureInfo.InvariantCulture);
    }
}
