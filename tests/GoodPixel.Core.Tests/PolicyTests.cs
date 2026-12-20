using GoodPixel.Core.Feedback;
using GoodPixel.Core.Library;

namespace GoodPixel.Core.Tests;

public class PolicyTests
{
    [Theory]
    [InlineData(1_000_000_000L)]
    [InlineData(10_000_000L)]
    [InlineData(24_000_000L)]
    public void SystemClock_timestamp_conversion_does_not_overflow_after_long_uptime(long frequency)
    {
        // 30 days of uptime; nanosecond timestamps (iOS/Android) used to wrap after ~922 s.
        var uptime = TimeSpan.FromDays(30) + TimeSpan.FromMilliseconds(1);
        var timestamp = (long)(uptime.TotalSeconds * frequency);
        Assert.Equal(uptime.TotalMilliseconds, SystemClock.FromTimestamp(timestamp, frequency).TotalMilliseconds, 0);
        Assert.Equal(TimeSpan.FromSeconds(923), SystemClock.FromTimestamp(923 * frequency, frequency));
    }

    [Fact]
    public void FeedbackLimiter_recovers_immediately_if_clock_goes_backwards()
    {
        var clock = new ManualClock();
        clock.Advance(TimeSpan.FromMinutes(15));
        var f = new FeedbackLimiter(clock);
        Assert.True(f.TryEmit(FeedbackKind.Correct));
        clock.Advance(TimeSpan.FromMinutes(-10));
        Assert.True(f.TryEmit(FeedbackKind.Correct));
        Assert.False(f.TryEmit(FeedbackKind.Correct));
        clock.Advance(TimeSpan.FromMilliseconds(60));
        Assert.True(f.TryEmit(FeedbackKind.Correct));
    }

    [Fact]
    public void Autosave_is_due_60s_after_first_change_and_not_reset_by_more_changes()
    {
        var clock = new ManualClock();
        var a = new AutosavePolicy(clock);
        Assert.False(a.IsDirty);
        a.MarkChanged(1);
        clock.Advance(TimeSpan.FromSeconds(30));
        a.MarkChanged(2);
        clock.Advance(TimeSpan.FromSeconds(29));
        Assert.False(a.IsDue);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(a.IsDue);
    }

    [Fact]
    public void Autosave_older_commit_does_not_clear_newer_change()
    {
        var clock = new ManualClock();
        var a = new AutosavePolicy(clock);
        a.MarkChanged(1);
        a.MarkChanged(2);
        a.MarkCommitted(1);
        Assert.True(a.IsDirty);
        a.MarkCommitted(2);
        Assert.False(a.IsDirty);
        Assert.Null(a.DueAt);
        a.MarkChanged(2);
        Assert.False(a.IsDirty);
    }

    [Fact]
    public void Feedback_limiter_rate_limits_per_kind()
    {
        var clock = new ManualClock();
        var f = new FeedbackLimiter(clock);
        Assert.True(f.TryEmit(FeedbackKind.Correct));
        Assert.False(f.TryEmit(FeedbackKind.Correct));
        Assert.True(f.TryEmit(FeedbackKind.Mistake));
        clock.Advance(TimeSpan.FromMilliseconds(60));
        Assert.True(f.TryEmit(FeedbackKind.Correct));
        Assert.False(f.TryEmit(FeedbackKind.Mistake));
        Assert.True(f.TryEmit(FeedbackKind.Completed));
        Assert.True(f.TryEmit(FeedbackKind.Completed));
        Assert.Null(FeedbackLimiter.ForOutcome(PaintOutcome.NoChange));
        Assert.Null(FeedbackLimiter.ForOutcome(PaintOutcome.Locked));
        Assert.Equal(FeedbackKind.Mistake, FeedbackLimiter.ForOutcome(PaintOutcome.Wrong));
    }

    [Fact]
    public void Palette_layout_pages_with_settings_first()
    {
        var l = PaletteLayout.Portrait(23);
        Assert.Equal(10, l.PerPage);
        Assert.Equal(3, l.ColorPageCount);
        Assert.Equal(4, l.TotalPages);
        Assert.True(PaletteLayout.IsSettingsPage(0));
        Assert.Equal(1, l.PageForColor(0));
        Assert.Equal(3, l.PageForColor(22));
        Assert.Equal([20, 21, 22], l.ColorsOnPage(3));
        Assert.Empty(l.ColorsOnPage(0));
        Assert.Empty(l.ColorsOnPage(4));
    }

