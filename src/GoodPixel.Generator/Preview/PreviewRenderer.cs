using GoodPixel.Core;
using GoodPixel.Formats.Png;
using GoodPixel.Imaging;

namespace GoodPixel.Generator.Preview;

public enum PreviewVariant
{
    /// <summary>The finished original, nearest-neighbour enlarged.</summary>
    Solution,

    /// <summary>The game's not-started discovery thumbnail (neutral greys, no colour reveal).</summary>
    Uncolored,

    /// <summary>Empty grid with each cell's exact 1-based palette number; transparent cells omitted.</summary>
    Numbered,

    /// <summary>Palette legend: number, swatch and hex for each colour.</summary>
    Legend,
}

/// <summary>
/// Renders review previews from the stored package image only (never from the source). Uses an embedded 3×5 bitmap
/// font so output is identical on every OS and needs no installed fonts. Previews are never put inside packages.
/// </summary>
public static class PreviewRenderer
{
    /// <summary>Upper bound on preview pixels (64 MP ≈ 256 MB RGBA).</summary>
    public const long MaxOutputPixels = 64L * 1024 * 1024;

    public const int MaxScale = 64;

    public static RgbaImage Render(PuzzleImage puzzle, PreviewVariant variant, int scale, List<Diagnostic>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(puzzle);
        if (scale is < 1 or > MaxScale)
        {
            throw GeneratorException.Options("preview.scale_out_of_range", $"--scale must be between 1 and {MaxScale}.", "scale");
        }

        return variant switch
        {
            PreviewVariant.Solution => Scaled(PuzzlePackageImage(puzzle), scale),
            PreviewVariant.Uncolored => Scaled(ThumbnailRenderer.Render(puzzle, [], Math.Max(puzzle.Width, puzzle.Height), ThumbnailMode.NotStarted), scale),
            PreviewVariant.Numbered => Numbered(puzzle, scale, warnings),
            _ => Legend(puzzle),
        };
    }

    /// <summary>Minimum tile edge that fits the largest palette number with a 1-pixel border at glyph scale 1.</summary>
    public static int MinNumberedTile(int paletteCount)
    {
        var digits = paletteCount.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        return Math.Max(BitmapFont.GlyphHeight + 3, (digits * (BitmapFont.GlyphWidth + 1)) + 2);
    }

    private static RgbaImage PuzzlePackageImage(PuzzleImage puzzle) => Formats.Packages.PuzzlePackageWriter.ToRgba(puzzle);

    private static RgbaImage Scaled(RgbaImage image, int scale)
    {
        CheckSize((long)image.Width * scale, (long)image.Height * scale);
        return scale == 1 ? image : ImageOps.ScaleNearest(image, scale);
    }

    private static void CheckSize(long w, long h)
    {
        if (w * h > MaxOutputPixels || w > int.MaxValue / 8 || h > int.MaxValue / 8)
        {
            throw GeneratorException.Options("preview.too_large", $"A {w}x{h} preview exceeds the {MaxOutputPixels}-pixel limit; use a smaller --scale.", "scale");
        }
    }

