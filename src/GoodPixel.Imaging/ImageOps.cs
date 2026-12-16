using GoodPixel.Formats.Png;

namespace GoodPixel.Imaging;

/// <summary>A square crop in source pixel coordinates.</summary>
public readonly record struct CropRect(int X, int Y, int Size);

/// <summary>Deterministic, integer-only pixel operations. No smoothing filters other than exact area averaging.</summary>
public static class ImageOps
{
    public static RgbaImage Crop(RgbaImage source, CropRect rect)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (rect.Size < 1 || rect.X < 0 || rect.Y < 0
            || (long)rect.X + rect.Size > source.Width || (long)rect.Y + rect.Size > source.Height)
        {
            throw new ArgumentOutOfRangeException(nameof(rect), rect, "Crop rectangle must lie within the source image.");
        }

        var result = RgbaImage.Create(rect.Size, rect.Size);
        var rowBytes = rect.Size * 4;
        for (var y = 0; y < rect.Size; y++)
        {
            Buffer.BlockCopy(source.Pixels, (((rect.Y + y) * source.Width) + rect.X) * 4, result.Pixels, y * rowBytes, rowBytes);
        }

        return result;
    }

    /// <summary>
    /// Box/area-average resize using exact fractional coverage weights in integer arithmetic, so results are
    /// bit-identical on every platform. Colour channels are averaged premultiplied by alpha. When neither axis
    /// shrinks, nearest-neighbour sampling is used instead.
    /// </summary>
    public static RgbaImage ResizeArea(RgbaImage source, int width, int height, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        if (width >= source.Width && height >= source.Height)
        {
            return ResizeNearest(source, width, height);
        }

        var sw = source.Width;
        var sh = source.Height;
        var xSpans = CoverageSpans(sw, width);
        var ySpans = CoverageSpans(sh, height);
        var result = RgbaImage.Create(width, height);
        var src = source.Pixels;
        var dst = result.Pixels;
        var rowAcc = new long[width * 4];
        var acc = new long[width * 4];

        // Every output pixel covers exactly sw*sh units (source pixel = width*height units).
        var total = (long)sw * sh;
        for (var ty = 0; ty < height; ty++)
        {
            ct.ThrowIfCancellationRequested();
            Array.Clear(acc);
            foreach (var (sy, wy) in ySpans[ty])
            {
                Array.Clear(rowAcc);
                var rowBase = sy * sw * 4;
                for (var tx = 0; tx < width; tx++)
                {
                    long ra = 0, ga = 0, ba = 0, aa = 0;
                    foreach (var (sx, wx) in xSpans[tx])
                    {
                        var i = rowBase + (sx * 4);
                        long a = src[i + 3];
                        var wa = a * wx;
                        ra += src[i] * wa;
                        ga += src[i + 1] * wa;
                        ba += src[i + 2] * wa;
                        aa += wa;
                    }

                    var o = tx * 4;
                    acc[o] += ra * wy;
                    acc[o + 1] += ga * wy;
                    acc[o + 2] += ba * wy;
                    acc[o + 3] += aa * wy;
                }
            }

            var outRow = ty * width * 4;
            for (var tx = 0; tx < width; tx++)
            {
                var o = tx * 4;
                var sumA = acc[o + 3];
                if (sumA == 0)
                {
                    continue;
                }

                dst[outRow + o] = (byte)(((acc[o] * 2) + sumA) / (sumA * 2));
                dst[outRow + o + 1] = (byte)(((acc[o + 1] * 2) + sumA) / (sumA * 2));
                dst[outRow + o + 2] = (byte)(((acc[o + 2] * 2) + sumA) / (sumA * 2));
                dst[outRow + o + 3] = (byte)(((sumA * 2) + total) / (total * 2));
            }
        }

        return result;
    }

    /// <summary>Integer nearest-neighbour upscale: every source pixel becomes a <paramref name="scale"/>² block.</summary>
    public static RgbaImage ScaleNearest(RgbaImage source, int scale)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(scale, 1);
        if (scale == 1)
        {
            return new RgbaImage(source.Width, source.Height, (byte[])source.Pixels.Clone());
        }

        var w = checked(source.Width * scale);
        var h = checked(source.Height * scale);
        var result = RgbaImage.Create(w, h);
        var src = source.Pixels;
        var dst = result.Pixels;
        var rowBytes = w * 4;
        for (var sy = 0; sy < source.Height; sy++)
        {
            var firstRow = sy * scale * rowBytes;
            for (var sx = 0; sx < source.Width; sx++)
            {
                var s = ((sy * source.Width) + sx) * 4;
                var d = firstRow + (sx * scale * 4);
                for (var k = 0; k < scale; k++)
                {
                    dst[d] = src[s];
                    dst[d + 1] = src[s + 1];
                    dst[d + 2] = src[s + 2];
                    dst[d + 3] = src[s + 3];
                    d += 4;
                }
            }

            for (var k = 1; k < scale; k++)
            {
                Buffer.BlockCopy(dst, firstRow, dst, firstRow + (k * rowBytes), rowBytes);
            }
        }

        return result;
    }

    /// <summary>Area-downscales so the longest edge is at most <paramref name="maxEdge"/>, preserving aspect ratio.
    /// Returns <paramref name="source"/> unchanged when it already fits.</summary>
    public static RgbaImage Downsample(RgbaImage source, int maxEdge)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEdge, 1);
        var (w, h) = FitWithin(source.Width, source.Height, maxEdge);
        return w == source.Width && h == source.Height ? source : ResizeArea(source, w, h);
    }

    /// <summary>Nearest-neighbour resample to an arbitrary size (pixel centre sampling, integer arithmetic).</summary>
    public static RgbaImage ResizeNearest(RgbaImage source, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        var result = RgbaImage.Create(width, height);
        var src = source.Pixels;
        var dst = result.Pixels;
        var xs = new int[width];
        for (var x = 0; x < width; x++)
        {
            xs[x] = (int)((((2L * x) + 1) * source.Width) / (2L * width));
        }

        for (var y = 0; y < height; y++)
        {
            var sy = (int)((((2L * y) + 1) * source.Height) / (2L * height));
            var srcRow = sy * source.Width * 4;
            var dstRow = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                Buffer.BlockCopy(src, srcRow + (xs[x] * 4), dst, dstRow + (x * 4), 4);
            }
        }

        return result;
    }

    internal static (int Width, int Height) FitWithin(int width, int height, int maxEdge)
    {
        var longest = Math.Max(width, height);
        if (longest <= maxEdge)
        {
            return (width, height);
        }

        var w = (int)Math.Max(1, (((long)width * maxEdge * 2) + longest) / (2L * longest));
        var h = (int)Math.Max(1, (((long)height * maxEdge * 2) + longest) / (2L * longest));
        return (Math.Min(w, maxEdge), Math.Min(h, maxEdge));
    }

    // Target pixel t covers [t*src, (t+1)*src) and source pixel s covers [s*dst, (s+1)*dst) in common units.
    private static (int Index, long Weight)[][] CoverageSpans(int src, int dst)
    {
        var spans = new (int, long)[dst][];
        var list = new List<(int, long)>();
        for (var t = 0; t < dst; t++)
        {
            list.Clear();
            var start = (long)t * src;
            var end = start + src;
            var s0 = (int)(start / dst);
            var s1 = (int)((end - 1) / dst);
            for (var s = s0; s <= s1; s++)
            {
                var overlap = Math.Min(end, (long)(s + 1) * dst) - Math.Max(start, (long)s * dst);
                if (overlap > 0)
                {
                    list.Add((s, overlap));
                }
            }

            spans[t] = [.. list];
        }

        return spans;
    }
}
