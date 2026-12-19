namespace GoodPixel.Core;

/// <summary>
/// Mutable play state for one puzzle. All transitions are O(1) and counters are maintained incrementally.
/// Painted values are palette indices or <see cref="Unpainted"/>.
/// </summary>
public sealed class PaintBoard
{
    public const int Unpainted = -1;

    private readonly int[] _painted;
    private readonly int[] _correctPerColor;
    private readonly List<int> _dirty = [];

    public PaintBoard(PuzzleImage puzzle)
        : this(puzzle, null)
    {
    }

    private PaintBoard(PuzzleImage puzzle, int[]? painted)
    {
        Puzzle = puzzle ?? throw new ArgumentNullException(nameof(puzzle));
        _painted = painted ?? CreateEmpty(puzzle);
        _correctPerColor = new int[puzzle.Palette.Count];
        Recount();
    }

    public PuzzleImage Puzzle { get; }

    public int CorrectCount { get; private set; }

    public int WrongCount { get; private set; }

    public bool IsComplete => CorrectCount == Puzzle.PlayableCount;

    /// <summary>Increments on every state change; used to coalesce saves and thumbnails.</summary>
    public long Revision { get; private set; }

    public ReadOnlySpan<int> Painted => _painted;

    /// <summary>
    /// Restores a board from decoded progress. Throws <see cref="ArgumentException"/> if any value is invalid
    /// (painted transparent pixel, out-of-range index).
    /// </summary>
    public static PaintBoard FromPainted(PuzzleImage puzzle, int[] painted)
    {
        ArgumentNullException.ThrowIfNull(puzzle);
        ArgumentNullException.ThrowIfNull(painted);
        if (painted.Length != puzzle.Target.Length)
        {
            throw new ArgumentException("Progress size does not match puzzle.", nameof(painted));
        }

        for (var i = 0; i < painted.Length; i++)
        {
            var p = painted[i];
            if (p == Unpainted)
            {
                continue;
            }

            if ((uint)p >= (uint)puzzle.Palette.Count)
            {
                throw new ArgumentException($"Progress pixel {i} uses an unknown colour.", nameof(painted));
            }

            if (puzzle.TargetAt(i) == PuzzleImage.Transparent)
            {
                throw new ArgumentException($"Progress pixel {i} paints a transparent target.", nameof(painted));
            }
        }

        return new PaintBoard(puzzle, (int[])painted.Clone());
    }

    public int CorrectForColor(int paletteIndex) => _correctPerColor[paletteIndex];

    public bool IsColorComplete(int paletteIndex) => _correctPerColor[paletteIndex] == Puzzle.TotalForColor(paletteIndex);

    /// <summary>
    /// Index of the first cell at or after <paramref name="start"/> (wrapping around) whose target is
    /// <paramref name="paletteIndex"/> and is not yet painted with it; -1 when none remain.
    /// </summary>
    public int FindUnsolved(int paletteIndex, int start = 0)
    {
        var n = _painted.Length;
        if ((uint)paletteIndex >= (uint)Puzzle.Palette.Count || n == 0 || IsColorComplete(paletteIndex))
        {
            return -1;
        }

        start = ((start % n) + n) % n;
        for (var k = 0; k < n; k++)
        {
            var i = start + k;
            if (i >= n)
            {
                i -= n;
            }

            if (Puzzle.TargetAt(i) == paletteIndex && _painted[i] != paletteIndex)
            {
                return i;
            }
        }

        return -1;
    }

    public int PaintedAt(int x, int y) => _painted[(y * Puzzle.Width) + x];

    public CellState StateAt(int x, int y)
    {
        if (!Puzzle.InBounds(x, y))
        {
            return CellState.NotPlayable;
        }

        var index = (y * Puzzle.Width) + x;
        var target = Puzzle.TargetAt(index);
        if (target == PuzzleImage.Transparent)
        {
            return CellState.NotPlayable;
        }

        var painted = _painted[index];
        return painted == Unpainted ? CellState.Uncolored : painted == target ? CellState.Correct : CellState.Wrong;
    }

    public PaintOutcome Paint(int x, int y, int paletteIndex, bool smartFill)
    {
        if ((uint)paletteIndex >= (uint)Puzzle.Palette.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(paletteIndex));
        }

        if (!Puzzle.InBounds(x, y))
        {
            return PaintOutcome.NotPlayable;
        }

        var index = (y * Puzzle.Width) + x;
        var target = Puzzle.TargetAt(index);
        if (target == PuzzleImage.Transparent)
        {
            return PaintOutcome.NotPlayable;
        }

        var current = _painted[index];
        if (current == target)
        {
            return PaintOutcome.Locked;
        }

        if (paletteIndex == target)
        {
            if (current != Unpainted)
            {
                WrongCount--;
            }

            _painted[index] = paletteIndex;
            _correctPerColor[target]++;
            CorrectCount++;
            MarkDirty(index);
            return IsComplete ? PaintOutcome.Completed : PaintOutcome.Correct;
        }

        if (smartFill)
        {
            return PaintOutcome.IgnoredBySmartFill;
        }

        if (current == paletteIndex)
        {
            return PaintOutcome.NoChange;
        }

        if (current == Unpainted)
        {
            WrongCount++;
        }

        _painted[index] = paletteIndex;
        MarkDirty(index);
        return PaintOutcome.Wrong;
    }

    /// <summary>Clears all progress (explicit, confirmed Restart only).</summary>
    public void Reset()
    {
        Array.Fill(_painted, Unpainted);
        Recount();
        Revision++;
        _dirty.Clear();
        _dirty.Add(-1);
    }

    /// <summary>Copies painted state (for snapshotting a save under a short lock).</summary>
    public int[] SnapshotPainted() => (int[])_painted.Clone();

    /// <summary>
    /// Drains changed cell indices since the last call. A single -1 entry means "everything changed".
    /// </summary>
    public int DrainDirty(List<int> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        var count = _dirty.Count;
        into.AddRange(_dirty);
        _dirty.Clear();
        return count;
    }

    private static int[] CreateEmpty(PuzzleImage puzzle)
    {
        var painted = new int[puzzle.Target.Length];
        Array.Fill(painted, Unpainted);
        return painted;
    }

    private void MarkDirty(int index)
    {
        Revision++;
        _dirty.Add(index);
    }

    private void Recount()
    {
        Array.Clear(_correctPerColor);
        CorrectCount = 0;
        WrongCount = 0;
        for (var i = 0; i < _painted.Length; i++)
        {
            var p = _painted[i];
            if (p == Unpainted)
            {
                continue;
            }

            var target = Puzzle.TargetAt(i);
            if (p == target)
            {
                _correctPerColor[target]++;
                CorrectCount++;
            }
            else
            {
                WrongCount++;
            }
        }
    }
}
