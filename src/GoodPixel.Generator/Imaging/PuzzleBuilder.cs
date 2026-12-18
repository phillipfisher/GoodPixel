using GoodPixel.Core;
using GoodPixel.Formats.Png;
using GoodPixel.Imaging;

namespace GoodPixel.Generator.Imaging;

/// <summary>The output of the deterministic image pipeline.</summary>
public sealed record BuiltPuzzle(PuzzleImage Image, ProcessingMode Mode, int RequestedColors, IReadOnlyList<Diagnostic> Warnings);

/// <summary>A resolved target grid and colour budget.</summary>
public readonly record struct TargetSpec(int Width, int Height, int Colors, Difficulty? Preset);

/// <summary>
/// Deterministic, network-free image pipeline: crop, fit, resample, binarise alpha, quantize and map to palette indices.
/// All arithmetic is integer so identical inputs give identical cells and palettes on every platform.
/// </summary>
public static class PuzzleBuilder
{
    /// <summary>Hard runtime safety bounds matching the app's <c>FormatLimits.Default</c>.</summary>
    public const int MaxDimension = 4096;
    public const long MaxPixels = 4L * 1024 * 1024;
    public const int MaxColors = 256;

    /// <summary>Above these the output needs an explicit compatibility review (warning only).</summary>
    public const int ReviewedMaxDimension = 256;
    public const int ReviewedMaxColors = 100;

    /// <summary>Validates and resolves preset vs custom size. Presets and custom dimensions are mutually exclusive.</summary>
    public static TargetSpec ResolveTarget(ImageOptions options, List<Diagnostic>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var custom = options.Width is not null || options.Height is not null || options.Colors is not null;
        if (options.Difficulty is { } preset)
        {
            if (custom)
            {
                throw GeneratorException.Options(
                    "options.preset_and_custom",
                    "--difficulty cannot be combined with --width, --height or --colors.",
                    "difficulty",
                    "Use either a difficulty preset or a custom --width/--height/--colors target.");
            }

            var p = CreationPresets.All.First(x => x.Difficulty == preset);
            return new TargetSpec(p.Size, p.Size, p.Colors, preset);
        }

        if (options.Width is not { } w || options.Height is not { } h || options.Colors is not { } c)
        {
            throw GeneratorException.Options(
                "options.target_missing",
                "Specify --difficulty, or all of --width, --height and --colors.",
                "difficulty",
                "Example: --difficulty easy, or --width 48 --height 32 --colors 16.");
        }

        if (w is < 1 or > MaxDimension || h is < 1 or > MaxDimension || (long)w * h > MaxPixels)
        {
            throw GeneratorException.Options(
                "options.size_out_of_range",
                $"Target {w}x{h} is outside the supported range (1-{MaxDimension} per side, at most {MaxPixels} cells).",
                "width");
        }

        if (c is < 1 or > MaxColors)
        {
            throw GeneratorException.Options("options.colors_out_of_range", $"--colors must be between 1 and {MaxColors}.", "colors");
        }

        if (w > ReviewedMaxDimension || h > ReviewedMaxDimension)
        {
            warnings?.Add(Diagnostic.Warn(
                "compat.size_review",
                $"{w}x{h} exceeds the reviewed game configuration ({ReviewedMaxDimension}x{ReviewedMaxDimension}); test on target devices before publishing."));
        }

        if (c > ReviewedMaxColors)
        {
            warnings?.Add(Diagnostic.Warn(
                "compat.colors_review",
                $"{c} colours exceeds the reviewed game configuration ({ReviewedMaxColors}); test the palette UI before publishing."));
        }

        return new TargetSpec(w, h, c, null);
    }

