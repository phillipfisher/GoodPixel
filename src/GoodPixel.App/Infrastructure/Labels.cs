using System.Globalization;
using GoodPixel.App.Resources.Strings;
using GoodPixel.Core;
using GoodPixel.Core.Library;

namespace GoodPixel.App.Infrastructure;

/// <summary>Localized display text for domain values.</summary>
public static class Labels
{
    public static string Of(Difficulty d) => d switch
    {
        Difficulty.Beginner => AppResources.DifficultyBeginner,
        Difficulty.Easy => AppResources.DifficultyEasy,
        Difficulty.Medium => AppResources.DifficultyMedium,
        Difficulty.Hard => AppResources.DifficultyHard,
        _ => AppResources.DifficultyExpert,
    };

    public static string Of(LibrarySort s) => s switch
    {
        LibrarySort.Oldest => AppResources.SortOldest,
        LibrarySort.TitleAscending => AppResources.SortTitle,
        LibrarySort.Easiest => AppResources.SortEasiest,
        LibrarySort.Hardest => AppResources.SortHardest,
        LibrarySort.RecentlyPlayed => AppResources.SortRecent,
        _ => AppResources.SortNewest,
    };

    public static string Of(ProgressStatus s) => s switch
    {
        ProgressStatus.InProgress => AppResources.StatusInProgress,
        ProgressStatus.Completed => AppResources.StatusCompleted,
        _ => AppResources.StatusNotStarted,
    };

    public static string Format(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, format, args);

    /// <summary>Picks the _One or _Other variant (English plural rules for now).</summary>
    public static string Plural(int count, string one, string other) => Format(count == 1 ? one : other, count);

    public static string Bytes(long bytes)
    {
        string[] units = [AppResources.UnitBytes, AppResources.UnitKB, AppResources.UnitMB, AppResources.UnitGB];
        double v = bytes;
        var u = 0;
        while (v >= 1024 && u < units.Length - 1)
        {
            v /= 1024;
            u++;
        }

        var number = u == 0 ? v.ToString("0", CultureInfo.CurrentCulture) : v.ToString(v < 10 ? "0.#" : "0", CultureInfo.CurrentCulture);
        return Format(units[u], number);
    }

    public static string When(DateTimeOffset? utc)
    {
        if (utc is not { } t)
        {
            return AppResources.Never;
        }

        var local = t.ToLocalTime();
        var today = DateTime.Today;
        var time = local.ToString("t", CultureInfo.CurrentCulture);
        if (local.Date == today)
        {
            return Format(AppResources.TodayAt, time);
        }

        if (local.Date == today.AddDays(-1))
        {
            return Format(AppResources.YesterdayAt, time);
        }

        return local.ToString("g", CultureInfo.CurrentCulture);
    }

    public static string Describe(LibraryItem item)
    {
        var status = item.Status switch
        {
            ProgressStatus.InProgress => Format(AppResources.A11yPercentDone, item.Percent),
            ProgressStatus.Completed => AppResources.StatusCompleted,
            _ => AppResources.StatusNotStarted,
        };
        return Format(AppResources.A11yPuzzle, item.Title, item.Category, Of(item.Difficulty), status);
    }
}
