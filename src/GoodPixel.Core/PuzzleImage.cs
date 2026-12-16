namespace GoodPixel.Core;

/// <summary>
/// Immutable target artwork: width, height, ordered palette and a palette index per pixel
/// (<see cref="Transparent"/> for non-playable pixels). Numbers shown to players are index + 1.
/// </summary>
public sealed class PuzzleImage
{
    public const int Transparent = -1;

    private readonly int[] _target;
    private readonly int[] _totalPerColor;

    public PuzzleImage(int width, int height, IReadOnlyList<Rgb> palette, int[] target)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentNullException.ThrowIfNull(palette);
        ArgumentNullException.ThrowIfNull(target);
        if ((long)width * height != target.Length)
        {
            throw new ArgumentException("Target length does not match dimensions.", nameof(target));
        }

        if (palette.Count == 0)
        {
            throw new ArgumentException("Palette must not be empty.", nameof(palette));
        }

        if (palette.Distinct().Count() != palette.Count)
        {
            throw new ArgumentException("Palette entries must be unique.", nameof(palette));
        }

        Width = width;
        Height = height;
        Palette = palette.ToArray();
        _target = (int[])target.Clone();
        _totalPerColor = new int[Palette.Count];
        var playable = 0;
        foreach (var t in _target)
        {
            if (t == Transparent)
            {
                continue;
            }

            if ((uint)t >= (uint)Palette.Count)
            {
                throw new ArgumentException("Target references a colour outside the palette.", nameof(target));
            }

            _totalPerColor[t]++;
            playable++;
        }

        PlayableCount = playable;
        UsedColorCount = _totalPerColor.Count(c => c > 0);
    }

    public int Width { get; }

    public int Height { get; }

    public IReadOnlyList<Rgb> Palette { get; }

    public int PlayableCount { get; }

    /// <summary>Distinct opaque colours actually used (K in the difficulty algorithm).</summary>
    public int UsedColorCount { get; }

    public Difficulty Difficulty => DifficultyClassifier.Classify(PlayableCount, UsedColorCount);

    public ReadOnlySpan<int> Target => _target;

    public int TargetAt(int x, int y) => _target[(y * Width) + x];

    public int TargetAt(int index) => _target[index];

    public bool IsPlayable(int x, int y) => InBounds(x, y) && _target[(y * Width) + x] != Transparent;

    public bool InBounds(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height;

    public int TotalForColor(int paletteIndex) => _totalPerColor[paletteIndex];
}
