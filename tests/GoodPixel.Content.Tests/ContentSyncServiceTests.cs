using System.Net;
using System.Text;
using GoodPixel.Content.Sync;
using GoodPixel.Formats.Content;

namespace GoodPixel.Content.Tests;

public sealed class ContentSyncServiceTests : IDisposable
{
    private readonly FakeGitHub _github = new();
    private readonly FakeStore _store = new();
    private readonly FakePolicy _policy = new();

    public void Dispose() => _github.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Guid Id(string name) => Fixtures.Package(name).PuzzleId;

    private ContentSyncService Service(ContentRepositoryConfig? config = null)
    {
        var http = new HttpClient(_github);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("GoodPixel.Tests/1.0");
        return new ContentSyncService(config ?? FakeGitHub.Config, _store, _policy, http);
    }

    private Task<SyncReport> SyncAsync(SyncTrigger trigger = SyncTrigger.Automatic) => Service().SyncAsync(trigger, Ct);

    [Fact]
    public async Task DownloadsValidatesAndStoresEveryPuzzleThenUsesFastPath()
    {
        _github.Add("beginner");
        _github.Add("easy", "ocean");
        _github.Withdraw();
        _github.Files["README.md"] = "# hi"u8.ToArray();

        var report = await SyncAsync();

        Assert.Equal(SyncStatus.Completed, report.Status);
        Assert.Equal(2, report.Downloaded);
        Assert.Equal(2, report.NewPuzzles);
        Assert.Empty(report.Failures);
        var saved = _store.Saved[Id("easy")];
        Assert.Equal(Fixtures.PathFor("easy", "ocean"), saved.SourcePath);
        Assert.Equal(_github.Head, saved.Revision);
        Assert.Equal(GitBlob.Sha1(Fixtures.Bytes("easy")), saved.BlobSha);
        Assert.Equal(_github.Head, _store.Revision);
        Assert.Equal(2, _store.Known.Count);
        Assert.True(_store.Checks.Single().Ok);
        Assert.DoesNotContain(_github.Requests, u => u.AbsolutePath.EndsWith("README.md", StringComparison.Ordinal));

        _github.Requests.Clear();
        var again = await SyncAsync();
        Assert.Equal(SyncStatus.Completed, again.Status);
        Assert.Equal(0, again.Downloaded);
        Assert.Single(_github.Requests);
        Assert.True(_store.Checks[^1].Ok);
    }

    [Fact]
    public async Task NewCommitOnlyDownloadsNewFiles()
    {
        _github.Add("beginner");
        await SyncAsync();
        _github.Add("medium");
        _github.Requests.Clear();

        var report = await SyncAsync();

        Assert.Equal(1, report.Downloaded);
        Assert.Equal(1, _github.RawRequests);
        Assert.Equal(2, _store.Saved.Count);
    }

    [Fact]
    public async Task MissingWithdrawnFileIsTreatedAsEmpty()
    {
        _github.Add("beginner");
        var report = await SyncAsync();
        Assert.Equal(SyncStatus.Completed, report.Status);
        Assert.Equal(1, report.Downloaded);
    }

    [Fact]
    public async Task InvalidWithdrawnFileAbortsBeforeAnyChange()
    {
        _github.Add("beginner");
        _github.Files[WithdrawalDocument.FileName] = "{\"version\":\"1.0\",\"entries\":[{\"sequence\":2,\"puzzleId\":\"x\"}]}"u8.ToArray();

        var report = await SyncAsync();

        Assert.Equal(SyncStatus.CompletedWithErrors, report.Status);
        Assert.Equal(ContentFailureReason.InvalidWithdrawalList, Assert.Single(report.Failures).Reason);
        Assert.Empty(_store.Saved);
        Assert.Null(_store.Revision);
        Assert.False(_store.Checks.Single().Ok);
    }

    [Fact]
    public async Task WithdrawnPuzzlesAreNeverDownloaded()
    {
        _github.Add("beginner");
        _github.Add("easy");
        _github.Withdraw((1, Id("beginner"), "retire"), (2, Id("easy"), "revoke"));

        var report = await SyncAsync();

        Assert.Equal(0, report.Downloaded);
        Assert.Equal(2, report.SkippedWithdrawn);
        Assert.Equal(1, report.Retired);
        Assert.Equal(1, report.Revoked);
        Assert.Equal(1, _github.RawRequests); // withdrawn.json only
        Assert.Equal(SyncStatus.Completed, report.Status);
    }

