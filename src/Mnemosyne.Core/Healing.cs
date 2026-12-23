using System.Runtime.Intrinsics;

namespace Mnemosyne.Core;

/// <summary>
/// The Healing Brush: makes a spot or a small object disappear by filling it with matching pieces from around it.
/// The method is known as PatchMatch image completion (Barnes 2009, Wexler 2007): every little square that touches the hole
/// looks for the most similar square outside it, the hole becomes the average of what those squares say, and this is
/// repeated from a tiny version of the picture up to the full size. The result is the same every time.
/// </summary>
public static class Healing
{
    const int Half = 3; // squares of 7 x 7 pixels
    const int MostPixels = 160_000; // the search works on a version of about this size; bigger pictures get its answer enlarged

    /// <summary>Fills the hole (every place where the mask is not 0) in place. False when there is nothing around it to learn from.</summary>
    public static bool Fill(PixelBuffer picture, byte[] hole)
    {
        int w = picture.Width, h = picture.Height;
        if (!hole.AsSpan().ContainsAnyExcept((byte)0)) return true;
        var full = new Level(w, h, ToFloats(picture), ToFlags(hole));
        var levels = new List<Level> { full };
        while (levels[^1] is { } last && Math.Min(last.W, last.H) > 24 && last.HoleSize > 12) levels.Add(last.Smaller());
        while (levels.Count > 1 && !levels[^1].HasSource) levels.RemoveAt(levels.Count - 1);
        if (!levels[^1].HasSource) return false;

        levels[^1].FillFromEdges();
        int[]? match = null;
        for (int i = levels.Count - 1; i >= 0; i--)
        {
            var level = levels[i];
            bool big = (long)level.W * level.H > MostPixels && match is not null;
            match = match is null ? level.Guess() : level.Enlarge(match, levels[i + 1]);
            if (i < levels.Count - 1) level.Vote(match);
            int rounds = big ? 1 : i == levels.Count - 1 ? 12 : Math.Max(3, 7 - (levels.Count - 1 - i));
            for (int round = 0; round < rounds; round++)
            {
                level.Search(match, big ? 1 : 3, big ? 2 : Math.Max(level.W, level.H), round);
                level.Vote(match, last: i == 0 && round == rounds - 1);
            }
        }
        full.MatchEdges(match!);
        Write(full, picture, hole);
        return true;
    }

    static float[] ToFloats(PixelBuffer p)
    {
        // Colors count as much as they are visible, so see-through pixels don't bring in a made-up color.
        var f = new float[p.Width * p.Height * 4];
        Par.Rows(p.Height, (y0, y1) =>
        {
            for (int i = y0 * p.Width * 4; i < y1 * p.Width * 4; i += 4)
            {
                float a = p.Data[i + 3] / 255f;
                (f[i], f[i + 1], f[i + 2], f[i + 3]) = (p.Data[i] * a, p.Data[i + 1] * a, p.Data[i + 2] * a, p.Data[i + 3]);
            }
        });
        return f;
    }

    static bool[] ToFlags(byte[] hole)
    {
        var f = new bool[hole.Length];
        for (int i = 0; i < f.Length; i++) f[i] = hole[i] != 0;
        return f;
    }

    static void Write(Level from, PixelBuffer to, byte[] hole)
    {
        for (int i = 0; i < hole.Length; i++)
        {
            if (hole[i] == 0) continue;
            int o = i * 4;
            float a = Math.Clamp(from.Color[o + 3], 0, 255);
            for (int c = 0; c < 3; c++) to.Data[o + c] = a < 0.5f ? (byte)0 : (byte)Math.Clamp(from.Color[o + c] * 255 / a + 0.5f, 0, 255);
            to.Data[o + 3] = (byte)(a + 0.5f);
        }
    }

    /// <summary>The picture at one size.</summary>
    sealed class Level
    {
        public readonly int W, H;
        public readonly float[] Color; // blue, green, red, alpha
        readonly bool[] hole;
        readonly bool[] source; // the middle of a square without a single pixel of the hole
        readonly int[] targets; // the middles of all squares that touch the hole
        readonly int[] places; // every place a square can come from
        public readonly int HoleSize; // the smaller side of the hole

