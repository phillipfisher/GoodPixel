using GoodPixel.Core;
using GoodPixel.Formats.Png;

namespace GoodPixel.Imaging;

/// <summary>An exact-colour quantization result: <see cref="Indices"/> holds one palette index per pixel, row-major.</summary>
public sealed record QuantizedImage(IReadOnlyList<Rgb> Palette, int[] Indices, int Width, int Height);

/// <summary>
/// Deterministic colour quantizer: weighted median cut followed by a fixed number of Lloyd (k-means) refinement
/// iterations. All arithmetic is integer so output is bit-identical on every platform. No randomness, no dithering.
/// </summary>
/// <remarks>
/// <para>Pixels with alpha below 255 are composited over white first (photos are treated as opaque).</para>
/// <para>Distance metric is weighted RGB: 2·ΔR² + 4·ΔG² + 3·ΔB². Every pixel is finally assigned to its exact nearest
/// palette colour (ties go to the lower pre-sort index).</para>
/// <para>Guarantees: palette entries are unique exact <see cref="Rgb"/> values, every entry is used by at least one pixel,
/// and the count is at most <c>maxColors</c> and at most the number of distinct input colours. When the input has no
/// more distinct colours than requested, the palette is exactly those colours.</para>
/// <para>Palette order: luma (<c>299R + 587G + 114B</c>) descending (light to dark), then hue ascending (greys first,
/// then red → yellow → green → cyan → blue → magenta), then packed <c>0xRRGGBB</c> ascending.</para>
/// </remarks>
public static class ColorQuantizer
{
    public const int RefinementIterations = 6;

    private const int MaxExactEntries = 1 << 16;
    private const int CentreScale = 16;

    public static QuantizedImage Quantize(RgbaImage image, int maxColors, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxColors, 1);

        var count = image.Width * image.Height;
        var packed = new int[count];
        var px = image.Pixels;
        var histogram = new Dictionary<int, int>();
        for (var i = 0; i < count; i++)
        {
            if ((i & 0xFFFF) == 0)
            {
                ct.ThrowIfCancellationRequested();
            }

            var o = i * 4;
            int r = px[o], g = px[o + 1], b = px[o + 2], a = px[o + 3];
            if (a != 255)
            {
                r = Composite(r, a);
                g = Composite(g, a);
                b = Composite(b, a);
            }

            var p = (r << 16) | (g << 8) | b;
            packed[i] = p;
            histogram[p] = histogram.TryGetValue(p, out var n) ? n + 1 : 1;
        }

        List<int> palette;
        if (histogram.Count <= maxColors)
        {
            palette = [.. histogram.Keys];
        }
        else
        {
            var entries = BuildEntries(histogram);
            ct.ThrowIfCancellationRequested();
            var centres = MedianCut(entries, maxColors, ct);
            Refine(entries, centres, ct);
            palette = RoundUnique(centres);
        }

