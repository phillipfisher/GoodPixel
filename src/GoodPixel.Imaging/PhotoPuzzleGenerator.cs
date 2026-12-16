using GoodPixel.Core;
using GoodPixel.Formats.Png;

namespace GoodPixel.Imaging;

/// <summary>A generated, fully opaque puzzle ready to be packaged.</summary>
public sealed record GeneratedPuzzle(PuzzleImage Image)
{
    public int ActualColors => Image.UsedColorCount;

    public Difficulty Difficulty => Image.Difficulty;

    public int Width => Image.Width;

    public int Height => Image.Height;
}

/// <summary>Crop → exact area resize → deterministic quantization. Same input always yields identical output.</summary>
public static class PhotoPuzzleGenerator
{
    /// <param name="size">Output edge length; clamped to <see cref="CreationPresets.MinSize"/>..<see cref="CreationPresets.MaxSize"/>.</param>
    /// <param name="colors">Requested colours; clamped to <see cref="CreationPresets.MinColors"/>..<see cref="CreationPresets.MaxColors"/>.</param>
    public static GeneratedPuzzle Generate(RgbaImage source, CropRect crop, int size, int colors, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var edge = CreationPresets.ClampSize(size);
        var cropped = ImageOps.Crop(source, crop);
        ct.ThrowIfCancellationRequested();
        var resized = ImageOps.ResizeArea(cropped, edge, edge, ct);
        var quantized = ColorQuantizer.Quantize(resized, CreationPresets.ClampColors(colors), ct);
        ct.ThrowIfCancellationRequested();
        return new GeneratedPuzzle(new PuzzleImage(quantized.Width, quantized.Height, quantized.Palette, quantized.Indices));
    }
}
