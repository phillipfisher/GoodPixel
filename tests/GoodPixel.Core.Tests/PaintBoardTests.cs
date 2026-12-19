using GoodPixel.Core;

namespace GoodPixel.Core.Tests;

public class PaintBoardTests
{
    // 3x2: [0, 1, T] / [1, 0, 0]  (T = transparent)
    internal static PuzzleImage Small() => new(3, 2, [new Rgb(255, 0, 0), new Rgb(0, 0, 255)], [0, 1, -1, 1, 0, 0]);

    [Fact]
    public void Counts_and_totals_are_derived_from_target()
    {
        var p = Small();
        Assert.Equal(5, p.PlayableCount);
        Assert.Equal(3, p.TotalForColor(0));
        Assert.Equal(2, p.TotalForColor(1));
        Assert.Equal(2, p.UsedColorCount);
        Assert.Equal(Difficulty.Beginner, p.Difficulty);
    }

    [Fact]
    public void Correct_paint_locks_cell()
    {
        var b = new PaintBoard(Small());
        Assert.Equal(PaintOutcome.Correct, b.Paint(0, 0, 0, smartFill: false));
        Assert.Equal(CellState.Correct, b.StateAt(0, 0));
        Assert.Equal(PaintOutcome.Locked, b.Paint(0, 0, 1, smartFill: false));
        Assert.Equal(PaintOutcome.Locked, b.Paint(0, 0, 0, smartFill: false));
        Assert.Equal(1, b.CorrectCount);
        Assert.Equal(1, b.CorrectForColor(0));
    }

    [Fact]
    public void Wrong_paint_can_be_replaced_and_fixed()
    {
        var b = new PaintBoard(Small());
        Assert.Equal(PaintOutcome.Wrong, b.Paint(0, 0, 1, smartFill: false));
        Assert.Equal(CellState.Wrong, b.StateAt(0, 0));
        Assert.Equal(1, b.WrongCount);
        Assert.Equal(PaintOutcome.NoChange, b.Paint(0, 0, 1, smartFill: false));
        Assert.Equal(PaintOutcome.Correct, b.Paint(0, 0, 0, smartFill: false));
        Assert.Equal(0, b.WrongCount);
        Assert.Equal(1, b.CorrectCount);
    }

    [Fact]
    public void Smart_fill_ignores_mismatches_and_does_not_overwrite_wrong()
    {
        var b = new PaintBoard(Small());
        b.Paint(1, 0, 0, smartFill: false); // wrong
        Assert.Equal(PaintOutcome.IgnoredBySmartFill, b.Paint(1, 0, 0, smartFill: true));
        Assert.Equal(PaintOutcome.IgnoredBySmartFill, b.Paint(0, 0, 1, smartFill: true));
        Assert.Equal(CellState.Uncolored, b.StateAt(0, 0));
        Assert.Equal(PaintOutcome.Correct, b.Paint(1, 0, 1, smartFill: true));
    }

    [Fact]
    public void Transparent_and_out_of_bounds_are_not_playable()
    {
        var b = new PaintBoard(Small());
        Assert.Equal(PaintOutcome.NotPlayable, b.Paint(2, 0, 0, smartFill: false));
        Assert.Equal(PaintOutcome.NotPlayable, b.Paint(-1, 0, 0, smartFill: false));
        Assert.Equal(PaintOutcome.NotPlayable, b.Paint(0, 5, 0, smartFill: false));
        Assert.Equal(CellState.NotPlayable, b.StateAt(2, 0));
        Assert.Equal(0, b.Revision);
    }

    [Fact]
    public void Completion_reported_once_on_final_correct_cell()
    {
        var b = new PaintBoard(Small());
        var outcomes = new List<PaintOutcome>
        {
            b.Paint(0, 0, 0, false), b.Paint(1, 0, 1, false), b.Paint(0, 1, 1, false), b.Paint(1, 1, 0, false),
        };
        Assert.All(outcomes, o => Assert.Equal(PaintOutcome.Correct, o));
        Assert.False(b.IsComplete);
        Assert.Equal(PaintOutcome.Completed, b.Paint(2, 1, 0, false));
        Assert.True(b.IsComplete);
        Assert.True(b.IsColorComplete(0));
        Assert.Equal(PaintOutcome.Locked, b.Paint(2, 1, 0, false));
    }