        public Level(int w, int h, float[] color, bool[] hole)
        {
            (W, H, Color, this.hole) = (w, h, color, hole);
            source = new bool[w * h];
            var near = Near();
            var (inside, usable) = (new List<int>(), new List<int>());
            int x0 = w, x1 = -1, y0 = h, y1 = -1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (hole[i]) (x0, x1, y0, y1) = (Math.Min(x0, x), Math.Max(x1, x), Math.Min(y0, y), Math.Max(y1, y));
                    if (near[i]) inside.Add(i);
                    else if (x >= Half && y >= Half && x < w - Half && y < h - Half)
                    {
                        source[i] = true;
                        usable.Add(i);
                    }
                }
            (targets, places) = ([.. inside], [.. usable]);
            HoleSize = Math.Min(x1 - x0, y1 - y0) + 1;
        }

        public bool HasSource => places.Length > 0;

        /// <summary>Where a 7 x 7 square would touch the hole.</summary>
        bool[] Near()
        {
            var across = new bool[W * H];
            var near = new bool[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    if (hole[y * W + x])
                        for (int k = Math.Max(0, x - Half); k <= Math.Min(W - 1, x + Half); k++) across[y * W + k] = true;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    if (across[y * W + x])
                        for (int k = Math.Max(0, y - Half); k <= Math.Min(H - 1, y + Half); k++) near[k * W + x] = true;
            return near;
        }

        public Level Smaller()
        {
            int w = (W + 1) / 2, h = (H + 1) / 2;
            var color = new float[w * h * 4];
            var gap = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int n = 0, o = (y * w + x) * 4;
                    float b = 0, g = 0, r = 0, a = 0;
                    for (int j = y * 2; j < Math.Min(H, y * 2 + 2); j++)
                        for (int i = x * 2; i < Math.Min(W, x * 2 + 2); i++)
                        {
                            if (hole[j * W + i]) gap[y * w + x] = true;
                            else
                            {
                                int s = (j * W + i) * 4;
                                (b, g, r, a, n) = (b + Color[s], g + Color[s + 1], r + Color[s + 2], a + Color[s + 3], n + 1);
                            }
                        }
                    if (n > 0) (color[o], color[o + 1], color[o + 2], color[o + 3]) = (b / n, g / n, r / n, a / n);
                }
            return new Level(w, h, color, gap);
        }

        /// <summary>A first idea for the smallest size: the colors at the edge flow into the hole.</summary>
        public void FillFromEdges()
        {
            var known = hole.Select(x => !x).ToArray();
            var open = Enumerable.Range(0, W * H).Where(i => hole[i]).ToList();
            while (open.Count > 0)
            {
                var ready = new List<(int At, float B, float G, float R, float A)>();
                foreach (int i in open)
                {
                    int x = i % W, y = i / W, n = 0;
                    float b = 0, g = 0, r = 0, a = 0;
                    for (int v = Math.Max(0, y - 1); v <= Math.Min(H - 1, y + 1); v++)
                        for (int u = Math.Max(0, x - 1); u <= Math.Min(W - 1, x + 1); u++)
                        {
                            int s = v * W + u;
                            if (!known[s]) continue;
                            (b, g, r, a, n) = (b + Color[s * 4], g + Color[s * 4 + 1], r + Color[s * 4 + 2], a + Color[s * 4 + 3], n + 1);
                        }
                    if (n > 0) ready.Add((i, b / n, g / n, r / n, a / n));
                }
                if (ready.Count == 0) return;
                foreach (var (i, b, g, r, a) in ready)
                {
                    (Color[i * 4], Color[i * 4 + 1], Color[i * 4 + 2], Color[i * 4 + 3]) = (b, g, r, a);
                    known[i] = true;
                }
                open.RemoveAll(i => known[i]);
            }
        }

        static uint Mix(uint n)
        {
            n = (n ^ (n >> 16)) * 0x45D9F3B;
            n = (n ^ (n >> 16)) * 0x45D9F3B;
            return n ^ (n >> 16);
        }

        public int[] Guess()
        {
            var match = new int[W * H];
            foreach (int t in targets) match[t] = places[Mix((uint)t + 1) % places.Length];
            return match;
        }

        /// <summary>The answer for the half-size picture, as a start for this one.</summary>
        public int[] Enlarge(int[] small, Level from)
        {
            var match = new int[W * H];
            Par.Rows(targets.Length, (a, b) =>
            {
                for (int n = a; n < b; n++)
                {
                    int t = targets[n], x = t % W, y = t / W, s = small[y / 2 * from.W + x / 2];
                    int px = Math.Clamp(s % from.W * 2 + (x & 1), Half, W - 1 - Half), py = Math.Clamp(s / from.W * 2 + (y & 1), Half, H - 1 - Half);
                    int found = py * W + px;
                    match[t] = s != 0 && source[found] ? found : places[Mix((uint)t + 7) % places.Length];
                }
            }, 512);
            return match;
        }