    [Fact]
    public async Task RevokeDeletesLocalCopyAndReinstateDownloadsAgain()
    {
        _github.Add("beginner");
        await SyncAsync();
        Assert.True(_store.Saved.ContainsKey(Id("beginner")));

        _github.Withdraw((1, Id("beginner"), "revoke"));
        var revoked = await SyncAsync();
        Assert.Equal(1, revoked.Revoked);
        Assert.Contains(Id("beginner"), _store.Deleted);
        Assert.False(_store.Saved.ContainsKey(Id("beginner")));
        Assert.Equal(PuzzleAvailability.Revoked, _store.States[Id("beginner")].Availability);

        _github.Withdraw((1, Id("beginner"), "revoke"), (2, Id("beginner"), "reinstate"));
        var reinstated = await SyncAsync();
        Assert.Equal(1, reinstated.Reinstated);
        Assert.Equal(1, reinstated.Downloaded);
        Assert.True(_store.Saved.ContainsKey(Id("beginner")));
    }

    [Fact]
    public async Task RetireKeepsLocalCopyAndStaleStateNeverRegresses()
    {
        _github.Add("beginner");
        await SyncAsync();
        _store.States[Id("beginner")] = new PuzzleNoticeState(Id("beginner"), 5, WithdrawalAction.Retire, "old");

        // History rewritten to a lower sequence: ignored.
        _github.Withdraw((3, Id("beginner"), "reinstate"));
        var report = await SyncAsync();

        Assert.Equal(1, report.NoticesIgnored);
        Assert.Equal(0, report.Reinstated);
        Assert.Equal(5, _store.States[Id("beginner")].Sequence);
        Assert.Empty(_store.Deleted);
        Assert.True(_store.Saved.ContainsKey(Id("beginner")));
    }

    [Fact]
    public async Task DeletingAFileFromTheRepositoryIsNotAWithdrawal()
    {
        _github.Add("beginner");
        await SyncAsync();
        _github.Files.Clear();
        _github.Withdraw();

        var report = await SyncAsync();

        Assert.Equal(SyncStatus.Completed, report.Status);
        Assert.Empty(_store.Deleted);
        Assert.True(_store.Saved.ContainsKey(Id("beginner")));
        Assert.Equal(0, report.Revoked + report.Retired);
    }

    [Fact]
    public async Task PersonalPuzzleIsNeverRevoked()
    {
        _store.Locals[Id("beginner")] = new LocalPuzzleInfo(Id("beginner"), LocalPuzzleSource.Personal, true, true, "x", null);
        _github.Withdraw((1, Id("beginner"), "revoke"));

        var report = await SyncAsync();

        Assert.Equal(0, report.Revoked);
        Assert.Empty(_store.Deleted);
    }

    [Fact]
    public async Task CorruptedTransferIsRejectedAndRetriedLater()
    {
        _github.Add("beginner");
        var path = Fixtures.PathFor("beginner");
        var bad = (byte[])Fixtures.Bytes("beginner").Clone();
        bad[^5] ^= 0xFF;
        _github.RawOverrides[path] = bad;

        var report = await SyncAsync();

        Assert.Equal(SyncStatus.CompletedWithErrors, report.Status);
        Assert.Equal(ContentFailureReason.BlobHashMismatch, Assert.Single(report.Failures).Reason);
        Assert.Empty(_store.Saved);
        Assert.Empty(_store.Handled);
        Assert.Null(_store.Revision);

        _github.RawOverrides.Clear();
        Assert.Equal(1, (await SyncAsync()).Downloaded);
    }

    [Fact]
    public async Task InvalidPackageIsRejectedOnce()
    {
        var path = $"puzzles/animals/broken--{Guid.NewGuid():D}.goodpixel";
        _github.Files[path] = Encoding.UTF8.GetBytes("not a zip");

        var report = await SyncAsync();

        Assert.Equal(ContentFailureReason.InvalidPackage, Assert.Single(report.Failures).Reason);
        Assert.Single(_store.Handled);
        _github.Add("beginner");
        _github.Requests.Clear();
        await SyncAsync();
        Assert.Equal(1, _github.RawRequests);
    }

