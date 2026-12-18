using GoodPixel.Core;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Png;

namespace GoodPixel.Imaging;

/// <summary>Crisp completed-art export: target colours only, no grid, numbers or watermark.</summary>
public static class ArtworkExporter
{
    public const int TargetMaxEdge = 512;

    /// <summary>Largest integer scale keeping the longest edge within 512 (at least 1).</summary>
    public static int ExportScale(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        return Math.Max(1, TargetMaxEdge / Math.Max(width, height));
    }

    public static byte[] ExportPng(PuzzleImage puzzle)
    {
        ArgumentNullException.ThrowIfNull(puzzle);
        return PngEncoder.EncodeScaled(PuzzlePackageWriter.ToRgba(puzzle), ExportScale(puzzle.Width, puzzle.Height));
    }
}