        /// <summary>How different the square around one place is from the square around another.</summary>
        float Difference(int t, int s, float enough)
        {
            int tx = t % W, ty = t / W;
            float sum = 0;
            int n = 0;
            for (int j = -Half; j <= Half; j++)
            {
                int y = ty + j;
                if (y < 0 || y >= H) continue;
                int from = Math.Max(-Half, -tx), to = Math.Min(Half, W - 1 - tx);
                int a = (y * W + tx + from) * 4, b = (s + j * W + from) * 4, length = (to - from + 1) * 4;
                sum += Distance(Color.AsSpan(a, length), Color.AsSpan(b, length));
                n += to - from + 1;
                if (sum > enough * 49) return float.MaxValue;
            }
            return sum / n;
        }

        static float Distance(Span<float> a, Span<float> b)
        {
            float sum = 0;
            int i = 0;
            for (; i <= a.Length - 8; i += 8)
            {
                var d = Vector256.Create<float>(a.Slice(i, 8)) - Vector256.Create<float>(b.Slice(i, 8));
                sum += Vector256.Sum(d * d);
            }
            for (; i < a.Length; i++) sum += (a[i] - b[i]) * (a[i] - b[i]);
            return sum;
        }

        /// <summary>Improves every match: tries what the neighbors found, then random places ever closer to the best one.</summary>
        public void Search(int[] match, int rounds, int reach, int seed)
        {
            for (int round = 0; round < rounds; round++)
            {
                var before = (int[])match.Clone();
                int step = 1 << Math.Max(0, 2 - round % 3); // look at neighbors 4, 2 and 1 away
                int turn = seed * 31 + round;
                Par.Rows(targets.Length, (a, b) =>
                {
                    for (int n = a; n < b; n++)
                    {
                        int t = targets[n], x = t % W, y = t / W, best = before[t];
                        float least = Difference(t, best, float.MaxValue / 64);
                        void Try(int s)
                        {
                            if (s == best || !source[s]) return;
                            float d = Difference(t, s, least);
                            if (d < least) (best, least) = (s, d);
                        }
                        void Neighbor(int u, int v)
                        {
                            if (u < 0 || v < 0 || u >= W || v >= H) return;
                            int s = before[v * W + u];
                            if (s == 0) return;
                            int sx = s % W + x - u, sy = s / W + y - v;
                            if (sx >= Half && sy >= Half && sx < W - Half && sy < H - Half) Try(sy * W + sx);
                        }
                        Neighbor(x - step, y);
                        Neighbor(x + step, y);
                        Neighbor(x, y - step);
                        Neighbor(x, y + step);
                        uint chance = Mix((uint)(t * 7919 + turn * 104729 + 13));
                        for (int r = reach; r >= 1; r /= 2)
                        {
                            chance = Mix(chance + 0x9E3779B9);
                            int sx = best % W + (int)(chance % (uint)(2 * r + 1)) - r, sy = best / W + (int)((chance >> 12) % (uint)(2 * r + 1)) - r;
                            if (sx >= Half && sy >= Half && sx < W - Half && sy < H - Half) Try(sy * W + sx);
                        }
                        match[t] = best;
                    }
                }, 64);
            }
        }

        /// <summary>Every pixel of the hole becomes the average of what the squares over it say; better matches count more.</summary>
        public void Vote(int[] match, bool last = false)
        {
            var good = new float[W * H];
            var all = new float[targets.Length];
            Par.Rows(targets.Length, (a, b) =>
            {
                for (int n = a; n < b; n++) all[n] = Difference(targets[n], match[targets[n]], float.MaxValue / 64);
            }, 64);
            var sorted = (float[])all.Clone();
            Array.Sort(sorted);
            float usual = Math.Max(1, sorted[sorted.Length * 3 / 4]) * (last ? 0.2f : 1); // three out of four are at least this good; at the end only the best count, which keeps it crisp
            for (int n = 0; n < all.Length; n++) good[targets[n]] = MathF.Exp(-all[n] / (2 * usual)) + 1e-6f;
            var next = Said(match, good, inHole: true);
            foreach (var (i, b, g, r, a) in next) (Color[i * 4], Color[i * 4 + 1], Color[i * 4 + 2], Color[i * 4 + 3]) = (b, g, r, a);
        }

