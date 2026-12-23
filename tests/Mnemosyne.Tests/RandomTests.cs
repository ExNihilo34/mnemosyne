using System.Text.Json.Nodes;
using Mnemosyne.Core;

namespace Mnemosyne.Tests;

/// <summary>
/// Hundreds of random commands, with sensible, odd and silly settings. Whatever comes, nothing may crash,
/// a command that fails may leave no trace, and undo must bring back exactly what was there.
/// </summary>
public class RandomTests
{
    static readonly string[] Skip = ["generate_image", "new_document", "view_canvas"];
    static readonly string[] Colors = ["red", "#00ff0080", "white", "black", "transparent", "#123", "rgb(10, 200, 30)", "no such color"];
    static readonly string[] Paths = ["M10 10 C 40 80 80 80 110 10 Z", "M0 0 L500 500", "M5 5", "nonsense", "M20 20 h30 v30 h-30 z M25 25 h10 v10 h-10 z"];

    static readonly JsonArray Commands = JsonNode.Parse(File.ReadAllText(Path.Combine(Root, "src", "Mnemosyne.Core", "Resources", "commands.json")))!.AsArray();

    static string Root
    {
        get
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(d.FullName, "VERSION"))) d = d.Parent!;
            return d.FullName;
        }
    }

    static JsonNode? Make(JsonObject schema, string name, Random r, Editor ed)
    {
        if (schema["enum"] is JsonArray choices) return choices[r.Next(choices.Count)]!.DeepClone();
        switch (schema["type"]!.GetValue<string>())
        {
            case "boolean": return r.Next(2) == 0;
            case "number" or "integer":
                bool whole = schema["type"]!.GetValue<string>() == "integer";
                double? min = schema["minimum"]?.GetValue<double>(), max = schema["maximum"]?.GetValue<double>();
                double v = r.Next(12) switch
                {
                    0 => min ?? -1e6, 1 => max is { } m && (name is "width" or "height" || m > 5000) ? 300 : max ?? 1e6, 2 => 0, 3 => -r.Next(200), 4 when min is null && max is null => 1e12,
                    _ => min is { } a && max is { } b ? a + (Math.Min(b, a + 400) - a) * r.NextDouble() : (min ?? -20) + r.NextDouble() * 160,
                };
                return whole ? (JsonNode)(int)Math.Clamp(v, -1e9, 1e9) : v;
            case "string":
                return name switch
                {
                    "layer_id" => r.Next(20) == 0 ? "layer-none" : ed.Doc!.Layers[r.Next(ed.Doc.Layers.Count)].Id,
                    "d" => Paths[r.Next(Paths.Length)],
                    "text" => new[] { "Hello", "Two\nlines", " ", "Grüße 你好 🙂", new string('W', 300) }[r.Next(5)],
                    "name" => "Name " + r.Next(9),
                    "font" => r.Next(2) == 0 ? "Arial" : "No such font",
                    _ => Colors[r.Next(Colors.Length)],
                };
            case "array":
                int count = Math.Clamp(r.Next(6), schema["minItems"]?.GetValue<int>() ?? 0, schema["maxItems"]?.GetValue<int>() ?? 6);
                return new JsonArray([.. Enumerable.Range(0, count).Select(_ => Make(schema["items"]!.AsObject(), name, r, ed))]);
            default:
                var o = new JsonObject();
                var must = schema["required"]?.AsArray().Select(x => x!.GetValue<string>()).ToHashSet() ?? [];
                foreach (var (key, s) in schema["properties"]?.AsObject() ?? [])
                    if (must.Contains(key) ? r.Next(40) != 0 : r.Next(5) < 2) o[key] = Make(s!.AsObject(), key, r, ed);
                return o;
        }
    }

    public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 12).Select(i => new object[] { i });

    [Theory, MemberData(nameof(Seeds))]
    public void Nothing_crashes_and_undo_is_exact(int seed)
    {
        var r = new Random(seed);
        var ed = EngineTests.Busy();
        var known = Commands.Select(c => c!.AsObject()).Where(c => !Skip.Contains(c["name"]!.GetValue<string>())).ToArray();
        var log = new List<string>();
        int worked = 0;
        for (int i = 0; i < 100; i++)
        {
            var c = known[r.Next(known.Length)];
            string name = c["name"]!.GetValue<string>();
            var args = Make(c["params"]!.AsObject(), "", r, ed)!.AsObject();
            if (r.Next(4) == 0) ed.WorkOnMask(r.Next(2) == 0);
            log.Add($"{name} {args.ToJsonString()}{(ed.Doc!.MaskActive ? " (on the mask)" : "")}");
            string before = EngineTests.State(ed);
            int steps = ed.History.Done.Count;
            string Story() => $"seed {seed}, step {i}: " + string.Join("\n", log.TakeLast(6));
            try
            {
                ed.Execute(name, args);
                worked++;
            }
            catch (CommandException e)
            {
                Assert.True(before == EngineTests.State(ed) && steps == ed.History.Done.Count, $"failed with \"{e.Message}\" but changed something\n{Story()}");
                Assert.False(string.IsNullOrWhiteSpace(e.Message) || e.Message.Contains("Exception"), Story());
                continue;
            }
            catch (Exception e)
            {
                Assert.Fail($"{e.GetType().Name}: {e.Message}\n{Story()}\n{e.StackTrace}");
            }
            string after = EngineTests.State(ed);
            Assert.True(ed.Doc.Layers.Count > 0 && ed.Doc.Layers.All(l => (l.Pixels.Width, l.Pixels.Height) == (ed.Doc.Width, ed.Doc.Height) && (l.Mask is null || (l.Mask.Pixels.Width, l.Mask.Pixels.Height) == (ed.Doc.Width, ed.Doc.Height))), $"a layer has the wrong size\n{Story()}");
            ed.Doc.Composite();
            if (ed.History.Done.Count == steps)
            {
                Assert.True(before == after || name == "select_layer", $"changed something that can't be undone\n{Story()}");
                continue;
            }
            ed.Undo();
            Assert.True(before == EngineTests.State(ed), $"undo didn't bring back what was there\n{Story()}\nbefore {before}\nnow    {EngineTests.State(ed)}");
            ed.Redo();
            Assert.True(after == EngineTests.State(ed), $"redo didn't repeat it\n{Story()}\nafter {after}\nnow   {EngineTests.State(ed)}");
            if (ed.Doc.Layers.Count > 8 || (long)ed.Doc.Width * ed.Doc.Height is > 300_000 or < 100) ed = EngineTests.Busy();
        }
        Assert.True(worked > 100 / 3, $"only {worked} commands did something");
    }
}
