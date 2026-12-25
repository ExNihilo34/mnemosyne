using System.Text.Json.Nodes;

namespace Mnemosyne.Core;

/// <summary>A line something lines up with, in image pixels.</summary>
/// <param name="Upright">At x = At, from top to bottom; otherwise at y = At.</param>
public readonly record struct Guide(bool Upright, double At, double From, double To);

/// <summary>A guide line someone put on the picture: at x = At when it is upright, otherwise at y = At.</summary>
public readonly record struct RulerLine(bool Upright, int At)
{
    public bool FitsIn(int width, int height) => At >= 0 && At <= (Upright ? width : height);

    /// <summary>In order, each only once, and only those on the picture. At most 100 each way.</summary>
    public static IReadOnlyList<RulerLine> Tidy(IEnumerable<RulerLine> lines, int width, int height) =>
        [.. lines.Where(l => l.FitsIn(width, height)).Distinct().OrderBy(l => l.At).GroupBy(l => l.Upright).OrderByDescending(g => g.Key).SelectMany(g => g.Take(100))];
}

/// <summary>
/// Helps to put things in line while they are dragged: with the edges and the middle of the picture, and with other layers.
/// </summary>
public sealed class Snapping(IntRect picture, IEnumerable<IntRect> others, IReadOnlyList<RulerLine>? own = null)
{
    readonly IntRect[] boxes = [picture, .. others.Where(b => !b.IsEmpty)];

    /// <summary>How much further to go so that the box is in line with something, and what to show for it.</summary>
    /// <param name="reach">How close is close enough, in image pixels.</param>
    public (double Dx, double Dy, IReadOnlyList<Guide> Guides) Find(double x, double y, double w, double h, double reach)
    {
        double? dx = Best(x, w, reach, b => (b.X, b.W), true), dy = Best(y, h, reach, b => (b.Y, b.H), false);
        x += dx ?? 0;
        y += dy ?? 0;
        var lines = new List<Guide>();
        if (dx is not null) Lines(true, x, w, y, y + h);
        if (dy is not null) Lines(false, y, h, x, x + w);
        return (dx ?? 0, dy ?? 0, lines);

        void Lines(bool upright, double at, double size, double from, double to)
        {
            foreach (var b in boxes)
                foreach (double line in Spots(upright ? b.X : b.Y, upright ? b.W : b.H))
                    if (Spots(at, size).Any(s => Math.Abs(s - line) < 0.01))
                        Add(new Guide(upright, line, Math.Min(from, upright ? b.Y : b.X), Math.Max(to, upright ? b.Bottom : b.Right)));
            foreach (var l in own ?? [])
                if (l.Upright == upright && Spots(at, size).Any(s => Math.Abs(s - l.At) < 0.01))
                    Add(new Guide(upright, l.At, Math.Min(from, upright ? picture.Y : picture.X), Math.Max(to, upright ? picture.Bottom : picture.Right)));
        }

        void Add(Guide g)
        {
            int same = lines.FindIndex(l => l.Upright == g.Upright && l.At == g.At);
            if (same < 0) lines.Add(g);
            else lines[same] = g with { From = Math.Min(g.From, lines[same].From), To = Math.Max(g.To, lines[same].To) };
        }
    }

    static double[] Spots(double start, double size) => [start, start + size / 2, start + size];

    double? Best(double at, double size, double reach, Func<IntRect, (int Start, int Size)> side, bool upright)
    {
        double? best = null;
        foreach (var b in boxes)
        {
            var (start, length) = side(b);
            double[] mine = Spots(at, size), its = Spots(start, length);
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    if (i == 1 != (j == 1)) continue; // middles go with middles, edges with edges
                    Try(its[j] - mine[i]);
                }
        }
        foreach (var l in own ?? []) // a line someone put there is for edges and middles alike
            if (l.Upright == upright)
                foreach (double spot in Spots(at, size)) Try(l.At - spot);
        return best;