    public static BuiltPuzzle Build(RgbaImage source, ImageOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        var warnings = new List<Diagnostic>();
        var target = ResolveTarget(options, warnings);
        if (options.AlphaThreshold is < 1 or > 255)
        {
            throw GeneratorException.Options("options.alpha_threshold", "--alpha-threshold must be between 1 and 255.", "alphaThreshold");
        }

        var image = source;
        if (options.Crop is { } crop)
        {
            if (crop.Width < 1 || crop.Height < 1 || crop.X < 0 || crop.Y < 0
                || (long)crop.X + crop.Width > source.Width || (long)crop.Y + crop.Height > source.Height)
            {
                throw GeneratorException.Options(
                    "options.crop_out_of_bounds",
                    $"--crop {crop.X},{crop.Y},{crop.Width},{crop.Height} is outside the {source.Width}x{source.Height} source (after EXIF orientation).",
                    "crop");
            }

            image = CropRect(image, crop.X, crop.Y, crop.Width, crop.Height);
        }

        ct.ThrowIfCancellationRequested();
        if (options.Background is { } bg)
        {
            image = Composite(image, bg);
        }

        var mode = options.Mode == ProcessingMode.Auto ? ResolveMode(image) : options.Mode;
        if (mode == ProcessingMode.PixelArt)
        {
            var block = DetectBlockSize(image);
            if (block > 1)
            {
                image = ImageOps.ResizeNearest(image, image.Width / block, image.Height / block);
            }
        }

        image = Fit(image, target.Width, target.Height, options.Fit, mode, warnings, ct);
        ct.ThrowIfCancellationRequested();

        var opaque = BinarizeAlpha(image, options.Background is null ? options.AlphaThreshold : 1);
        if (!opaque.Contains(true))
        {
            throw new GeneratorException(
                ErrorKind.Validation,
                "generate.no_playable_pixels",
                "The result has no opaque cells. Use different artwork, a different crop, a lower --alpha-threshold or --background.",
                field: "source");
        }

        var built = Quantize(image, opaque, target.Colors, options.Dither, ct);

        if (target.Preset is { } requested && built.Difficulty != requested)
        {
            warnings.Add(Diagnostic.Warn(
                "difficulty.mismatch",
                $"Requested {Names.Difficulty(requested)} but the source produced {Names.Difficulty(built.Difficulty)} ({built.PlayableCount} playable cells, {built.UsedColorCount} colours). Extra colours are never manufactured."));
        }

        return new BuiltPuzzle(built, mode, target.Colors, warnings);
    }

    /// <summary>
    /// Auto mode: pixel-art when every pixel's alpha is 0 or 255 and there are at most 256 distinct opaque colours
    /// (typical of hand-made sprites and exports); otherwise photo/illustration.
    /// </summary>
    public static ProcessingMode ResolveMode(RgbaImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var px = image.Pixels;
        var colours = new HashSet<int>();
        for (var i = 0; i < px.Length; i += 4)
        {
            var a = px[i + 3];
            if (a == 0)
            {
                continue;
            }

            if (a != 255)
            {
                return ProcessingMode.Photo;
            }

            colours.Add((px[i] << 16) | (px[i + 1] << 8) | px[i + 2]);
            if (colours.Count > 256)
            {
                return ProcessingMode.Photo;
            }
        }

        return ProcessingMode.PixelArt;
    }

    /// <summary>
    /// Largest k such that the image is an exact k× nearest-neighbour enlargement (every aligned k×k block uniform).
    /// Returns 1 when the image is not an integer-upscaled grid.
    /// </summary>
    public static int DetectBlockSize(RgbaImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var g = Gcd(image.Width, image.Height);
        for (var k = g; k >= 2; k--)
        {
            if (g % k == 0 && IsUniformBlocks(image, k))
            {
                return k;
            }
        }

        return 1;
    }

    internal static RgbaImage CropRect(RgbaImage src, int x, int y, int w, int h)
    {
        var dst = RgbaImage.Create(w, h);
        for (var row = 0; row < h; row++)
        {
            Buffer.BlockCopy(src.Pixels, (((y + row) * src.Width) + x) * 4, dst.Pixels, row * w * 4, w * 4);
        }

        return dst;
    }