        return Finish(packed, palette, image.Width, image.Height, ct);
    }

    /// <summary>The documented ordering key comparison (light to dark, hue, packed RGB).</summary>
    public static int ComparePaletteOrder(Rgb a, Rgb b)
    {
        var c = Luma(b).CompareTo(Luma(a));
        if (c != 0)
        {
            return c;
        }

        c = HueKey(a).CompareTo(HueKey(b));
        return c != 0 ? c : a.Packed.CompareTo(b.Packed);
    }

    internal static int Luma(Rgb c) => (299 * c.R) + (587 * c.G) + (114 * c.B);

    private static int Composite(int c, int a) => ((c * a) + (255 * (255 - a)) + 127) / 255;

    // Hue in 1/65536ths of a 60° sector; greys sort first with -1.
    private static long HueKey(Rgb c)
    {
        int r = c.R, g = c.G, b = c.B;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;
        if (d == 0)
        {
            return -1;
        }

        long h;
        if (max == r)
        {
            h = g >= b ? ((long)(g - b) << 16) / d : (6L << 16) - (((long)(b - g) << 16) / d);
        }
        else if (max == g)
        {
            h = (2L << 16) + ((((long)b - r) << 16) / d);
        }
        else
        {
            h = (4L << 16) + ((((long)r - g) << 16) / d);
        }

        return h;
    }

    private static long Distance(int r1, int g1, int b1, int r2, int g2, int b2)
    {
        long dr = r1 - r2, dg = g1 - g2, db = b1 - b2;
        return (2 * dr * dr) + (4 * dg * dg) + (3 * db * db);
    }

    private struct Entry
    {
        public int R;
        public int G;
        public int B;
        public long Weight;
    }

    private static Entry[] BuildEntries(Dictionary<int, int> histogram)
    {
        if (histogram.Count <= MaxExactEntries)
        {
            var keys = histogram.Keys.ToArray();
            Array.Sort(keys);
            var exact = new Entry[keys.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                exact[i] = new Entry { R = keys[i] >> 16, G = (keys[i] >> 8) & 0xFF, B = keys[i] & 0xFF, Weight = histogram[keys[i]] };
            }

            return exact;
        }

        // Too many distinct colours: aggregate into 5-bit-per-channel buckets carrying their weighted mean colour.
        var sums = new long[32768 * 4];
        foreach (var (p, n) in histogram)
        {
            int r = p >> 16, g = (p >> 8) & 0xFF, b = p & 0xFF;
            var k = (((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3)) * 4;
            sums[k] += (long)r * n;
            sums[k + 1] += (long)g * n;
            sums[k + 2] += (long)b * n;
            sums[k + 3] += n;
        }

        var list = new List<Entry>();
        for (var k = 0; k < 32768; k++)
        {
            var w = sums[(k * 4) + 3];
            if (w > 0)
            {
                list.Add(new Entry
                {
                    R = (int)(((sums[k * 4] * 2) + w) / (w * 2)),
                    G = (int)(((sums[(k * 4) + 1] * 2) + w) / (w * 2)),
                    B = (int)(((sums[(k * 4) + 2] * 2) + w) / (w * 2)),
                    Weight = w,
                });
            }
        }

        return [.. list];
    }

    private sealed class Box
    {
        public int Start;
        public int End;
        public long Weight;
        public int Axis;
        public long Score;
    }

    private static void Measure(Entry[] e, Box box)
    {
        int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;
        long w = 0;
        for (var i = box.Start; i < box.End; i++)
        {
            minR = Math.Min(minR, e[i].R);
            maxR = Math.Max(maxR, e[i].R);
            minG = Math.Min(minG, e[i].G);
            maxG = Math.Max(maxG, e[i].G);
            minB = Math.Min(minB, e[i].B);
            maxB = Math.Max(maxB, e[i].B);
            w += e[i].Weight;
        }

        // Perceptual channel weights (2,4,3) applied to the squared extent decide the split axis.
        var sr = 2L * (maxR - minR) * (maxR - minR);
        var sg = 4L * (maxG - minG) * (maxG - minG);
        var sb = 3L * (maxB - minB) * (maxB - minB);
        box.Weight = w;
        box.Axis = sg >= sr && sg >= sb ? 1 : sr >= sb ? 0 : 2;
        var spread = Math.Max(sg, Math.Max(sr, sb));
        box.Score = box.End - box.Start < 2 ? -1 : spread * (long)Math.Sqrt(w) + spread;
    }

    private static List<long[]> MedianCut(Entry[] entries, int maxColors, CancellationToken ct)
    {
        var boxes = new List<Box> { new() { Start = 0, End = entries.Length } };
        Measure(entries, boxes[0]);
        while (boxes.Count < maxColors)
        {
            ct.ThrowIfCancellationRequested();
            Box? best = null;
            foreach (var b in boxes)
            {
                if (b.Score > 0 && (best is null || b.Score > best.Score))
                {
                    best = b;
                }
            }

            if (best is null)
            {
                break;
            }

            var axis = best.Axis;
            Array.Sort(entries, best.Start, best.End - best.Start, Comparer<Entry>.Create((x, y) =>
            {
                var c = Channel(x, axis).CompareTo(Channel(y, axis));
                if (c != 0)
                {
                    return c;
                }

                var px = (x.R << 16) | (x.G << 8) | x.B;
                var py = (y.R << 16) | (y.G << 8) | y.B;
                return px.CompareTo(py);
            }));

            var half = best.Weight / 2;
            long acc = 0;
            var split = best.Start + 1;
            for (var i = best.Start; i < best.End - 1; i++)
            {
                acc += entries[i].Weight;
                split = i + 1;
                if (acc >= half)
                {
                    break;
                }
            }

            var right = new Box { Start = split, End = best.End };
            best.End = split;
            Measure(entries, best);
            Measure(entries, right);
            boxes.Add(right);
        }

        var centres = new List<long[]>(boxes.Count);
        foreach (var b in boxes)
        {
            centres.Add(Mean(entries, b.Start, b.End));
        }

        return centres;
    }

    private static int Channel(Entry e, int axis) => axis switch { 0 => e.R, 1 => e.G, _ => e.B };

    private static long[] Mean(Entry[] e, int start, int end)
    {
        long r = 0, g = 0, b = 0, w = 0;
        for (var i = start; i < end; i++)
        {
            r += e[i].R * e[i].Weight;
            g += e[i].G * e[i].Weight;
            b += e[i].B * e[i].Weight;
            w += e[i].Weight;
        }

        return [DivRound(r * CentreScale, w), DivRound(g * CentreScale, w), DivRound(b * CentreScale, w)];
    }

    private static long DivRound(long n, long d) => ((n * 2) + d) / (d * 2);

    // Lloyd iterations on centres held in 1/16 fixed point. Empty clusters are reseeded to the worst-fit entry.
    private static void Refine(Entry[] entries, List<long[]> centres, CancellationToken ct)
    {
        var k = centres.Count;
        var assign = new int[entries.Length];
        var errors = new long[entries.Length];
        var sums = new long[k * 4];
        for (var iter = 0; iter < RefinementIterations; iter++)
        {
            ct.ThrowIfCancellationRequested();
            Array.Clear(sums);
            for (var i = 0; i < entries.Length; i++)
            {
                if ((i & 0x1FFF) == 0)
                {
                    ct.ThrowIfCancellationRequested();
                }

                var e = entries[i];
                int er = e.R * CentreScale, eg = e.G * CentreScale, eb = e.B * CentreScale;
                var bestIndex = 0;
                var bestDist = long.MaxValue;
                for (var c = 0; c < k; c++)
                {
                    var cc = centres[c];
                    var d = Distance(er, eg, eb, (int)cc[0], (int)cc[1], (int)cc[2]);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestIndex = c;
                    }
                }

                assign[i] = bestIndex;
                errors[i] = bestDist * e.Weight;
                var s = bestIndex * 4;
                sums[s] += e.R * e.Weight;
                sums[s + 1] += e.G * e.Weight;
                sums[s + 2] += e.B * e.Weight;
                sums[s + 3] += e.Weight;
            }

            var taken = new HashSet<int>();
            for (var c = 0; c < k; c++)
            {
                var s = c * 4;
                var w = sums[s + 3];
                if (w > 0)
                {
                    centres[c] = [DivRound(sums[s] * CentreScale, w), DivRound(sums[s + 1] * CentreScale, w), DivRound(sums[s + 2] * CentreScale, w)];
                    continue;
                }

                var worst = -1;
                for (var i = 0; i < entries.Length; i++)
                {
                    if (!taken.Contains(i) && (worst < 0 || errors[i] > errors[worst]))
                    {
                        worst = i;
                    }
                }

                if (worst >= 0 && errors[worst] > 0)
                {
                    taken.Add(worst);
                    errors[worst] = 0;
                    centres[c] = [entries[worst].R * CentreScale, entries[worst].G * CentreScale, entries[worst].B * CentreScale];
                }
            }
        }
    }

    private static List<int> RoundUnique(List<long[]> centres)
    {
        var seen = new HashSet<int>();
        var result = new List<int>(centres.Count);
        foreach (var c in centres)
        {
            var r = (int)Math.Clamp(DivRound(c[0], CentreScale), 0, 255);
            var g = (int)Math.Clamp(DivRound(c[1], CentreScale), 0, 255);
            var b = (int)Math.Clamp(DivRound(c[2], CentreScale), 0, 255);
            var p = (r << 16) | (g << 8) | b;
            if (seen.Add(p))
            {
                result.Add(p);
            }
        }

        return result;
    }

    private static QuantizedImage Finish(int[] packed, List<int> candidates, int width, int height, CancellationToken ct)
    {
        // Exact nearest candidate for every distinct colour, cached so each colour is searched once.
        var nearest = new Dictionary<int, int>();
        var raw = new int[packed.Length];
        var used = new bool[candidates.Count];
        for (var i = 0; i < packed.Length; i++)
        {
            if ((i & 0xFFFF) == 0)
            {
                ct.ThrowIfCancellationRequested();
            }

            var p = packed[i];
            if (!nearest.TryGetValue(p, out var best))
            {
                int r = p >> 16, g = (p >> 8) & 0xFF, b = p & 0xFF;
                var bestDist = long.MaxValue;
                for (var c = 0; c < candidates.Count; c++)
                {
                    var q = candidates[c];
                    var d = Distance(r, g, b, q >> 16, (q >> 8) & 0xFF, q & 0xFF);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = c;
                    }
                }

                nearest[p] = best;
            }

            raw[i] = best;
            used[best] = true;
        }

        var order = new List<int>();
        for (var c = 0; c < candidates.Count; c++)
        {
            if (used[c])
            {
                order.Add(c);
            }
        }

        order.Sort((a, b) => ComparePaletteOrder(Rgb.FromPacked(candidates[a]), Rgb.FromPacked(candidates[b])));
        var remap = new int[candidates.Count];
        var palette = new Rgb[order.Count];
        for (var n = 0; n < order.Count; n++)
        {
            remap[order[n]] = n;
            palette[n] = Rgb.FromPacked(candidates[order[n]]);
        }

        for (var i = 0; i < raw.Length; i++)
        {
            raw[i] = remap[raw[i]];
        }

        return new QuantizedImage(palette, raw, width, height);
    }
}
