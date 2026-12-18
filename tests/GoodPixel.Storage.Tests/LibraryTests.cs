using GoodPixel.Core;
using GoodPixel.Storage.Library;
using GoodPixel.Storage.Progress;
using GoodPixel.Storage.Settings;

namespace GoodPixel.Storage.Tests;

public sealed class LibraryTests : IDisposable
{
    private readonly TempRoot _root = new();
    private readonly ManualClock _clock = new();

    public void Dispose() => _root.Dispose();

    private async Task<LibraryService> NewLibraryAsync(params string[] bundled)
    {
        var lib = new LibraryService(_root.Paths, new FixtureBundle(bundled.Length == 0 ? ["beginner", "easy"] : bundled), _clock);
        await lib.InitializeAsync(TestContext.Current.CancellationToken);
        return lib;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BundledPuzzlesAppearInDiscoverButNotArtwork()
    {
        using var lib = await NewLibraryAsync();
        Assert.Equal(2, lib.DiscoverItems().Count);
        Assert.Empty(lib.ArtworkItems());
    }

    [Fact]
    public async Task ProgressPersistsAndSurvivesIndexLoss()
    {
        var pkg = Fixtures.Package("beginner");
        using (var lib = await NewLibraryAsync())
        {
            await lib.SaveProgressAsync(pkg, Fixtures.State(pkg, _clock.UtcNow), Fixtures.Painted(pkg.Image, 10), 10, Ct);
            Assert.Single(lib.ArtworkItems());
        }

        File.Delete(_root.Paths.IndexFile);
        using var again = await NewLibraryAsync();
        var item = Assert.Single(again.ArtworkItems());
        Assert.Equal(10, item.CorrectCount);
        var opened = await again.OpenAsync(Fixtures.Beginner, Ct);
        Assert.Equal(10, opened.Board.CorrectCount);
        Assert.Equal(ProgressLoadStatus.Loaded, opened.LoadStatus);
    }

    [Fact]
    public async Task CorruptNewestGenerationRecoversPrevious()
    {
        var pkg = Fixtures.Package("beginner");
        using var lib = await NewLibraryAsync();
        await lib.SaveProgressAsync(pkg, Fixtures.State(pkg, _clock.UtcNow), Fixtures.Painted(pkg.Image, 5), 5, Ct);
        await lib.SaveProgressAsync(pkg, Fixtures.State(pkg, _clock.UtcNow), Fixtures.Painted(pkg.Image, 9), 9, Ct);

        var newest = Directory.GetDirectories(_root.Paths.ProgressDir(pkg.PuzzleId)).OrderDescending().First();
        File.WriteAllBytes(Path.Combine(newest, "colored.png"), [1, 2, 3]);

        var load = lib.Progress.Load(pkg.PuzzleId, pkg.Image, pkg.Sha256);
        Assert.Equal(ProgressLoadStatus.Recovered, load.Status);
        Assert.Equal(5, PaintBoard.FromPainted(pkg.Image, load.Snapshot!.Painted).CorrectCount);
    }

    [Fact]
    public async Task ProgressForDifferentHashIsRejected()
    {
        var pkg = Fixtures.Package("beginner");
        using var lib = await NewLibraryAsync();
        await lib.SaveProgressAsync(pkg, Fixtures.State(pkg, _clock.UtcNow), Fixtures.Painted(pkg.Image, 5), 5, Ct);
        var variant = Fixtures.Variant("beginner");
        Assert.Equal(ProgressLoadStatus.Invalid, lib.Progress.Load(pkg.PuzzleId, variant.Image, variant.Sha256).Status);
    }

    [Fact]
    public async Task RestartKeepsArtworkAtZeroAndDeleteRemovesIt()
    {
        var pkg = Fixtures.Package("beginner");
        using var lib = await NewLibraryAsync();
        await lib.SaveProgressAsync(pkg, Fixtures.State(pkg, _clock.UtcNow), Fixtures.Painted(pkg.Image, 5), 5, Ct);

        await lib.RestartAsync(pkg.PuzzleId, Ct);
        var item = Assert.Single(lib.ArtworkItems());
        Assert.Equal(0, item.CorrectCount);

        await lib.DeleteArtworkAsync(pkg.PuzzleId, Ct);
        Assert.Empty(lib.ArtworkItems());
        Assert.Contains(lib.DiscoverItems(), i => i.PuzzleId == pkg.PuzzleId);
        Assert.False(lib.Progress.Exists(pkg.PuzzleId));
    }

    [Fact]
    public async Task ClearCompletedOnlyClearsFinishedPuzzles()
    {
        var b = Fixtures.Package("beginner");
        var e = Fixtures.Package("easy");
        using var lib = await NewLibraryAsync();
        await lib.SaveProgressAsync(b, Fixtures.State(b, _clock.UtcNow), Fixtures.Painted(b.Image, int.MaxValue), b.Image.PlayableCount, Ct);
        await lib.SaveProgressAsync(e, Fixtures.State(e, _clock.UtcNow), Fixtures.Painted(e.Image, 3), 3, Ct);

        Assert.Equal(1, await lib.ClearCompletedAsync(Ct));
        Assert.Equal(Fixtures.Easy, Assert.Single(lib.ArtworkItems()).PuzzleId);
    }

    [Fact]
    public async Task PersonalImportDetectsDuplicatesAndConflicts()
    {
        using var lib = await NewLibraryAsync();
        Assert.Equal(ImportStatus.Added, (await lib.ImportPackageAsync(Fixtures.Bytes("medium"), Ct)).Status);
        Assert.Equal(ImportStatus.AlreadyPresent, (await lib.ImportPackageAsync(Fixtures.Bytes("medium"), Ct)).Status);
        Assert.Equal(ImportStatus.Conflict, (await lib.ImportPackageAsync(Fixtures.Variant("medium").Bytes.ToArray(), Ct)).Status);
        Assert.Equal(ImportStatus.Conflict, (await lib.ImportPackageAsync(Fixtures.Variant("beginner").Bytes.ToArray(), Ct)).Status);
        Assert.Equal(ImportStatus.Invalid, (await lib.ImportPackageAsync([0x50, 0x4b, 1, 2], Ct)).Status);

        Assert.Single(lib.CreationItems());
        Assert.DoesNotContain(lib.DiscoverItems(), i => i.PuzzleId == Fixtures.Medium);
        Assert.Equal(Fixtures.Medium, Assert.Single(lib.ArtworkItems()).PuzzleId);

        await lib.DeleteArtworkAsync(Fixtures.Medium, Ct);
        Assert.Empty(lib.CreationItems());
        Assert.Empty(lib.ArtworkItems());
        Assert.False(File.Exists(_root.Paths.PackageFile(PuzzleStorageSource.Personal, Fixtures.Medium)));
    }

    [Fact]
    public async Task RemovedDownloadKeepsProgressAndCanBeRestored()
    {
        var pkg = Fixtures.Package("medium");
        using (var lib = await NewLibraryAsync())
        {
            Assert.Equal(ImportStatus.Added, (await lib.AddDownloadedAsync(pkg, "puzzles/a/x--1.goodpixel", new string('a', 40), Ct)).Status);
            Assert.Contains(lib.DiscoverItems(), i => i.PuzzleId == pkg.PuzzleId);
            await lib.SaveProgressAsync(pkg, Fixtures.State(pkg, _clock.UtcNow), Fixtures.Painted(pkg.Image, 7), 7, Ct);

            Assert.Equal(pkg.Bytes.Length, await lib.RemoveDownloadsAsync([pkg.PuzzleId], Ct));
            Assert.DoesNotContain(lib.DiscoverItems(), i => i.PuzzleId == pkg.PuzzleId);
            Assert.False(lib.IsPackageAvailable(pkg.PuzzleId));
        }

        using var again = await NewLibraryAsync();
        Assert.Equal(7, Assert.Single(again.ArtworkItems()).CorrectCount);
        Assert.Equal(ImportStatus.Added, (await again.AddDownloadedAsync(pkg, "puzzles/a/x--1.goodpixel", new string('a', 40), Ct)).Status);
        Assert.True(again.IsPackageAvailable(pkg.PuzzleId));
        Assert.Equal(7, (await again.OpenAsync(pkg.PuzzleId, Ct)).Board.CorrectCount);
    }

    [Fact]
    public async Task RevokeDeletesPackageAndProgressAndRefusesRedownload()
    {
        var pkg = Fixtures.Package("medium");
        using var lib = await NewLibraryAsync();
        await lib.AddDownloadedAsync(pkg, "puzzles/b/x--1.goodpixel", new string('b', 40), Ct);
        await lib.SaveProgressAsync(pkg, Fixtures.State(pkg, _clock.UtcNow), Fixtures.Painted(pkg.Image, 7), 7, Ct);

        await lib.RevokeAsync(pkg.PuzzleId, 1, Ct);
        Assert.Empty(lib.ArtworkItems());
        Assert.False(lib.Progress.Exists(pkg.PuzzleId));
        Assert.False(File.Exists(_root.Paths.PackageFile(PuzzleStorageSource.Downloaded, pkg.PuzzleId)));
        Assert.Equal(ImportStatus.Revoked, (await lib.AddDownloadedAsync(pkg, "puzzles/b/x--1.goodpixel", new string('b', 40), Ct)).Status);

        await lib.ReinstateAsync(pkg.PuzzleId, 2, Ct);
        Assert.Equal(ImportStatus.Added, (await lib.AddDownloadedAsync(pkg, "puzzles/b/x--1.goodpixel", new string('b', 40), Ct)).Status);
        Assert.Empty(lib.ArtworkItems());
    }

    [Fact]
    public async Task RetiredPuzzleLeavesDiscoverButStaysInArtwork()
    {
        var pkg = Fixtures.Package("beginner");
        using var lib = await NewLibraryAsync();
        await lib.SaveProgressAsync(pkg, Fixtures.State(pkg, _clock.UtcNow), Fixtures.Painted(pkg.Image, 3), 3, Ct);
        await lib.SetRetiredAsync(pkg.PuzzleId, true, 1, Ct);
        Assert.DoesNotContain(lib.DiscoverItems(), i => i.PuzzleId == pkg.PuzzleId);
        Assert.True(Assert.Single(lib.ArtworkItems()).IsRetired);
    }

    [Fact]
    public void SettingsReadIsTolerantOfCorruption()
    {
        var paths = _root.Paths;
        paths.EnsureCreated();
        File.WriteAllText(paths.SettingsFile, "{\"theme\":\"purple\",\"sound\":false,");
        var store = new SettingsStore(paths);
        Assert.Equal(new AppSettings(), store.Current);

        store.Update(s => s with { SmartFill = true, DownloadQuotaBytes = null });
        var reread = new SettingsStore(paths).Current;
        Assert.True(reread.SmartFill);
        Assert.Null(reread.DownloadQuotaBytes);
    }
}
