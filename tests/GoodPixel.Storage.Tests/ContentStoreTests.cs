using GoodPixel.Content;
using GoodPixel.Content.Sync;
using GoodPixel.Core;
using GoodPixel.Formats.Content;
using GoodPixel.Storage.Content;
using GoodPixel.Storage.Library;
using GoodPixel.Storage.Settings;

namespace GoodPixel.Storage.Tests;

public sealed class ContentStoreTests : IDisposable
{
    private const string Rev = "1111111111111111111111111111111111111111";
    private const string SourcePath = "puzzles/animals/beginner--a4dce833-0000-0000-0000-000000000000.goodpixel";
    private readonly TempRoot _root = new();
    private readonly ManualClock _clock = new();

    public void Dispose() => _root.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(LibraryService Lib, LibraryContentStore Store, SettingsStore Settings)> OpenAsync()
    {
        _root.Paths.EnsureCreated();
        var lib = new LibraryService(_root.Paths, new FixtureBundle("easy"), _clock);
        await lib.InitializeAsync(Ct);
        var settings = new SettingsStore(_root.Paths);
        return (lib, new LibraryContentStore(lib, settings), settings);
    }

    private static OfficialPackage Official(string name)
    {
        var pkg = Fixtures.Package(name);
        return new(pkg, SourcePath, Rev, GitBlob.Sha1(pkg.Bytes.Span));
    }

    [Fact]
    public async Task SavedOfficialPackageIsDiscoverableAndReportsSource()
    {
        var (lib, store, _) = await OpenAsync();
        using (lib)
        {
            await store.SaveOfficialPackageAsync(Official("beginner"), Ct);
            Assert.Contains(lib.DiscoverItems(), i => i.PuzzleId == Fixtures.Beginner);
            var info = await store.GetLocalPuzzleAsync(Fixtures.Beginner, Ct);
            Assert.NotNull(info);
            Assert.Equal(LocalPuzzleSource.Official, info.Source);
            Assert.True(info.HasPackage);
            Assert.Equal(SourcePath, info.SourcePath);
            Assert.Equal(Fixtures.Package("beginner").Sha256, info.Sha256);
            Assert.Equal(Official("beginner").BlobSha, lib.Official.Records[Fixtures.Beginner].BlobSha);
            Assert.Equal(LocalPuzzleSource.Bundled, (await store.GetLocalPuzzleAsync(Fixtures.Easy, Ct))!.Source);
            Assert.Null(await store.GetLocalPuzzleAsync(Fixtures.Medium, Ct));
        }
    }

    [Fact]
    public async Task NoticeStateBlobsRevisionAndChecksSurviveRestart()
    {
        var attempted = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var blob = Official("beginner").BlobSha;
        var (lib, store, _) = await OpenAsync();
        using (lib)
        {
            await store.SaveOfficialPackageAsync(Official("beginner"), Ct);
            await store.MarkBlobHandledAsync(blob, Ct);
            await store.AddKnownBlobsAsync([blob, new string('e', 40)], Ct);
            await store.SetProcessedRevisionAsync(Rev, Ct);
            await store.SaveNoticeStateAsync(new PuzzleNoticeState(Fixtures.Beginner, 4, WithdrawalAction.Retire, Rev), Ct);
            await store.RecordCheckAsync(attempted, completedSuccessfully: true, Ct);
            await store.RecordCheckAsync(attempted.AddHours(1), completedSuccessfully: false, Ct);
        }

        (lib, store, _) = await OpenAsync();
        using (lib)
        {
            Assert.True(await store.IsBlobHandledAsync(blob, Ct));
            Assert.False(await store.IsBlobHandledAsync(new string('e', 40), Ct));
            Assert.Equal(2, lib.Official.KnownBlobs.Count);
            Assert.Equal(Rev, await store.GetProcessedRevisionAsync(Ct));
            var state = Assert.Single(await store.GetNoticeStatesAsync(Ct)).Value;
            Assert.Equal(new PuzzleNoticeState(Fixtures.Beginner, 4, WithdrawalAction.Retire, Rev), state);
            Assert.DoesNotContain(lib.DiscoverItems(), i => i.PuzzleId == Fixtures.Beginner);
            Assert.Equal(attempted, lib.Official.LastSuccessfulCheck);
            Assert.Equal(attempted.AddHours(1), lib.Official.LastCheckAttempt);
        }
    }

    [Fact]
    public async Task RevokeDeletesPackageAndProgressForgetsBlobButNeverTouchesPersonal()
    {
        var (lib, store, _) = await OpenAsync();
        using (lib)
        {
            var official = Official("beginner");
            var pkg = official.Package;
            await store.SaveOfficialPackageAsync(official, Ct);
            await store.MarkBlobHandledAsync(official.BlobSha, Ct);
            await lib.SaveProgressAsync(pkg, Fixtures.State(pkg, _clock.UtcNow), Fixtures.Painted(pkg.Image, 3), 3, Ct);
            await store.DeletePackageAndProgressAsync(Fixtures.Beginner, Ct);
            Assert.Null(lib.Find(Fixtures.Beginner));
            Assert.Empty(lib.ArtworkItems());
            Assert.True(lib.Official.IsRevoked(Fixtures.Beginner));
            Assert.False(await store.IsBlobHandledAsync(official.BlobSha, Ct));

            var personal = Fixtures.Package("medium");
            await lib.AddPersonalAsync(personal, Ct);
            await store.SaveNoticeStateAsync(new PuzzleNoticeState(personal.PuzzleId, 1, WithdrawalAction.Revoke, Rev), Ct);
            await store.DeletePackageAndProgressAsync(personal.PuzzleId, Ct);
            Assert.NotNull(lib.Find(personal.PuzzleId));
            Assert.False(lib.Official.IsRevoked(personal.PuzzleId));
        }
    }

    [Fact]
    public async Task HasSpaceForHonorsDownloadQuota()
    {
        var (lib, store, settings) = await OpenAsync();
        using (lib)
        {
            settings.Update(s => s with { DownloadQuotaBytes = 100 * AppSettings.Megabyte });
            Assert.True(await store.HasSpaceForAsync(1024, Ct));
            Assert.False(await store.HasSpaceForAsync(101 * AppSettings.Megabyte, Ct));
        }
    }
}