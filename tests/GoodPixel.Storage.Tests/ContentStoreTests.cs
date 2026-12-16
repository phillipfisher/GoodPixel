using GoodPixel.Content.Protocol;
using GoodPixel.Content.Sync;
using GoodPixel.Content.Transactions;
using GoodPixel.Core;
using GoodPixel.Storage.Content;
using GoodPixel.Storage.Library;
using GoodPixel.Storage.Settings;

namespace GoodPixel.Storage.Tests;

public sealed class ContentStoreTests : IDisposable
{
    private const string ArjsPuzzleTx = "yyf5yYSLzCXylNztKZBxRhV3h6L86kWhXFU9l2vZjH4";
    private readonly TempRoot _root = new();
    private readonly ManualClock _clock = new();

    public void Dispose() => _root.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] ContentFixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "content", name));

    private static string ArjsOwner => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "content", "arjs-owner.txt")).Trim();

    private async Task<(LibraryService Lib, LibraryContentStore Store, SettingsStore Settings)> OpenAsync()
    {
        _root.Paths.EnsureCreated();
        var lib = new LibraryService(_root.Paths, new FixtureBundle("easy"), _clock);
        await lib.InitializeAsync(Ct);
        var settings = new SettingsStore(_root.Paths);
        return (lib, new LibraryContentStore(lib, settings), settings);
    }

    private static VerifiedPackage Verified(string name, string tx) =>
        new(Fixtures.Package(name), tx, "owner", 100, ContentFixture("arjs-puzzle.tx.json"));

    [Fact]
    public async Task SavedOfficialPackageIsDiscoverableAndReportsProvenance()
    {
        var (lib, store, _) = await OpenAsync();
        using (lib)
        {
            await store.SaveOfficialPackageAsync(Verified("beginner", ArjsPuzzleTx), Ct);
            Assert.Contains(lib.DiscoverItems(), i => i.PuzzleId == Fixtures.Beginner);
            var info = await store.GetLocalPuzzleAsync(Fixtures.Beginner, Ct);
            Assert.NotNull(info);
            Assert.Equal(LocalPuzzleSource.Official, info.Source);
            Assert.True(info.HasPackage);
            Assert.Equal(ArjsPuzzleTx, info.TransactionId);
            Assert.Equal(Fixtures.Package("beginner").Sha256, info.Sha256);
            Assert.True(File.Exists(_root.Paths.ProvenanceFile(ArjsPuzzleTx)));
            Assert.Equal(LocalPuzzleSource.Bundled, (await store.GetLocalPuzzleAsync(Fixtures.Easy, Ct))!.Source);
            Assert.Null(await store.GetLocalPuzzleAsync(Fixtures.Medium, Ct));
        }
    }

    [Fact]
    public async Task NoticeStateHandledTransactionsAndChecksSurviveRestart()
    {
        var attempted = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var (lib, store, _) = await OpenAsync();
        using (lib)
        {
            await store.SaveOfficialPackageAsync(Verified("beginner", ArjsPuzzleTx), Ct);
            await store.MarkTransactionHandledAsync(ArjsPuzzleTx, Ct);
            var notice = new ContentNotice("1.0", Fixtures.Beginner, NoticeAction.Retire, 4, null, null);
            await store.SaveNoticeStateAsync(new PuzzleNoticeState(Fixtures.Beginner, 4, NoticeAction.Retire, "noticeTx1", 77), new VerifiedNotice(notice, "noticeTx1", 77, "{}"u8.ToArray(), "{}"u8.ToArray()), Ct);
            await store.RecordCheckAsync(attempted, completedSuccessfully: true, Ct);
            await store.RecordCheckAsync(attempted.AddHours(1), completedSuccessfully: false, Ct);
        }

        (lib, store, _) = await OpenAsync();
        using (lib)
        {
            Assert.True(await store.IsTransactionHandledAsync(ArjsPuzzleTx, Ct));
            Assert.False(await store.IsTransactionHandledAsync("other", Ct));
            var state = Assert.Single(await store.GetNoticeStatesAsync(Ct)).Value;
            Assert.Equal(new PuzzleNoticeState(Fixtures.Beginner, 4, NoticeAction.Retire, "noticeTx1", 77), state);
            Assert.DoesNotContain(lib.DiscoverItems(), i => i.PuzzleId == Fixtures.Beginner);
            Assert.Equal(attempted, lib.Official.LastSuccessfulCheck);
            Assert.Equal(attempted.AddHours(1), lib.Official.LastCheckAttempt);
        }
    }

    [Fact]
    public async Task RevokeDeletesPackageAndProgressButNeverPersonal()
    {
        var (lib, store, _) = await OpenAsync();
        using (lib)
        {
            var pkg = Fixtures.Package("beginner");
            await store.SaveOfficialPackageAsync(Verified("beginner", ArjsPuzzleTx), Ct);
            await lib.SaveProgressAsync(pkg, Fixtures.State(pkg, _clock.UtcNow), Fixtures.Painted(pkg.Image, 3), 3, Ct);
            await store.DeletePackageAndProgressAsync(Fixtures.Beginner, Ct);
            Assert.Null(lib.Find(Fixtures.Beginner));
            Assert.Empty(lib.ArtworkItems());
            Assert.True(lib.Official.IsRevoked(Fixtures.Beginner));

            var personal = Fixtures.Package("medium");
            await lib.AddPersonalAsync(personal, Ct);
            var notice = new ContentNotice("1.0", personal.PuzzleId, NoticeAction.Revoke, 1, null, null);
            await store.SaveNoticeStateAsync(new PuzzleNoticeState(personal.PuzzleId, 1, NoticeAction.Revoke, "n2", 5), new VerifiedNotice(notice, "n2", 5, "{}"u8.ToArray(), "{}"u8.ToArray()), Ct);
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

    [Fact]
    public void ProvenanceVerifierAcceptsOnlyWhitelistedSignedMatchingPackage()
    {
        var tx = ContentFixture("arjs-puzzle.tx.json");
        var beginner = Fixtures.Package("beginner");
        var verifier = new ArweaveProvenanceVerifier([ArjsOwner]);

        Assert.True(verifier.Verify(beginner, ArjsPuzzleTx, tx));
        Assert.False(verifier.Verify(beginner, "wrongTxId", tx));
        Assert.False(verifier.Verify(Fixtures.Package("easy"), ArjsPuzzleTx, tx));
        Assert.False(verifier.Verify(Fixtures.Variant("beginner"), ArjsPuzzleTx, tx));
        Assert.False(new ArweaveProvenanceVerifier([ArweaveTransaction.DeriveAddress(new byte[512])]).Verify(beginner, ArjsPuzzleTx, tx));
        Assert.False(new ArweaveProvenanceVerifier([]).Verify(beginner, ArjsPuzzleTx, tx));

        var tampered = (byte[])tx.Clone();
        var i = Array.IndexOf(tampered, (byte)'1');
        tampered[i] = (byte)'2';
        Assert.False(verifier.Verify(beginner, ArjsPuzzleTx, tampered));
        Assert.False(verifier.Verify(beginner, ArjsPuzzleTx, [1, 2, 3]));
    }
}
