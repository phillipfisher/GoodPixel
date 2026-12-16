using System.Globalization;
using System.Text;
using GoodPixel.Formats.Packages;

namespace GoodPixel.Imaging;

/// <summary>Builds immutable personal .goodpixel packages from generated puzzles.</summary>
public static class PersonalPuzzleFactory
{
    public const int MaxTitleLength = 60;
    public const string Category = "Personal";

    /// <summary>"Photo Puzzle — YYYY-MM-DD", with the smallest free " (n)" suffix (n ≥ 2) if taken (case-insensitive).</summary>
    public static string AutoTitle(DateOnly date, IEnumerable<string> existingTitles)
    {
        ArgumentNullException.ThrowIfNull(existingTitles);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in existingTitles)
        {
            if (t is not null)
            {
                taken.Add(t.Trim());
            }
        }

        var baseTitle = "Photo Puzzle \u2014 " + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!taken.Contains(baseTitle))
        {
            return baseTitle;
        }

        for (var n = 2; ; n++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{baseTitle} ({n})");
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>
    /// Normalizes a requested title: runs of control characters and whitespace collapse to one space, the result is
    /// trimmed and truncated to at most <see cref="MaxTitleLength"/> UTF-16 units without splitting a text element.
    /// Empty results fall back to <see cref="AutoTitle"/>.
    /// </summary>
    public static string ResolveTitle(string? requested, DateOnly date, IEnumerable<string> existingTitles)
    {
        var normalized = Normalize(requested);
        return normalized.Length == 0 ? AutoTitle(date, existingTitles) : normalized;
    }

    public static byte[] CreatePackage(GeneratedPuzzle puzzle, string title, Guid puzzleId, DateTimeOffset createdUtc)
    {
        ArgumentNullException.ThrowIfNull(puzzle);
        ArgumentNullException.ThrowIfNull(title);
        var name = Normalize(title);
        if (name.Length == 0)
        {
            throw new ArgumentException("Title must not be empty.", nameof(title));
        }

        var utc = createdUtc.ToUniversalTime();
        var metadata = new PuzzleMetadata
        {
            Name = name,
            Category = Category,
            Tags = [],
            DatePublished = new DateTimeOffset(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero),
            DateIsDateOnly = false,
            Palette = puzzle.Image.Palette,
        };
        return PuzzlePackageWriter.Write(puzzleId, metadata, puzzle.Image);
    }

    private static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var ch in text)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                pendingSpace = sb.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            sb.Append(ch);
        }

        var collapsed = sb.ToString();
        if (collapsed.Length <= MaxTitleLength)
        {
            return collapsed;
        }

        var length = 0;
        var e = StringInfo.GetTextElementEnumerator(collapsed);
        while (e.MoveNext())
        {
            var next = length + e.GetTextElement().Length;
            if (next > MaxTitleLength)
            {
                break;
            }

            length = next;
        }

        return collapsed[..length].TrimEnd();
    }
}