    [Fact]
    public async Task FileNameUuidMustMatchPuzzleId()
    {
        _github.Files[$"puzzles/animals/beginner--{Guid.NewGuid():D}.goodpixel"] = Fixtures.Bytes("beginner");

        var report = await SyncAsync();

        Assert.Equal(ContentFailureReason.PathMismatch, Assert.Single(report.Failures).Reason);
        Assert.Empty(_store.Saved);
    }

    [Theory]
    [InlineData("beginner.goodpixel")]
    [InlineData("puzzles/beginner--{0}.goodpixel")]
    [InlineData("puzzles/Animals/beginner--{0}.goodpixel")]
    [InlineData("puzzles/animals/beginner--{0}.goodpixel.zip")]
    [InlineData("puzzles/animals/sub/beginner--{0}.goodpixel")]
    [InlineData("puzzles/animals/beginner-{0}.goodpixel")]
    [InlineData("puzzles/../animals/beginner--{0}.goodpixel")]
    [InlineData("puzzles/animals/beginner--{0}.GOODPIXEL")]
    public async Task FilesOutsideTheCanonicalLayoutAreIgnored(string pattern)
    {
        _github.Files[string.Format(System.Globalization.CultureInfo.InvariantCulture, pattern, Id("beginner").ToString("D"))] = Fixtures.Bytes("beginner");

        var report = await SyncAsync();

        Assert.Equal(SyncStatus.Completed, report.Status);
        Assert.Equal(0, report.NewPuzzles);
        Assert.Equal(0, _github.RawRequests);
    }

    [Fact]
    public async Task SamePuzzleIdWithDifferentBytesNeverReplacesLocalCopy()
    {
        _store.Locals[Id("beginner")] = new LocalPuzzleInfo(Id("beginner"), LocalPuzzleSource.Official, true, true, new string('0', 64), "x");
        _github.Add("beginner");

        var report = await SyncAsync();

        Assert.Equal(ContentFailureReason.PuzzleIdCollision, Assert.Single(report.Failures).Reason);
        Assert.Empty(_store.Saved);
        Assert.Single(_store.Handled);
    }

