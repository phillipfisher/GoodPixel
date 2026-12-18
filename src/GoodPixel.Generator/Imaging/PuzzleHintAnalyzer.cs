using GoodPixel.Core;

namespace GoodPixel.Generator.Imaging;

/// <summary>Informational legibility hints. Thresholds only add warnings; they never block generation.</summary>
public static class PuzzleHintAnalyzer
{
    public const double IsolatedWarnShare = 0.15;
    public const double DominantWarnShare = 0.75;
    public const double TransparentWarnShare = 0.85;

    /// <summary>Colours closer than this weighted distance (2ΔR²+4ΔG²+3ΔB²) are flagged as hard to tell apart.</summary>
    public const long NearIdenticalDistance = 9L * 12 * 12;

    public static PuzzleHints Analyze(PuzzleImage puzzle, List<Diagnostic>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(puzzle);
        int w = puzzle.Width, h = puzzle.Height;
        var isolated = 0;
        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var t = puzzle.TargetAt(x, y);
                if (t == PuzzleImage.Transparent)
                {
                    continue;
                }

                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
                if (!SameAt(puzzle, x - 1, y, t) && !SameAt(puzzle, x + 1, y, t) && !SameAt(puzzle, x, y - 1, t) && !SameAt(puzzle, x, y + 1, t))
                {
                    isolated++;
                }
            }
        }

        var playable = puzzle.PlayableCount;
        var total = (double)w * h;
        var dominant = 0;
        for (var c = 0; c < puzzle.Palette.Count; c++)
        {
            dominant = Math.Max(dominant, puzzle.TotalForColor(c));
        }

        var near = new List<int[]>();
        for (var a = 0; a < puzzle.Palette.Count; a++)
        {
            for (var b = a + 1; b < puzzle.Palette.Count; b++)
            {
                if (Distance(puzzle.Palette[a], puzzle.Palette[b]) < NearIdenticalDistance)
                {
                    near.Add([a + 1, b + 1]);
                }
            }
        }

        var hints = new PuzzleHints
        {
            IsolatedCellShare = Round(playable == 0 ? 0 : (double)isolated / playable),
            DominantColorShare = Round(playable == 0 ? 0 : (double)dominant / playable),
            TransparentShare = Round((total - playable) / total),
            EffectiveAreaShare = Round(maxX < 0 ? 0 : (double)(maxX - minX + 1) * (maxY - minY + 1) / total),
            NearIdenticalColors = near,
        };

        if (warnings is not null)
        {
            if (hints.IsolatedCellShare > IsolatedWarnShare)
            {
                warnings.Add(Diagnostic.Warn("hint.isolated_cells", $"{hints.IsolatedCellShare:P0} of cells are isolated single pixels; the puzzle may look noisy. Consider fewer colours or a larger grid."));
            }

            if (near.Count > 0)
            {
                warnings.Add(Diagnostic.Warn("hint.near_identical_colors", $"{near.Count} palette colour pair(s) are very similar and may be hard to tell apart (e.g. {near[0][0]} and {near[0][1]})."));
            }

            if (hints.DominantColorShare > DominantWarnShare && puzzle.Palette.Count > 1)
            {
                warnings.Add(Diagnostic.Warn("hint.dominant_color", $"One colour fills {hints.DominantColorShare:P0} of playable cells."));
            }

            if (hints.TransparentShare > TransparentWarnShare)
            {
                warnings.Add(Diagnostic.Warn("hint.mostly_transparent", $"{hints.TransparentShare:P0} of the grid is transparent; consider a tighter crop."));
            }
        }

        return hints;
    }

    private static bool SameAt(PuzzleImage p, int x, int y, int t) => p.InBounds(x, y) && p.TargetAt(x, y) == t;

    private static long Distance(Rgb a, Rgb b)
    {
        long dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        return (2 * dr * dr) + (4 * dg * dg) + (3 * db * db);
    }

    private static double Round(double v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);
}
