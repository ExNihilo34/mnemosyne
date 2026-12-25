using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace Mnemosyne.Core;

/// <summary>
/// An outline and a shadow around whatever is on a layer. They are drawn fresh from the layer every time it changes,
/// so words stay editable and paint stays paint. The names match the project file format.
/// </summary>
public sealed record LayerEffects
{
    public const double MaxOutline = 100, MaxDistance = 300, MaxSoftness = 200;

    /// <summary>In pixels. 0 = no outline.</summary>
    [JsonPropertyName("outline_width")] public double OutlineWidth { get; init; }
    [JsonPropertyName("outline_color")] public string OutlineColor { get; init; } = "#ffffff";
    /// <summary>0 = no shadow, 1 = as strong as it gets.</summary>
    [JsonPropertyName("shadow_strength")] public double ShadowStrength { get; init; }
    [JsonPropertyName("shadow_color")] public string ShadowColor { get; init; } = "#000000";
    [JsonPropertyName("shadow_distance")] public double ShadowDistance { get; init; } = 10;
    /// <summary>Where the shadow falls, in degrees: 0 = right, 90 = down.</summary>
    [JsonPropertyName("shadow_angle")] public double ShadowAngle { get; init; } = 45;
    [JsonPropertyName("shadow_softness")] public double ShadowSoftness { get; init; } = 10;

    [JsonIgnore] public bool HasOutline => OutlineWidth > 0;
    [JsonIgnore] public bool HasShadow => ShadowStrength > 0;
    [JsonIgnore] public bool Any => HasOutline || HasShadow;

    /// <summary>How far outside the painted parts something can show, in pixels.</summary>
    [JsonIgnore] public int Reach => (int)Math.Ceiling(OutlineWidth + (HasShadow ? ShadowDistance + ShadowSoftness * 1.5 : 0)) + 3;

    /// <summary>The same with every number inside its limits, and colors that exist. For files from elsewhere.</summary>
    public LayerEffects Checked() => this with
    {
        OutlineWidth = Within(OutlineWidth, 0, MaxOutline), OutlineColor = Known(OutlineColor, "#ffffff"),
        ShadowStrength = Within(ShadowStrength, 0, 1), ShadowColor = Known(ShadowColor, "#000000"),
        ShadowDistance = Within(ShadowDistance, 0, MaxDistance), ShadowAngle = Within(ShadowAngle, -360, 360), ShadowSoftness = Within(ShadowSoftness, 0, MaxSoftness),
    };

    static double Within(double v, double min, double max) => double.IsFinite(v) ? Math.Clamp(v, min, max) : min;
    static string Known(string? color, string otherwise) => color is not null && CssColor.TryParse(color, out _) ? color : otherwise;

    /// <summary>For when the whole picture gets bigger or smaller.</summary>
    public LayerEffects Scaled(double by) => (this with { OutlineWidth = OutlineWidth * by, ShadowDistance = ShadowDistance * by, ShadowSoftness = ShadowSoftness * by }).Checked();