    [Fact]
    public async Task IdenticalLocalCopyCountsAsAlreadyPresent()
    {
        _store.Locals[Id("beginner")] = new LocalPuzzleInfo(Id("beginner"), LocalPuzzleSource.Official, true, false, Fixtures.Package("beginner").Sha256, null);
        _github.Add("beginner");

        var report = await SyncAsync();

        Assert.Equal(1, report.AlreadyPresent);
        Assert.Equal(SyncStatus.Completed, report.Status);
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task OversizedFilesAreSkippedWithoutDownloading()
    {
        _github.Add("beginner");
        _github.ReportedSizes[Fixtures.PathFor("beginner")] = FakeGitHub.Config.Limits.MaxPackageBytes + 1;

        var report = await SyncAsync();

        Assert.Equal(ContentFailureReason.TooLarge, Assert.Single(report.Failures).Reason);
        Assert.Equal(0, _github.RawRequests);
    }

    [Fact]
    public async Task TruncatedListingIsIncomplete()
    {
        _github.Add("beginner");
        _github.Truncated = true;

        var report = await SyncAsync();

        Assert.Equal(SyncStatus.CompletedWithErrors, report.Status);
        Assert.Contains(report.Failures, f => f.Reason == ContentFailureReason.TruncatedListing);
        Assert.Equal(1, report.Downloaded);
        Assert.Null(_store.Revision);
        Assert.False(_store.Checks.Single().Ok);
    }

    [Theory]
    [InlineData("commit", HttpStatusCode.Forbidden, ContentFailureReason.RateLimited)]
    [InlineData("commit", HttpStatusCode.TooManyRequests, ContentFailureReason.RateLimited)]
    [InlineData("commit", HttpStatusCode.InternalServerError, ContentFailureReason.NetworkError)]
    [InlineData("tree", HttpStatusCode.Forbidden, ContentFailureReason.RateLimited)]
    [InlineData("withdrawn", HttpStatusCode.BadGateway, ContentFailureReason.NetworkError)]
    public async Task UnreachableSourceReportsWithoutChanges(string what, HttpStatusCode status, ContentFailureReason reason)
    {
        _github.Add("beginner");
        _github.Withdraw();
        _github.Status[what] = status;

        var report = await SyncAsync();

        Assert.Equal(SyncStatus.SourceUnavailable, report.Status);
        Assert.Equal(reason, Assert.Single(report.Failures).Reason);
        Assert.Empty(_store.Saved);
        Assert.False(_store.Checks.Single().Ok);
    }

    [Fact]
    public async Task ResponsesRedirectedOffHostAreRejected()
    {
        _github.Add("beginner");
        _github.RedirectedOffHost.Add(Fixtures.PathFor("beginner"));

        var report = await SyncAsync();

        Assert.Equal(SyncStatus.CompletedWithErrors, report.Status);
        Assert.Empty(_store.Saved);

        _github.RedirectedOffHost.Add("commit");
        Assert.Equal(SyncStatus.SourceUnavailable, (await SyncAsync()).Status);
    }

    [Fact]
    public async Task FailedPackageDownloadIsRetriedOnNextCheck()
    {
        _github.Add("beginner");
        _github.Status[Fixtures.PathFor("beginner")] = HttpStatusCode.ServiceUnavailable;

        var report = await SyncAsync();
        Assert.Equal(SyncStatus.CompletedWithErrors, report.Status);
        Assert.False(_store.Checks.Single().Ok);

        _github.Status.Clear();
        Assert.Equal(1, (await SyncAsync()).Downloaded);
    }

    [Fact]
    public async Task ManualCheckOnCellularIsMetadataOnly()
    {
        _policy.IsCellular = true;
        _github.Add("beginner");

        var report = await SyncAsync(SyncTrigger.Manual);

        Assert.True(report.MetadataOnly);
        Assert.Equal(1, report.NewPuzzles);
        Assert.Equal(1, report.DeferredForWifi);
        Assert.Equal(0, _github.RawRequests);
        Assert.Single(_store.Known);
        Assert.Null(_store.Revision);

        _policy.IsCellular = false;
        Assert.Equal(1, (await SyncAsync()).Downloaded);
    }

    [Fact]
    public async Task QuotaDefersDownloads()
    {
        _store.SpaceLeft = 10;
        _github.Add("beginner");

        var report = await SyncAsync();

        Assert.Equal(1, report.DeferredForQuota);
        Assert.Empty(_store.Saved);
        Assert.Null(_store.Revision);
    }

    [Fact]
    public async Task GatesMakeNoRequests()
    {
        _policy.IsOnline = false;
        Assert.Equal(SyncStatus.Offline, (await SyncAsync()).Status);

        _policy.IsOnline = true;
        _policy.AutomaticDownloadsEnabled = false;
        Assert.Equal(SyncStatus.AutomaticChecksDisabled, (await SyncAsync()).Status);

        _policy.AutomaticDownloadsEnabled = true;
        _policy.IsCellular = true;
        Assert.Equal(SyncStatus.WifiRequired, (await SyncAsync()).Status);

        _policy.IsCellular = false;
        var disabled = await Service(FakeGitHub.Config with { Enabled = false }).SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(SyncStatus.NotConfigured, disabled.Status);

        Assert.Empty(_github.Requests);
        Assert.Empty(_store.Checks);
    }

    [Fact]
    public void GitBlobMatchesGit()
    {
        // `printf 'hello\n' | git hash-object --stdin`
        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", GitBlob.Sha1("hello\n"u8));
        Assert.Equal("e69de29bb2d1d6434b8b29ae775ad8c2e48c5391", GitBlob.Sha1([]));
        Assert.True(GitBlob.IsObjectId("ce013625030ba8dba906f756967f9e9ca394464a"));
        Assert.False(GitBlob.IsObjectId("CE013625030ba8dba906f756967f9e9ca394464a"));
        Assert.False(GitBlob.IsObjectId("ce01"));
    }
}