    [Fact]
    public void Palette_rotation_repages_all_19_colors_without_losing_selected_color()
    {
        // The reported puzzle has 19 colors. Landscape fits 2 columns by
        // 3 rows on a phone; portrait must return to 5 by 2.
        var portrait = PaletteLayout.Portrait(19);
        var landscape = PaletteLayout.Fit(19, 210, 260, 84, portraitPhone: false);
        Assert.Equal(10, portrait.PerPage);
        Assert.Equal(6, landscape.PerPage);

        foreach (var layout in new[] { portrait, landscape, portrait })
        {
            Assert.Equal(Enumerable.Range(0, 19),
                Enumerable.Range(1, layout.ColorPageCount).SelectMany(layout.ColorsOnPage));
            foreach (var selected in Enumerable.Range(0, 19))
            {
                Assert.Contains(selected, layout.ColorsOnPage(layout.PageForColor(selected)));
            }
        }
    }

    [Fact]
    public void Side_palette_uses_only_the_rows_it_needs()
    {
        var small = PaletteLayout.Fit(6, 258, 620, 84, portraitPhone: false);
        Assert.Equal((3, 2, 1), (small.Columns, small.Rows, small.ColorPageCount));

        var large = PaletteLayout.Fit(40, 258, 620, 84, portraitPhone: false);
        Assert.Equal((3, 7), (large.Columns, large.Rows));
    }

    private static LibraryItem Item(string title, int n, int k, int correct = 0, bool started = false, int day = 1, string cat = "Animals", string[]? tags = null, int? played = null) => new()
    {
        PuzzleId = Guid.Parse($"00000000-0000-0000-0000-{n:D12}"),
        PackageHash = "x",
        Title = title,
        Category = cat,
        Tags = tags ?? [],
        DatePublished = new DateTimeOffset(2026, 1, day, 0, 0, 0, TimeSpan.Zero),
        Width = 1,
        Height = n,
        PlayableCount = n,
        ColorCount = k,
        Source = PuzzleSource.Bundled,
        CorrectCount = correct,
        HasProgress = started,
        LastPlayed = played is { } p ? new DateTimeOffset(2026, 2, p, 0, 0, 0, TimeSpan.Zero) : null,
    };

    [Fact]
    public void Library_percent_and_status()
    {
        Assert.Equal(ProgressStatus.NotStarted, Item("a", 100, 2).Status);
        var nearly = Item("a", 1000, 2, correct: 999, started: true);
        Assert.Equal(99, nearly.Percent);
        Assert.Equal(ProgressStatus.InProgress, nearly.Status);
        Assert.Equal(1, Item("a", 1000, 2, correct: 2, started: true).Percent);
        Assert.Equal(0, Item("a", 1000, 2, correct: 0, started: true).Percent);
        var done = Item("a", 1000, 2, correct: 1000, started: true);
        Assert.Equal(100, done.Percent);
        Assert.Equal(ProgressStatus.Completed, done.Status);
    }

    [Fact]
    public void Library_search_ignores_case_and_diacritics_and_matches_tags()
    {
        var items = new[] { Item("Café Cow", 10, 2), Item("Dog", 20, 2, tags: ["farm"]), Item("Cat", 30, 2, cat: "Pets") };
        Assert.Equal("Café Cow", Assert.Single(new LibraryQuery { Search = "cafe" }.Apply(items)).Title);
        Assert.Equal("Dog", Assert.Single(new LibraryQuery { Search = "FARM" }.Apply(items)).Title);
        Assert.Equal("Cat", Assert.Single(new LibraryQuery { Search = "pet" }.Apply(items)).Title);
        Assert.Equal("Cat", Assert.Single(new LibraryQuery { Category = "pets" }.Apply(items)).Title);
    }

    [Fact]
    public void Library_sorts_are_deterministic()
    {
        var items = new[] { Item("B", 5000, 40, day: 2), Item("A", 100, 3, day: 3, started: true, played: 5), Item("C", 900, 10, day: 1, started: true, played: 9) };
        Assert.Equal(["A", "B", "C"], new LibraryQuery { Sort = LibrarySort.Newest }.Apply(items).Select(i => i.Title));
        Assert.Equal(["C", "B", "A"], new LibraryQuery { Sort = LibrarySort.Oldest }.Apply(items).Select(i => i.Title));
        Assert.Equal(["A", "B", "C"], new LibraryQuery { Sort = LibrarySort.TitleAscending }.Apply(items).Select(i => i.Title));
        Assert.Equal(["A", "C", "B"], new LibraryQuery { Sort = LibrarySort.Easiest }.Apply(items).Select(i => i.Title));
        Assert.Equal(["B", "C", "A"], new LibraryQuery { Sort = LibrarySort.Hardest }.Apply(items).Select(i => i.Title));
        Assert.Equal(["C", "A", "B"], new LibraryQuery { Sort = LibrarySort.RecentlyPlayed }.Apply(items).Select(i => i.Title));
        var created = Item("New", 64, 4) with { AddedAt = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero) };
        Assert.Equal(["New", "C", "A", "B"], new LibraryQuery { Sort = LibrarySort.RecentlyPlayed }.Apply([.. items, created]).Select(i => i.Title));
        Assert.Equal(["A", "C"], new LibraryQuery { Status = ProgressStatus.InProgress }.Apply(items).Select(i => i.Title));
    }
}