    [Fact]
    public void FromPainted_restores_counts_and_rejects_invalid()
    {
        var p = Small();
        var b = PaintBoard.FromPainted(p, [0, 0, -1, -1, 0, 1]);
        Assert.Equal(2, b.CorrectCount);
        Assert.Equal(2, b.WrongCount);
        Assert.Throws<ArgumentException>(() => PaintBoard.FromPainted(p, [0, 0, 0, -1, -1, -1]));
        Assert.Throws<ArgumentException>(() => PaintBoard.FromPainted(p, [5, -1, -1, -1, -1, -1]));
        Assert.Throws<ArgumentException>(() => PaintBoard.FromPainted(p, [0]));
    }

    [Fact]
    public void Reset_clears_and_marks_everything_dirty()
    {
        var b = new PaintBoard(Small());
        b.Paint(0, 0, 0, false);
        var dirty = new List<int>();
        b.DrainDirty(dirty);
        Assert.Equal([0], dirty);
        var rev = b.Revision;
        b.Reset();
        Assert.Equal(0, b.CorrectCount);
        Assert.True(b.Revision > rev);
        dirty.Clear();
        b.DrainDirty(dirty);
        Assert.Equal([-1], dirty);
    }

    [Fact]
    public void Palette_index_out_of_range_throws()
    {
        var b = new PaintBoard(Small());
        Assert.Throws<ArgumentOutOfRangeException>(() => b.Paint(0, 0, 2, false));
    }

    [Theory]
    [InlineData(256, 8, Difficulty.Beginner)]
    [InlineData(257, 8, Difficulty.Easy)]
    [InlineData(256, 9, Difficulty.Easy)]
    [InlineData(1024, 15, Difficulty.Easy)]
    [InlineData(4096, 30, Difficulty.Medium)]
    [InlineData(16384, 50, Difficulty.Hard)]
    [InlineData(16385, 2, Difficulty.Expert)]
    [InlineData(10, 51, Difficulty.Expert)]
    public void Difficulty_bands(int n, int k, Difficulty expected) =>
        Assert.Equal(expected, DifficultyClassifier.Classify(n, k));

    [Fact]
    public void Rgb_hex_roundtrip_and_contrast()
    {
        Assert.True(Rgb.TryParseHex("#a1B2c3", out var c));
        Assert.Equal("#A1B2C3", c.ToHex());
        Assert.False(Rgb.TryParseHex("A1B2C3", out _));
        Assert.False(Rgb.TryParseHex("#A1B2C", out _));
        Assert.False(Rgb.TryParseHex("#GGGGGG", out _));
        Assert.Equal(21.0, Rgb.ContrastRatio(new Rgb(0, 0, 0), new Rgb(255, 255, 255)), 3);
        Assert.Equal(new Rgb(255, 255, 255), new Rgb(0, 0, 0).ContrastingText());
    }

    [Fact]
    public void FindUnsolved_skips_correct_cells_and_wraps()
    {
        var b = new PaintBoard(Small());
        Assert.Equal(0, b.FindUnsolved(0));
        Assert.Equal(4, b.FindUnsolved(0, start: 1));
        b.Paint(1, 1, 1, smartFill: false);
        Assert.Equal(4, b.FindUnsolved(0, start: 4));
        Assert.Equal(0, b.FindUnsolved(0, start: 6));
        b.Paint(0, 0, 0, smartFill: false);
        Assert.Equal(4, b.FindUnsolved(0, start: 0));
        b.Paint(1, 1, 0, smartFill: false);
        b.Paint(2, 1, 0, smartFill: false);
        Assert.Equal(-1, b.FindUnsolved(0));
        Assert.Equal(1, b.FindUnsolved(1));
        Assert.Equal(-1, b.FindUnsolved(5));
    }
}