    /// <summary>Draws the layer with its effects into the given part of another picture of the same size.</summary>
    public void Draw(Raster from, Raster to, IntRect area)
    {
        area = area.Intersect(from.Bounds());
        if (area.IsEmpty) return;
        for (int y = area.Y; y < area.Bottom; y++) to.Row(y).Slice(area.X, area.W).Clear();
        var used = Used(from, area.Grow(Reach).Intersect(from.Bounds()));
        area = area.Intersect(used.Grow(Reach));
        if (used.IsEmpty || area.IsEmpty) return;

        if (Full(from, area))
        {
            for (int y = area.Y; y < area.Bottom; y++) from.Row(y).Slice(area.X, area.W).CopyTo(to.Row(y).Slice(area.X, area.W)); // nothing can show through
            return;
        }

        // A piece just big enough for everything that can reach the area.
        var box = used.Union(area);
        var piece = new Raster(box.W, box.H);
        for (int y = used.Y; y < used.Bottom; y++) from.Row(y).Slice(used.X, used.W).CopyTo(piece.Row(y - box.Y)[(used.X - box.X)..]);
        if (HasOutline) AddOutline(piece, OutlineWidth, CssColor.Parse(OutlineColor));
        if (HasShadow)
        {
            double turn = ShadowAngle * Math.PI / 180;
            float sigma = (float)(ShadowSoftness / 2);
            var c = CssColor.Parse(ShadowColor);
            var under = new Raster(box.W, box.H);
            under.Draw(canvas =>
            {
                canvas.ClipRect(SKRect.Create(area.X - box.X, area.Y - box.Y, area.W, area.H));
                using var image = piece.AsImage();
                using var filter = SKImageFilter.CreateDropShadowOnly((float)(Math.Cos(turn) * ShadowDistance), (float)(Math.Sin(turn) * ShadowDistance), sigma, sigma, c.WithAlpha((byte)Math.Round(c.Alpha * ShadowStrength)));
                using var paint = new SKPaint { ImageFilter = filter };
                canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default, paint);
                canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default);
            });
            piece = under;
        }
        for (int y = area.Y; y < area.Bottom; y++) piece.Row(y - box.Y).Slice(area.X - box.X, area.W).CopyTo(to.Row(y).Slice(area.X, area.W));
    }

    /// <summary>Nothing inside r is see-through, so there is no room for an outline or a shadow.</summary>
    public static bool Full(Raster px, IntRect r)
    {
        for (int y = r.Y; y < r.Bottom; y++)
            foreach (uint p in px.Row(y).Slice(r.X, r.W))
                if (p < 0xFF000000) return false;
        return true;
    }

    /// <summary>The smallest box around everything painted inside r.</summary>
    static IntRect Used(Raster px, IntRect r)
    {
        int top = r.Bottom, bottom = r.Y, left = r.Right, right = r.X;
        for (int y = r.Y; y < r.Bottom; y++)
        {
            var row = px.Row(y).Slice(r.X, r.W);
            int first = row.IndexOfAnyExcept(0u);
            if (first < 0) continue;
            (top, bottom) = (Math.Min(top, y), y + 1);
            (left, right) = (Math.Min(left, r.X + first), Math.Max(right, r.X + row.LastIndexOfAnyExcept(0u) + 1));
        }
        return IntRect.FromEdges(left, top, right, bottom);
    }

    /// <summary>
    /// Puts a color behind everything that is closer to the painted parts than the width. The distance is measured exactly
    /// (Felzenszwalb and Huttenlocher), so corners come out round. A pixel that is only half painted reaches half as far, so it stays smooth.
    /// </summary>
    static void AddOutline(Raster px, double width, SKColor color)
    {
        int w = px.Width, h = px.Height;
        const float far = 1e12f;
        var d = new float[w * h];
        var near = new int[w * h]; // in the end: the row of the nearest painted pixel. First its column
        var column = new int[w * h];
        Par.Rows(h, (y0, y1) =>
        {
            var (line, spot, edge, result, from) = (new float[w], new int[w], new float[w + 1], new float[w], new int[w]);
            for (int y = y0; y < y1; y++)
            {
                for (int x = 0; x < w; x++) line[x] = px.Data[y * px.Stride + x * 4 + 3] == 0 ? far : 0;
                Nearest(line, spot, edge, result, from, w);
                Array.Copy(result, 0, d, y * w, w);
                Array.Copy(from, 0, column, y * w, w);
            }
        });
        Par.Rows(w, (x0, x1) =>
        {
            var (line, spot, edge, result, from) = (new float[h], new int[h], new float[h + 1], new float[h], new int[h]);
            for (int x = x0; x < x1; x++)
            {
                for (int y = 0; y < h; y++) line[y] = d[y * w + x];
                Nearest(line, spot, edge, result, from, h);
                for (int y = 0; y < h; y++) (d[y * w + x], near[y * w + x]) = (result[y], from[y]);
            }
        });
        var alpha = new byte[w * h]; // as it was before the outline
        for (int i = 0; i < alpha.Length; i++) alpha[i] = px.Data[i * 4 + 3];
        Par.Rows(h, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * px.Stride + x * 4;
                    int open = 255 - alpha[y * w + x];
                    if (open == 0) continue;
                    int row = near[y * w + x] * w;
                    double cover = Math.Clamp(width + alpha[row + column[row + x]] / 255.0 - Math.Sqrt(d[y * w + x]), 0, 1) * color.Alpha / 255.0 * open;
                    if (cover <= 0) continue;
                    px.Data[i] = (byte)Math.Min(255, px.Data[i] + color.Blue * cover / 255 + 0.5);
                    px.Data[i + 1] = (byte)Math.Min(255, px.Data[i + 1] + color.Green * cover / 255 + 0.5);
                    px.Data[i + 2] = (byte)Math.Min(255, px.Data[i + 2] + color.Red * cover / 255 + 0.5);
                    px.Data[i + 3] = (byte)Math.Min(255, px.Data[i + 3] + cover + 0.5);
                }
        });
    }

    /// <summary>For every place on a line: the smallest of value + squared distance, and which place it comes from.</summary>
    static void Nearest(float[] f, int[] v, float[] z, float[] result, int[] from, int n)
    {
        int k = 0;
        v[0] = 0;
        z[0] = float.NegativeInfinity;
        z[1] = float.PositiveInfinity;
        for (int q = 1; q < n; q++)
        {
            float s;
            do
            {
                int r = v[k];
                s = (float)((f[q] - f[r] + ((double)q * q - (double)r * r)) / (q - r) / 2);
            }
            while (s <= z[k] && --k >= 0);
            k++;
            v[k] = q;
            z[k] = s;
            z[k + 1] = float.PositiveInfinity;
        }
        for (int q = 0, j = 0; q < n; q++)
        {
            while (z[j + 1] < q) j++;
            float away = q - v[j];
            (result[q], from[q]) = (f[v[j]] + away * away, v[j]);
        }
    }
}

