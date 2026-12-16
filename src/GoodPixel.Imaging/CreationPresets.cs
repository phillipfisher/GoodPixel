using GoodPixel.Core;

namespace GoodPixel.Imaging;

/// <summary>A photo-creation preset: square puzzle edge length and requested colour count.</summary>
public sealed record CreationPreset(Difficulty Difficulty, int Size, int Colors);

public static class CreationPresets
{
    public const int MinSize = 16;
    public const int MaxSize = 256;
    public const int MinColors = 2;
    public const int MaxColors = 100;

    /// <summary>The five default presets, Beginner to Expert.</summary>
    public static IReadOnlyList<CreationPreset> All { get; } =
    [
        new(Difficulty.Beginner, 16, 5),
        new(Difficulty.Easy, 32, 12),
        new(Difficulty.Medium, 64, 24),
        new(Difficulty.Hard, 128, 40),
        new(Difficulty.Expert, 256, 75),
    ];

    public static int ClampSize(int size) => Math.Clamp(size, MinSize, MaxSize);

    public static int ClampColors(int colors) => Math.Clamp(colors, MinColors, MaxColors);
}