        void Try(double way)
        {
            if (Math.Abs(way) <= reach && !(Math.Abs(best ?? double.MaxValue) <= Math.Abs(way))) best = way;
        }
    }
}

public sealed partial class Editor
{
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Layer, Tuple<int, IntRect>> usedBoxes = [];

    /// <summary>The box around everything you see of a layer, without its outline and shadow.</summary>
    public IntRect SeenBox(Layer l)
    {
        if (l.Adjustment is not null) return default;
        if (usedBoxes.TryGetValue(l, out var known) && known.Item1 == l.Version) return known.Item2;
        var box = (l.Mask is null ? l.Pixels : l.Unhidden).Used();
        usedBoxes.AddOrUpdate(l, Tuple.Create(l.Version, box));
        return box;
    }

    /// <summary>What a layer that is being moved can line up with.</summary>
    public Snapping SnapsFor(Layer moving) => new(D.Bounds, D.Layers.Where(l => l != moving && l.Visible && l.Opacity > 0).Select(SeenBox).Where(b => b != D.Bounds), D.Lines);

    /// <summary>The topmost layer that can be seen at a place.</summary>
    public Layer? LayerAt(int x, int y)
    {
        if (!D.Bounds.Contains(x, y)) return null;
        return D.Layers.LastOrDefault(l => l.Visible && l.Opacity > 0 && l.Adjustment is null && There(l) && (Compositor.BaseOf(D.Layers, l) is not { } on || on.Visible && There(on.Bare)));
        bool There(Layer l) => l.Shown.Data[y * l.Shown.Stride + x * 4 + 3] >= 26;
    }

    void AddGuideCommand(Dictionary<string, Func<Args, JsonObject?>> h) => h["set_guides"] = a =>
    {
        var d = D;
        IEnumerable<RulerLine> Of(string key, bool upright) => a.Has(key) ? a.Numbers(key).Select(n => new RulerLine(upright, (int)Math.Round(n))) : d.Lines.Where(l => l.Upright == upright);
        var (before, after) = (d.Lines, RulerLine.Tidy(Of("vertical", true).Concat(Of("horizontal", false)), d.Width, d.Height));
        if (!before.SequenceEqual(after))
        {
            void Apply(IReadOnlyList<RulerLine> lines)
            {
                d.Lines = lines;
                Edited(Change.Guides, default);
            }
            Apply(after);
            History.Record(new HistoryEntry("Guides", () => Apply(before), () => Apply(after)));
        }
        return Ok(("vertical", LinesJson(after, true)), ("horizontal", LinesJson(after, false)));
    };

    internal static JsonArray LinesJson(IEnumerable<RulerLine> lines, bool upright) => new([.. lines.Where(l => l.Upright == upright).Select(l => (JsonNode)l.At)]);

    void AddAlignCommand(Dictionary<string, Func<Args, JsonObject?>> h) => h["align_layer"] = a =>
    {
        var l = WithPixels(Target(a));
        string across = a.Text("horizontal", "none"), down = a.Text("vertical", "none");
        if (across == "none" && down == "none") throw new CommandException("say where to: horizontal, vertical or both");
        var box = D.Selection is null ? SeenBox(l) : PieceToTransform(l)?.Box ?? default;
        if (box.IsEmpty) throw new CommandException(D.Selection is null ? $"there is nothing on \"{l.Name}\"" : $"nothing on \"{l.Name}\" is selected");
        static int To(string where, int size, int of, int now) => where switch { "left" or "top" => 0, "center" or "middle" => (int)Math.Floor((of - size) / 2.0), "right" or "bottom" => of - size, _ => now };
        int x = To(across, box.W, D.Width, box.X), y = To(down, box.H, D.Height, box.Y);
        if (x != box.X || y != box.Y) History.Grouped("Align", () => MoveLayer(l, x - box.X, y - box.Y));
        return Ok(("layer_id", l.Id), ("x", x), ("y", y), ("width", box.W), ("height", box.H));
    };
}