public sealed partial class Editor
{
    void AddEffectCommands(Dictionary<string, Func<Args, JsonObject?>> h) => h["set_layer_effects"] = a =>
    {
        var l = WithPixels(Target(a));
        var e = new LayerEffects
        {
            OutlineWidth = a.Num("outline_width", 0), OutlineColor = a.Text("outline_color") ?? "#ffffff",
            ShadowStrength = a.Num("shadow_strength", 0), ShadowColor = a.Text("shadow_color") ?? "#000000",
            ShadowDistance = a.Num("shadow_distance", 10), ShadowAngle = a.Num("shadow_angle", 45), ShadowSoftness = a.Num("shadow_softness", 10),
        }.Checked();
        SetEffects(l, e.Any ? e : null, e.Any ? "Outline and Shadow" : "Remove Outline and Shadow");
        return Ok(("layer_id", l.Id), ("outline", e.HasOutline), ("shadow", e.HasShadow));
    };

    void SetEffects(Layer l, LayerEffects? next, string label)
    {
        var d = D;
        var was = l.Effects;
        if (was == next) return;
        void Apply(LayerEffects? e)
        {
            l.SetEffects(e);
            Edited(Change.Layers | Change.Pixels, d.Bounds);
        }
        Apply(next);
        _ = l.Shown; // drawn here, so the window doesn't have to wait for it
        History.Record(new HistoryEntry(label, () => Apply(was), () => Apply(next)));
    }

    /// <summary>Shows other effects for a moment, while their window is open. Nothing is remembered.</summary>
    public void TryEffects(Layer l, LayerEffects? e)
    {
        l.SetEffects(e);
        Notify(Change.Pixels, D.Bounds);
        Flush();
    }

    /// <summary>Makes the look of a layer (mask, outline, shadow) its real pixels.</summary>
    int MergeLook(Layer l, string label)
    {
        if (l.Effects is null) return MergeMask(l, label);
        var shown = l.Shown.Clone();
        if (l.Mask is not null) SetMask(l, null, true, label);
        SetEffects(l, null, label);
        Paint(l, label, (px, area) => px.WriteRegion(area, shown.CopyRegion(area)), clip: false);
        return 0;
    }
}
