using GoodPixel.Core;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Png;

namespace GoodPixel.Imaging;

/// <summary>Crisp completed-art export: target colours only, no grid, numbers or watermark.</summary>
public static class ArtworkExporter
{
    public const int TargetMaxEdge = 4096;

    /// <summary>Largest integer scale keeping the longest edge within 4096 (at least 1).</summary>
    public static int ExportScale(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        return Math.Max(1, TargetMaxEdge / Math.Max(width, height));
    }

    public static byte[] ExportPng(PuzzleImage puzzle)
    {
        ArgumentNullException.ThrowIfNull(puzzle);
        var art = PuzzlePackageWriter.ToRgba(puzzle);
        return PngEncoder.Encode(ImageOps.ScaleNearest(art, ExportScale(puzzle.Width, puzzle.Height)));
    }
}
