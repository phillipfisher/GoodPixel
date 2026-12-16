using GoodPixel.Core;
using GoodPixel.Formats.Png;

namespace GoodPixel.Imaging;

public enum ThumbnailMode
{
    /// <summary>Derive the mode from the painted state.</summary>
    Auto,
    NotStarted,
    Progress,
    Completed,
}

/// <summary>
/// Library thumbnails. Unstarted thumbnails never reveal target colours: each playable pixel becomes a pure grey
/// (R = G = B) whose level maps target luma linearly into <see cref="NeutralMin"/>..<see cref="NeutralMax"/>.
/// In progress: correct pixels show the exact target colour, wrong pixels show the painted colour blended 50% over
/// that neutral grey, uncoloured pixels stay neutral. Completed shows the exact target. Transparent target pixels
/// have alpha 0. Scaling is integer nearest neighbour only (never smoothed).
/// </summary>
public static class ThumbnailRenderer
{
    public const byte NeutralMin = 0xB8;
    public const byte NeutralMax = 0xEE;

    public static RgbaImage Render(PuzzleImage puzzle, ReadOnlySpan<int> painted, int maxEdge) =>
        Render(puzzle, painted, maxEdge, ThumbnailMode.Auto);

    public static RgbaImage Render(PuzzleImage puzzle, ReadOnlySpan<int> painted, int maxEdge, ThumbnailMode mode)
    {
        ArgumentNullException.ThrowIfNull(puzzle);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEdge, 1);
        var count = puzzle.Width * puzzle.Height;
        if (!painted.IsEmpty && painted.Length != count)
        {
            throw new ArgumentException("Painted state length does not match the puzzle.", nameof(painted));
        }

        if (mode == ThumbnailMode.Auto)
        {
            mode = Classify(puzzle, painted);
        }

        var image = RgbaImage.Create(puzzle.Width, puzzle.Height);
        var px = image.Pixels;
        var palette = puzzle.Palette;
        for (var i = 0; i < count; i++)
        {
            var t = puzzle.TargetAt(i);
            if (t == PuzzleImage.Transparent)
            {
                continue;
            }

            var target = palette[t];
            Rgb color;
            if (mode == ThumbnailMode.Completed)
            {
                color = target;
            }
            else
            {
                var p = mode == ThumbnailMode.Progress && !painted.IsEmpty ? painted[i] : PaintBoard.Unpainted;
                var grey = Neutral(target);
                if (p == t)
                {
                    color = target;
                }
                else if ((uint)p < (uint)palette.Count)
                {
                    var w = palette[p];
                    color = new Rgb(Half(w.R, grey), Half(w.G, grey), Half(w.B, grey));
                }
                else
                {
                    color = new Rgb(grey, grey, grey);
                }
            }

            var o = i * 4;
            px[o] = color.R;
            px[o + 1] = color.G;
            px[o + 2] = color.B;
            px[o + 3] = 255;
        }

        return Fit(image, maxEdge);
    }

    /// <summary>NotStarted when nothing is painted, Completed when every playable pixel is correct, otherwise Progress.</summary>
    public static ThumbnailMode Classify(PuzzleImage puzzle, ReadOnlySpan<int> painted)
    {
        ArgumentNullException.ThrowIfNull(puzzle);
        if (painted.IsEmpty)
        {
            return ThumbnailMode.NotStarted;
        }

        var any = false;
        var allCorrect = true;
        for (var i = 0; i < painted.Length; i++)
        {
            var t = puzzle.TargetAt(i);
            if (t == PuzzleImage.Transparent)
            {
                continue;
            }

            var p = painted[i];
            if ((uint)p < (uint)puzzle.Palette.Count)
            {
                any = true;
            }

            if (p != t)
            {
                allCorrect = false;
            }
        }

        return !any ? ThumbnailMode.NotStarted : allCorrect ? ThumbnailMode.Completed : ThumbnailMode.Progress;
    }

    /// <summary>The neutral grey level for a target colour (luma mapped into NeutralMin..NeutralMax).</summary>
    public static byte Neutral(Rgb target)
    {
        var luma = ColorQuantizer.Luma(target); // 0..255000
        const int range = NeutralMax - NeutralMin;
        return (byte)(NeutralMin + (((luma * range) + 127500) / 255000));
    }

    private static byte Half(byte a, byte b) => (byte)((a + b + 1) / 2);

    private static RgbaImage Fit(RgbaImage image, int maxEdge)
    {
        var longest = Math.Max(image.Width, image.Height);
        if (longest <= maxEdge)
        {
            return ImageOps.ScaleNearest(image, maxEdge / longest);
        }

        var w = Math.Max(1, (int)((long)image.Width * maxEdge / longest));
        var h = Math.Max(1, (int)((long)image.Height * maxEdge / longest));
        return ImageOps.ResizeNearest(image, w, h);
    }
}
