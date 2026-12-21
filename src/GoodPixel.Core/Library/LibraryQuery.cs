using System.Globalization;

namespace GoodPixel.Core.Library;

public enum PuzzleSource
{
    Bundled,
    Downloaded,
    Personal,
}

public enum ProgressStatus
{
    NotStarted,
    InProgress,
    Completed,
}

public enum LibrarySort
{
    Newest,
    Oldest,
    TitleAscending,
    Easiest,
    Hardest,
    RecentlyPlayed,
}

/// <summary>Display/search projection of one puzzle plus derived progress. Never authoritative.</summary>
public sealed record LibraryItem
{
    /// <summary>Platform list controls (e.g. WinUI) use this as the item's accessible name.</summary>
    public override string ToString() => Title;

    public required Guid PuzzleId { get; init; }

    public required string PackageHash { get; init; }

    public required string Title { get; init; }

    public required string Category { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public required DateTimeOffset DatePublished { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public required int PlayableCount { get; init; }

    public required int ColorCount { get; init; }

    public Difficulty Difficulty => DifficultyClassifier.Classify(PlayableCount, ColorCount);

    public required PuzzleSource Source { get; init; }

    public int CorrectCount { get; init; }

    public DateTimeOffset? LastPlayed { get; init; }

    public bool HasProgress { get; init; }

    public ProgressStatus Status =>
        !HasProgress ? ProgressStatus.NotStarted : CorrectCount >= PlayableCount ? ProgressStatus.Completed : ProgressStatus.InProgress;

    /// <summary>Whole-number percent for list display; 100 only when truly complete.</summary>
    public int Percent => PlayableCount == 0 ? 0
        : CorrectCount >= PlayableCount ? 100
        : CorrectCount > 0 ? Math.Clamp((int)(CorrectCount * 100L / PlayableCount), 1, 99)
        : 0;

    /// <summary>Retired official puzzles stay playable if started but are hidden from Discover.</summary>
    public bool IsRetired { get; init; }

    public DateTimeOffset AddedAt { get; init; }
}

public sealed record LibraryQuery
{
    public string? Search { get; init; }

    public string? Category { get; init; }

    public IReadOnlySet<Difficulty>? Difficulties { get; init; }

    public ProgressStatus? Status { get; init; }

    public LibrarySort Sort { get; init; } = LibrarySort.Newest;

    public bool IsFiltered => !string.IsNullOrWhiteSpace(Search) || Category is not null || Difficulties is { Count: > 0 } || Status is not null;

    public IReadOnlyList<LibraryItem> Apply(IEnumerable<LibraryItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var term = Search?.Trim();
        var filtered = items.Where(i =>
            (string.IsNullOrEmpty(term) || Matches(i, term)) &&
            (Category is null || string.Equals(i.Category, Category, StringComparison.OrdinalIgnoreCase)) &&
            (Difficulties is not { Count: > 0 } || Difficulties.Contains(i.Difficulty)) &&
            (Status is null || i.Status == Status));

        // Every ordering ends with title then ID so the result is fully deterministic.
        IOrderedEnumerable<LibraryItem> ordered = Sort switch
        {
            LibrarySort.Oldest => filtered.OrderBy(i => i.DatePublished),
            LibrarySort.TitleAscending => filtered.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase),
            LibrarySort.Easiest => filtered.OrderBy(i => i.Difficulty).ThenBy(i => i.PlayableCount).ThenBy(i => i.ColorCount),
            LibrarySort.Hardest => filtered.OrderByDescending(i => i.Difficulty).ThenByDescending(i => i.PlayableCount).ThenByDescending(i => i.ColorCount),
            // Never-played items (e.g. a just-created puzzle) rank by when they were added.
            LibrarySort.RecentlyPlayed => filtered.OrderByDescending(i => i.LastPlayed ?? i.AddedAt),
            _ => filtered.OrderByDescending(i => i.DatePublished),
        };

        return ordered
            .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(i => i.PuzzleId)
            .ToList();
    }

    public static bool Matches(LibraryItem item, string term)
    {
        ArgumentNullException.ThrowIfNull(item);
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return compare.IndexOf(item.Title, term, Options) >= 0
            || compare.IndexOf(item.Category, term, Options) >= 0
            || item.Tags.Any(t => compare.IndexOf(t, term, Options) >= 0);
    }
}