    private static RgbaImage Numbered(PuzzleImage puzzle, int scale, List<Diagnostic>? warnings)
    {
        var tile = scale;
        var min = MinNumberedTile(puzzle.Palette.Count);
        if (tile < min)
        {
            warnings?.Add(Diagnostic.Warn("preview.scale_raised", $"Numbered preview tile raised from {scale} to {min} pixels so every number is legible."));
            tile = min;
        }

        var w = (long)puzzle.Width * tile;
        var h = (long)puzzle.Height * tile;
        CheckSize(w, h);
        var img = RgbaImage.Create((int)w, (int)h);
        var digits = puzzle.Palette.Count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        var glyph = Math.Max(1, Math.Min((tile - 2) / ((digits * (BitmapFont.GlyphWidth + 1)) - 1), (tile - 2) / BitmapFont.GlyphHeight));
        for (var y = 0; y < puzzle.Height; y++)
        {
            for (var x = 0; x < puzzle.Width; x++)
            {
                var t = puzzle.TargetAt(x, y);
                if (t == PuzzleImage.Transparent)
                {
                    continue;
                }

                int ox = x * tile, oy = y * tile;
                Fill(img, ox, oy, tile, tile, 0xC8, 0xC8, 0xC8);
                Fill(img, ox + 1, oy + 1, tile - 1, tile - 1, 0xFF, 0xFF, 0xFF);
                var label = (t + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var tw = BitmapFont.MeasureWidth(label, glyph);
                var th = BitmapFont.GlyphHeight * glyph;
                BitmapFont.Draw(img, label, ox + 1 + ((tile - 1 - tw) / 2), oy + 1 + ((tile - 1 - th) / 2), glyph, new Rgb(0x30, 0x30, 0x30));
            }
        }

        return img;
    }

    private static RgbaImage Legend(PuzzleImage puzzle)
    {
        const int glyph = 3;
        const int row = (BitmapFont.GlyphHeight * glyph) + 12;
        const int swatch = row - 6;
        var digits = puzzle.Palette.Count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        var numberWidth = BitmapFont.MeasureWidth(new string('8', digits), glyph);
        var hexWidth = BitmapFont.MeasureWidth("#888888", glyph);
        var width = 8 + numberWidth + 10 + swatch + 10 + hexWidth + 8;
        var height = (row * puzzle.Palette.Count) + 6;
        CheckSize(width, height);
        var img = RgbaImage.Create(width, height);
        Fill(img, 0, 0, width, height, 0xFF, 0xFF, 0xFF);
        var ink = new Rgb(0x30, 0x30, 0x30);
        for (var i = 0; i < puzzle.Palette.Count; i++)
        {
            var c = puzzle.Palette[i];
            var y = 3 + (i * row);
            var label = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var textY = y + ((row - (BitmapFont.GlyphHeight * glyph)) / 2);
            BitmapFont.Draw(img, label, 8 + numberWidth - BitmapFont.MeasureWidth(label, glyph), textY, glyph, ink);
            var sx = 8 + numberWidth + 10;
            Fill(img, sx, y + 3, swatch, swatch, 0x80, 0x80, 0x80);
            Fill(img, sx + 1, y + 4, swatch - 2, swatch - 2, c.R, c.G, c.B);
            BitmapFont.Draw(img, c.ToHex(), sx + swatch + 10, textY, glyph, ink);
        }

        return img;
    }

    internal static void Fill(RgbaImage img, int x, int y, int w, int h, byte r, byte g, byte b)
    {
        for (var yy = Math.Max(0, y); yy < Math.Min(img.Height, y + h); yy++)
        {
            for (var xx = Math.Max(0, x); xx < Math.Min(img.Width, x + w); xx++)
            {
                img.SetPixel(xx, yy, r, g, b, 255);
            }
        }
    }
}

/// <summary>Minimal embedded 3×5 font: digits, A-F and '#'.</summary>
internal static class BitmapFont
{
    public const int GlyphWidth = 3;
    public const int GlyphHeight = 5;

    private static readonly Dictionary<char, string[]> Glyphs = new()
    {
        ['0'] = ["###", "#.#", "#.#", "#.#", "###"],
        ['1'] = [".#.", "##.", ".#.", ".#.", "###"],
        ['2'] = ["###", "..#", "###", "#..", "###"],
        ['3'] = ["###", "..#", ".##", "..#", "###"],
        ['4'] = ["#.#", "#.#", "###", "..#", "..#"],
        ['5'] = ["###", "#..", "###", "..#", "###"],
        ['6'] = ["###", "#..", "###", "#.#", "###"],
        ['7'] = ["###", "..#", ".#.", ".#.", ".#."],
        ['8'] = ["###", "#.#", "###", "#.#", "###"],
        ['9'] = ["###", "#.#", "###", "..#", "###"],
        ['A'] = [".#.", "#.#", "###", "#.#", "#.#"],
        ['B'] = ["##.", "#.#", "##.", "#.#", "##."],
        ['C'] = [".##", "#..", "#..", "#..", ".##"],
        ['D'] = ["##.", "#.#", "#.#", "#.#", "##."],
        ['E'] = ["###", "#..", "##.", "#..", "###"],
        ['F'] = ["###", "#..", "##.", "#..", "#.."],
        ['#'] = ["#.#", "###", "#.#", "###", "#.#"],
    };

    public static int MeasureWidth(string text, int scale) => text.Length == 0 ? 0 : ((text.Length * (GlyphWidth + 1)) - 1) * scale;

    public static void Draw(RgbaImage img, string text, int x, int y, int scale, Rgb color)
    {
        foreach (var ch in text)
        {
            if (Glyphs.TryGetValue(char.ToUpperInvariant(ch), out var rows))
            {
                for (var gy = 0; gy < GlyphHeight; gy++)
                {
                    for (var gx = 0; gx < GlyphWidth; gx++)
                    {
                        if (rows[gy][gx] == '#')
                        {
                            PreviewRenderer.Fill(img, x + (gx * scale), y + (gy * scale), scale, scale, color.R, color.G, color.B);
                        }
                    }
                }
            }

            x += (GlyphWidth + 1) * scale;
        }
    }
}