        List<(int At, float B, float G, float R, float A)> Said(int[] match, float[]? good, bool inHole)
        {
            var places = targets.Where(t => hole[t] == inHole).ToArray();
            var result = new (int, float, float, float, float)[places.Length];
            Par.Rows(places.Length, (from, to) =>
            {
                for (int n = from; n < to; n++)
                {
                    int i = places[n], x = i % W, y = i / W;
                    float b = 0, g = 0, r = 0, a = 0, sum = 0;
                    for (int j = Math.Max(-Half, -y); j <= Math.Min(Half, H - 1 - y); j++)
                        for (int k = Math.Max(-Half, -x); k <= Math.Min(Half, W - 1 - x); k++)
                        {
                            int t = i + j * W + k, s = match[t];
                            if (s == 0) continue;
                            float weight = (good?[t] ?? 1) / (1 + j * j + k * k); // squares right above the pixel know best
                            int o = (s - j * W - k) * 4;
                            (b, g, r, a, sum) = (b + Color[o] * weight, g + Color[o + 1] * weight, r + Color[o + 2] * weight, a + Color[o + 3] * weight, sum + weight);
                        }
                    if (sum == 0) sum = 1;
                    result[n] = (i, b / sum, g / sum, r / sum, a / sum);
                }
            }, 64);
            return [.. result];
        }

        /// <summary>
        /// The pieces can come from a brighter or darker place. The difference is measured just around the hole
        /// and spread smoothly over it, so no edge is left.
        /// </summary>
        public void MatchEdges(int[] match)
        {
            // Just outside the hole both are known: what the pieces say, and what is really there.
            var ring = Said(match, null, inHole: false).Where(r => Touches(r.At)).ToArray();
            if (ring.Length == 0) return;
            int w = W, h = H;
            var sum = new float[w * h * 5];
            foreach (var (i, b, g, r, a) in ring)
            {
                int o = i * 5;
                (sum[o], sum[o + 1], sum[o + 2], sum[o + 3], sum[o + 4]) = (Color[i * 4] - b, Color[i * 4 + 1] - g, Color[i * 4 + 2] - r, Color[i * 4 + 3] - a, 1);
            }
            var spread = Spread(sum, w, h);
            for (int i = 0; i < w * h; i++)
                if (hole[i])
                    for (int c = 0; c < 4; c++) Color[i * 4 + c] += spread[i * 5 + c];
        }

        bool Touches(int i)
        {
            int x = i % W, y = i / W;
            for (int v = Math.Max(0, y - 1); v <= Math.Min(H - 1, y + 1); v++)
                for (int u = Math.Max(0, x - 1); u <= Math.Min(W - 1, x + 1); u++)
                    if (hole[v * W + u]) return true;
            return false;
        }

        /// <summary>Fills the gaps between known values smoothly: down to a tiny size and up again. The fifth number says how sure a value is.</summary>
        static float[] Spread(float[] f, int w, int h)
        {
            if (w <= 2 && h <= 2)
            {
                var all = new float[5];
                for (int i = 0; i < f.Length; i++) all[i % 5] += f[i];
                var same = new float[f.Length];
                for (int i = 0; i < f.Length; i++) same[i] = all[4] > 0 ? all[i % 5] / all[4] : 0;
                return same;
            }
            int sw = (w + 1) / 2, sh = (h + 1) / 2;
            var small = new float[sw * sh * 5];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    for (int c = 0; c < 5; c++) small[(y / 2 * sw + x / 2) * 5 + c] += f[(y * w + x) * 5 + c];
            for (int i = 0; i < small.Length; i += 5)
                if (small[i + 4] > 1)
                {
                    for (int c = 0; c < 4; c++) small[i + c] /= small[i + 4];
                    small[i + 4] = 1;
                }
            var below = Spread(small, sw, sh);
            var result = new float[f.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int o = (y * w + x) * 5;
                    float sure = Math.Min(1, f[o + 4]);
                    // Between the four nearest values of the smaller size.
                    float fx = Math.Clamp((x + 0.5f) / 2 - 0.5f, 0, sw - 1), fy = Math.Clamp((y + 0.5f) / 2 - 0.5f, 0, sh - 1);
                    int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(sw - 1, x0 + 1), y1 = Math.Min(sh - 1, y0 + 1);
                    (fx, fy) = (fx - x0, fy - y0);
                    for (int c = 0; c < 4; c++)
                    {
                        float mix = (below[(y0 * sw + x0) * 5 + c] * (1 - fx) + below[(y0 * sw + x1) * 5 + c] * fx) * (1 - fy) + (below[(y1 * sw + x0) * 5 + c] * (1 - fx) + below[(y1 * sw + x1) * 5 + c] * fx) * fy;
                        result[o + c] = f[o + c] + (1 - sure) * mix;
                    }
                }
            return result;
        }
    }
}