    private static bool IsUniformBlocks(RgbaImage image, int k)
    {
        var w = image.Width;
        var px = image.Pixels;
        for (var y = 0; y < image.Height; y++)
        {
            var by = y - (y % k);
            for (var x = 0; x < w; x++)
            {
                var a = ((y * w) + x) * 4;
                var b = ((by * w) + (x - (x % k))) * 4;
                if (!SamePixel(px, a, b))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool SamePixel(byte[] px, int a, int b)
    {
        if (px[a + 3] == 0 && px[b + 3] == 0)
        {
            return true;
        }

        return px[a] == px[b] && px[a + 1] == px[b + 1] && px[a + 2] == px[b + 2] && px[a + 3] == px[b + 3];
    }

    private static int Gcd(int a, int b)
    {
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        return a;
    }

    private static RgbaImage Composite(RgbaImage src, Rgb bg)
    {
        var dst = RgbaImage.Create(src.Width, src.Height);
        var s = src.Pixels;
        var d = dst.Pixels;
        for (var i = 0; i < s.Length; i += 4)
        {
            int a = s[i + 3];
            d[i] = (byte)(((s[i] * a) + (bg.R * (255 - a)) + 127) / 255);
            d[i + 1] = (byte)(((s[i + 1] * a) + (bg.G * (255 - a)) + 127) / 255);
            d[i + 2] = (byte)(((s[i + 2] * a) + (bg.B * (255 - a)) + 127) / 255);
            d[i + 3] = 255;
        }

        return dst;
    }

    private static RgbaImage Fit(RgbaImage src, int tw, int th, FitMode fit, ProcessingMode mode, List<Diagnostic> warnings, CancellationToken ct)
    {
        if (src.Width == tw && src.Height == th)
        {
            return src;
        }

        var image = src;
        int sw = src.Width, sh = src.Height;
        switch (fit)
        {
            case FitMode.Crop:
                {
                    // Largest centred rectangle with the target aspect ratio (integer, floor-centred).
                    long cw = sw, ch = sh;
                    if ((long)sw * th > (long)sh * tw)
                    {
                        cw = Math.Max(1, (long)sh * tw / th);
                    }
                    else if ((long)sw * th < (long)sh * tw)
                    {
                        ch = Math.Max(1, (long)sw * th / tw);
                    }

                    if (cw != sw || ch != sh)
                    {
                        image = CropRect(src, (int)((sw - cw) / 2), (int)((sh - ch) / 2), (int)cw, (int)ch);
                    }

                    return Resample(image, tw, th, mode, warnings, ct);
                }

            case FitMode.Contain:
                {
                    int iw, ih;
                    if ((long)sw * th >= (long)sh * tw)
                    {
                        iw = tw;
                        ih = (int)Math.Max(1, Math.Round((double)sh * tw / sw, MidpointRounding.AwayFromZero));
                    }
                    else
                    {
                        ih = th;
                        iw = (int)Math.Max(1, Math.Round((double)sw * th / sh, MidpointRounding.AwayFromZero));
                    }

                    iw = Math.Min(iw, tw);
                    ih = Math.Min(ih, th);
                    var inner = Resample(image, iw, ih, mode, warnings, ct);
                    if (iw == tw && ih == th)
                    {
                        return inner;
                    }

                    var canvas = RgbaImage.Create(tw, th);
                    var ox = (tw - iw) / 2;
                    var oy = (th - ih) / 2;
                    for (var row = 0; row < ih; row++)
                    {
                        Buffer.BlockCopy(inner.Pixels, row * iw * 4, canvas.Pixels, (((oy + row) * tw) + ox) * 4, iw * 4);
                    }

                    return canvas;
                }

            default:
                return Resample(image, tw, th, mode, warnings, ct);
        }
    }

    private static RgbaImage Resample(RgbaImage src, int tw, int th, ProcessingMode mode, List<Diagnostic> warnings, CancellationToken ct)
    {
        if (src.Width == tw && src.Height == th)
        {
            return src;
        }

        if (mode == ProcessingMode.PixelArt)
        {
            var integer = (tw % src.Width == 0 && th % src.Height == 0 && tw / src.Width == th / src.Height)
                || (src.Width % tw == 0 && src.Height % th == 0 && src.Width / tw == src.Height / th);
            if (!integer)
            {
                warnings.Add(Diagnostic.Warn(
                    "pixelart.non_integer_scale",
                    $"Pixel-art source grid {src.Width}x{src.Height} does not scale by a whole number to {tw}x{th}; nearest-neighbour sampling may drop or double some cells. Use a target that matches the artwork grid for exact pixels."));
            }

            return ImageOps.ResizeNearest(src, tw, th);
        }

        return ImageOps.ResizeArea(src, tw, th, ct);
    }

    /// <summary>Marks opaque cells; transparent cells become fully transparent black so no colour fringes leak.</summary>
    private static bool[] BinarizeAlpha(RgbaImage image, int threshold)
    {
        var px = image.Pixels;
        var opaque = new bool[image.Width * image.Height];
        for (var i = 0; i < opaque.Length; i++)
        {
            var o = i * 4;
            if (px[o + 3] >= threshold)
            {
                opaque[i] = true;
                px[o + 3] = 255;
            }
            else
            {
                px[o] = px[o + 1] = px[o + 2] = px[o + 3] = 0;
            }
        }

        return opaque;
    }

    private static readonly int[] Bayer4 = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

    private static PuzzleImage Quantize(RgbaImage image, bool[] opaque, int maxColors, DitherMode dither, CancellationToken ct)
    {
        var count = 0;
        foreach (var o in opaque)
        {
            count += o ? 1 : 0;
        }

        var target = new int[opaque.Length];
        Array.Fill(target, PuzzleImage.Transparent);

        // Only opaque cells participate, so transparent pixels never add a palette entry or bias colours.
        var strip = new byte[count * 4];
        var px = image.Pixels;
        var n = 0;
        for (var i = 0; i < opaque.Length; i++)
        {
            if (opaque[i])
            {
                Buffer.BlockCopy(px, i * 4, strip, n * 4, 4);
                n++;
            }
        }

        var q = ColorQuantizer.Quantize(new RgbaImage(count, 1, strip), maxColors, ct);
        int[] indices;
        if (dither == DitherMode.Ordered && q.Palette.Count > 1)
        {
            indices = new int[count];
            n = 0;
            var spread = MeanNeighbourGap(q.Palette);
            for (var i = 0; i < opaque.Length; i++)
            {
                if (!opaque[i])
                {
                    continue;
                }

                var x = i % image.Width;
                var y = i / image.Width;
                var offset = ((Bayer4[((y & 3) * 4) + (x & 3)] * 2) - 15) * spread / 32;
                var o = i * 4;
                indices[n++] = Nearest(q.Palette, Clamp(px[o] + offset), Clamp(px[o + 1] + offset), Clamp(px[o + 2] + offset));
            }
        }
        else
        {
            indices = q.Indices;
        }

        // Drop palette entries that ordered dithering left unused while preserving canonical order.
        var used = new bool[q.Palette.Count];
        foreach (var idx in indices)
        {
            used[idx] = true;
        }

        var remap = new int[q.Palette.Count];
        var palette = new List<Rgb>(q.Palette.Count);
        for (var c = 0; c < q.Palette.Count; c++)
        {
            remap[c] = used[c] ? palette.Count : -1;
            if (used[c])
            {
                palette.Add(q.Palette[c]);
            }
        }

        n = 0;
        for (var i = 0; i < opaque.Length; i++)
        {
            if (opaque[i])
            {
                target[i] = remap[indices[n++]];
            }
        }

        return new PuzzleImage(image.Width, image.Height, palette, target);
    }

    private static int MeanNeighbourGap(IReadOnlyList<Rgb> palette)
    {
        long total = 0;
        foreach (var a in palette)
        {
            var best = int.MaxValue;
            foreach (var b in palette)
            {
                if (a == b)
                {
                    continue;
                }

                var d = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
                best = Math.Min(best, d);
            }

            total += best;
        }

        return (int)Math.Clamp(total / palette.Count, 4, 64);
    }

    private static int Clamp(int v) => Math.Clamp(v, 0, 255);

    private static int Nearest(IReadOnlyList<Rgb> palette, int r, int g, int b)
    {
        var best = 0;
        var bestDist = long.MaxValue;
        for (var c = 0; c < palette.Count; c++)
        {
            long dr = r - palette[c].R, dg = g - palette[c].G, db = b - palette[c].B;
            var d = (2 * dr * dr) + (4 * dg * dg) + (3 * db * db);
            if (d < bestDist)
            {
                bestDist = d;
                best = c;
            }
        }

        return best;
    }
}
