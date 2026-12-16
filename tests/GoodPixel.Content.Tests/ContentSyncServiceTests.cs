using System.Net;
using GoodPixel.Content.Protocol;
using GoodPixel.Content.Sync;

namespace GoodPixel.Content.Tests;

public sealed class ContentSyncServiceTests : IDisposable
{
    private static readonly Uri Gw1 = new("https://gw1.test/");
    private static readonly Uri Gw2 = new("https://gw2.test/");

    private readonly FakeGateway _gateway = new();
    private readonly FakeStore _store = new();
    private readonly FakePolicy _policy = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ContentSyncService Service(PublisherConfig? config = null) =>
        new(config ?? new PublisherConfig(TestWallet.Primary.Address, [Gw1, Gw2]), _store, _policy, new HttpClient(_gateway));

    private static BuiltTx Puzzle(string file, Guid id, TestWallet? wallet = null, bool shaTag = false)
    {
        var bytes = Fixtures.Bytes(file);
        return TxBuilder.Build(bytes, TxBuilder.PuzzleTags(id, shaTag ? ContentVerifier.Sha256Hex(bytes) : null), wallet);
    }

    public void Dispose() => _gateway.Dispose();

    [Fact]
    public async Task NotConfiguredMakesNoRequests()
    {
        var report = await Service(PublisherConfig.Disabled).SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(SyncStatus.NotConfigured, report.Status);
        Assert.Empty(_gateway.Requests);
        Assert.Empty(_store.Checks);
        Assert.False(Service(OfficialPublisher.Config).IsConfigured);
    }

    [Theory]
    [InlineData(false, false, true, SyncTrigger.Manual, SyncStatus.Offline)]
    [InlineData(true, false, false, SyncTrigger.Automatic, SyncStatus.AutomaticChecksDisabled)]
    [InlineData(true, true, true, SyncTrigger.Automatic, SyncStatus.WifiRequired)]
    public async Task PolicyGatesMakeNoRequests(bool online, bool cellular, bool autoEnabled, SyncTrigger trigger, SyncStatus expected)
    {
        _policy.IsOnline = online;
        _policy.IsCellular = cellular;
        _policy.AutomaticDownloadsEnabled = autoEnabled;
        var report = await Service().SyncAsync(trigger, Ct);
        Assert.Equal(expected, report.Status);
        Assert.Empty(_gateway.Requests);
    }

    [Fact]
    public async Task DownloadsVerifiedPuzzlesAndIsIdempotent()
    {
        _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        _gateway.Publish(Puzzle("easy.goodpixel", Fixtures.EasyId, shaTag: true));
        var service = Service();

        var report = await service.SyncAsync(SyncTrigger.Automatic, Ct);
        Assert.Equal(SyncStatus.Completed, report.Status);
        Assert.Equal(2, report.Downloaded);
        Assert.Equal(2, report.NewPuzzles);
        Assert.Empty(report.Failures);
        Assert.Equal(new HashSet<Guid> { Fixtures.BeginnerId, Fixtures.EasyId }, _store.Saved.Select(s => s.Package.PuzzleId).ToHashSet());
        Assert.All(_store.Saved, s => Assert.Equal(900, s.BlockHeight));
        Assert.Equal((_store.Checks[0].Item1, true), _store.Checks[0]);

        _gateway.Requests.Clear();
        var again = await service.SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(SyncStatus.Completed, again.Status);
        Assert.Equal(0, again.Downloaded);
        Assert.Equal(2, _store.Saved.Count);
        Assert.All(_gateway.Requests, r => Assert.EndsWith("/graphql", r, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ManualCheckDownloadsEvenWhenAutomaticDisabled()
    {
        _policy.AutomaticDownloadsEnabled = false;
        _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        Assert.Equal(1, (await Service().SyncAsync(SyncTrigger.Manual, Ct)).Downloaded);
    }

    [Fact]
    public async Task WrongOwnerIsRejectedEvenIfGatewayReturnsIt()
    {
        var built = _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId, TestWallet.Other)).Built;
        var lyingGateway = new HttpClient(new OwnerSpoofingHandler(_gateway, TestWallet.Primary.Address));
        var report = await new ContentSyncService(new PublisherConfig(TestWallet.Primary.Address, [Gw1, Gw2]), _store, _policy, lyingGateway)
            .SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Empty(_store.Saved);
        Assert.Contains(report.Failures, f => f.TransactionId == built.Tx.Id && f.Reason == ContentFailureReason.OwnerNotWhitelisted);
        Assert.DoesNotContain(built.Tx.Id, _store.Handled);
    }

    [Fact]
    public async Task TamperedDataIsRejectedAndRetriedOnNextGateway()
    {
        var good = _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        var tampered = (byte[])good.Built.Data.Clone();
        tampered[100] ^= 0xFF;
        _gateway.Override = (host, path) => host == "gw1.test" && path.StartsWith("/raw/", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(tampered) }
            : null;
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(1, report.Downloaded);
        Assert.Equal(good.Built.Data, _store.Saved[0].Package.Bytes.ToArray());
        Assert.Contains("gw2.test/raw/" + good.Built.Tx.Id, _gateway.Requests);
    }

    [Fact]
    public async Task TamperedDataOnAllGatewaysFailsWithoutMarkingHandled()
    {
        var good = _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        var tampered = (byte[])good.Built.Data.Clone();
        tampered[^5] ^= 1;
        _gateway.Override = (_, path) => path.StartsWith("/raw/", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(tampered) }
            : null;
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(SyncStatus.CompletedWithErrors, report.Status);
        Assert.Empty(_store.Saved);
        Assert.Contains(report.Failures, f => f.Reason == ContentFailureReason.DataRootMismatch);
        Assert.DoesNotContain(good.Built.Tx.Id, _store.Handled);
    }

    [Fact]
    public async Task OversizedDataResponseIsRejected()
    {
        var good = _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        _gateway.Override = (_, path) => path.StartsWith("/raw/", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([.. good.Built.Data, 0]) }
            : null;
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Empty(_store.Saved);
        Assert.Contains(report.Failures, f => f.Reason == ContentFailureReason.DataSizeMismatch);
    }

    [Fact]
    public async Task SignedSizeAboveLimitIsRejectedWithoutDownload()
    {
        var huge = TxBuilder.Build([1, 2, 3], TxBuilder.PuzzleTags(Fixtures.BeginnerId), signedDataRoot: new byte[32], signedSize: 64L * 1024 * 1024);
        _gateway.Publish(huge);
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Contains(report.Failures, f => f.Reason == ContentFailureReason.TooLarge);
        Assert.DoesNotContain(_gateway.Requests, r => r.Contains("/raw/", StringComparison.Ordinal));
        Assert.Contains(huge.Tx.Id, _store.Handled);
    }

    [Fact]
    public async Task OversizedGraphQlResponseIsRejected()
    {
        _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        var config = new PublisherConfig(TestWallet.Primary.Address, [Gw1, Gw2]) { MaxGraphQlResponseBytes = 100 };
        var report = await Service(config).SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(SyncStatus.GatewaysUnavailable, report.Status);
        Assert.Empty(_store.Saved);
        Assert.Equal((_store.Checks[0].Item1, false), _store.Checks[0]);
    }

    [Fact]
    public async Task FallsBackToSecondGatewayAfter500()
    {
        _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        _gateway.FailingHosts.Add("gw1.test");
        var config = new PublisherConfig(TestWallet.Primary.Address, [Gw1, Gw2]) { MinimumGatewayAgreement = 1 };
        var report = await Service(config).SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(1, report.Downloaded);
        Assert.Contains("gw1.test/graphql", _gateway.Requests);
    }

    [Fact]
    public async Task SingleResponsiveGatewayCannotConfirmWhenTwoAreRequired()
    {
        _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        _gateway.Override = (host, path) => host == "gw1.test" && path.EndsWith("/status", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
            : null;
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Empty(_store.Saved);
        Assert.Contains(report.Failures, f => f.Reason == ContentFailureReason.ConfirmationUnavailable);
    }

    [Fact]
    public async Task GatewaysDisagreeingOnBlockCannotConfirm()
    {
        var p = _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        _gateway.Override = (host, path) => host == "gw2.test" && path.EndsWith("/status", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{{\"block_height\":901,\"block_indep_hash\":\"{Base64Url.Encode(new byte[48])}\"}}") }
            : null;
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Empty(_store.Saved);
        Assert.Contains(report.Failures, f => f.TransactionId == p.Built.Tx.Id && f.Reason == ContentFailureReason.ConfirmationUnavailable);
    }

    [Theory]
    [InlineData(995L)]
    [InlineData(null)]
    public async Task InsufficientConfirmationsAreDeferred(long? height)
    {
        var p = _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId), height);
        var service = Service();
        var report = await service.SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(SyncStatus.Completed, report.Status);
        Assert.Equal(1, report.PendingConfirmation);
        Assert.Empty(_store.Saved);
        Assert.DoesNotContain(p.Built.Tx.Id, _store.Handled);

        p.Height = 991; // exactly 10 confirmations at tip 1000
        Assert.Equal(1, (await service.SyncAsync(SyncTrigger.Manual, Ct)).Downloaded);
    }

    [Fact]
    public async Task CellularManualCheckIsMetadataOnly()
    {
        _policy.IsCellular = true;
        var puzzle = _gateway.Publish(Puzzle("easy.goodpixel", Fixtures.EasyId));
        _store.Locals[Fixtures.BeginnerId] = new(Fixtures.BeginnerId, LocalPuzzleSource.Official, true, true, "x", "t");
        _gateway.Publish(TxBuilder.Notice(Fixtures.BeginnerId, "revoke", 1));

        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.True(report.MetadataOnly);
        Assert.Equal(1, report.NewPuzzles);
        Assert.Equal(1, report.DeferredForWifi);
        Assert.Equal(1, report.Revoked);
        Assert.Equal([Fixtures.BeginnerId], _store.Deleted);
        Assert.DoesNotContain(_gateway.Requests, r => r.EndsWith("/raw/" + puzzle.Built.Tx.Id, StringComparison.Ordinal));
        Assert.DoesNotContain(puzzle.Built.Tx.Id, _store.Handled);

        _policy.IsCellular = false;
        Assert.Equal(1, (await Service().SyncAsync(SyncTrigger.Manual, Ct)).Downloaded);
    }

    [Fact]
    public async Task CellularAllowedDownloads()
    {
        _policy.IsCellular = true;
        _policy.CellularDownloadsAllowed = true;
        _gateway.Publish(Puzzle("easy.goodpixel", Fixtures.EasyId));
        Assert.Equal(1, (await Service().SyncAsync(SyncTrigger.Automatic, Ct)).Downloaded);
    }

    [Fact]
    public async Task QuotaShortfallDefersDownload()
    {
        _store.SpaceRemaining = 10;
        _gateway.Publish(Puzzle("easy.goodpixel", Fixtures.EasyId));
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(1, report.DeferredForQuota);
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task RevokeDeletesPackageAndProgressAndBlocksRedownload()
    {
        _store.Locals[Fixtures.BeginnerId] = new(Fixtures.BeginnerId, LocalPuzzleSource.Official, true, true, "x", "t");
        _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        _gateway.Publish(TxBuilder.Notice(Fixtures.BeginnerId, "revoke", 1));
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(1, report.Revoked);
        Assert.Equal(1, report.SkippedWithdrawn);
        Assert.Equal([Fixtures.BeginnerId], _store.Deleted);
        Assert.Empty(_store.Saved);
        Assert.Equal(NoticeAction.Revoke, _store.States[Fixtures.BeginnerId].Action);
    }

    [Fact]
    public async Task RetireKeepsPackageAndReinstateAllowsDownload()
    {
        _store.Locals[Fixtures.BeginnerId] = new(Fixtures.BeginnerId, LocalPuzzleSource.Official, true, true, "x", "t");
        _gateway.Publish(TxBuilder.Notice(Fixtures.BeginnerId, "retire", 1));
        _gateway.Publish(Puzzle("easy.goodpixel", Fixtures.EasyId));
        _gateway.Publish(TxBuilder.Notice(Fixtures.EasyId, "retire", 4));
        var service = Service();

        var report = await service.SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(2, report.Retired);
        Assert.Empty(_store.Deleted);
        Assert.Empty(_store.Saved);
        Assert.Equal(1, report.SkippedWithdrawn);

        _gateway.Publish(TxBuilder.Notice(Fixtures.EasyId, "reinstate", 5));
        var second = await service.SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(1, second.Reinstated);
        Assert.Equal(1, second.Downloaded);
        Assert.Equal(Fixtures.EasyId, _store.Saved[0].Package.PuzzleId);
    }

    [Fact]
    public async Task StaleDuplicateAndGappedSequences()
    {
        _store.Locals[Fixtures.BeginnerId] = new(Fixtures.BeginnerId, LocalPuzzleSource.Official, true, false, "x", "t");
        var service = Service();
        _gateway.Publish(TxBuilder.Notice(Fixtures.BeginnerId, "retire", 5));
        Assert.Equal(1, (await service.SyncAsync(SyncTrigger.Manual, Ct)).Retired);

        _gateway.Publish(TxBuilder.Notice(Fixtures.BeginnerId, "reinstate", 3));
        _gateway.Publish(TxBuilder.Notice(Fixtures.BeginnerId, "retire", 5));
        var second = await service.SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(2, second.NoticesIgnored);
        Assert.Equal(0, second.NoticesApplied);
        Assert.Equal(5, _store.States[Fixtures.BeginnerId].Sequence);

        _gateway.Publish(TxBuilder.Notice(Fixtures.BeginnerId, "reinstate", 40));
        var third = await service.SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(1, third.Reinstated);
        Assert.Equal(40, _store.States[Fixtures.BeginnerId].Sequence);
    }

    [Fact]
    public async Task EqualSequenceConflictRevokeWins()
    {
        _store.Locals[Fixtures.BeginnerId] = new(Fixtures.BeginnerId, LocalPuzzleSource.Official, true, true, "x", "t");
        _gateway.Publish(TxBuilder.Notice(Fixtures.BeginnerId, "reinstate", 2));
        _gateway.Publish(TxBuilder.Notice(Fixtures.BeginnerId, "revoke", 2));
        _gateway.Publish(TxBuilder.Notice(Fixtures.BeginnerId, "retire", 2));
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(1, report.Revoked);
        Assert.Equal(NoticeAction.Revoke, _store.States[Fixtures.BeginnerId].Action);
    }

    [Fact]
    public async Task PersonalPuzzleIsNeverTouched()
    {
        _store.Locals[Fixtures.BeginnerId] = new(Fixtures.BeginnerId, LocalPuzzleSource.Personal, true, true, "x", null);
        _gateway.Publish(TxBuilder.Notice(Fixtures.BeginnerId, "revoke", 1));
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(0, report.Revoked);
        Assert.Empty(_store.Deleted);
    }

    [Fact]
    public async Task SameUuidDifferentPackageIsCollision()
    {
        _store.Locals[Fixtures.BeginnerId] = new(Fixtures.BeginnerId, LocalPuzzleSource.Bundled, true, false, new string('0', 64), null);
        var signed = _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId, shaTag: true));
        var unsignedSha = _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(2, report.Failures.Count(f => f.Reason == ContentFailureReason.PuzzleIdCollision));
        Assert.Empty(_store.Saved);
        Assert.Contains(signed.Built.Tx.Id, _store.Handled);
        Assert.Contains(unsignedSha.Built.Tx.Id, _store.Handled);
        Assert.DoesNotContain(_gateway.Requests, r => r.EndsWith("/raw/" + signed.Built.Tx.Id, StringComparison.Ordinal));
    }

    [Fact]
    public async Task InvalidSignedPackageIsPermanentlyRejected()
    {
        var bad = TxBuilder.Build("not a zip"u8.ToArray(), TxBuilder.PuzzleTags(Fixtures.BeginnerId));
        _gateway.Publish(bad);
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Contains(report.Failures, f => f.Reason == ContentFailureReason.InvalidPackage);
        Assert.Contains(bad.Tx.Id, _store.Handled);
    }

    [Fact]
    public async Task PaginationWalksAllPagesAndPartialFailureUsesUnion()
    {
        _gateway.PageSize = 1;
        _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        _gateway.Publish(Puzzle("easy.goodpixel", Fixtures.EasyId));
        _gateway.Publish(Puzzle("medium.goodpixel", Fixtures.MediumId));
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(3, report.Downloaded);
        Assert.Equal(SyncStatus.Completed, report.Status);
    }

    [Fact]
    public async Task IncompleteDiscoveryReportsErrorsButKeepsPartialResults()
    {
        _gateway.PageSize = 1;
        _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        _gateway.Publish(Puzzle("easy.goodpixel", Fixtures.EasyId));
        var graphQlCalls = 0;
        _gateway.Override = (_, path) =>
            path == "/graphql" && Interlocked.Increment(ref graphQlCalls) % 2 == 0 ? new HttpResponseMessage(HttpStatusCode.BadGateway) : null;
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Equal(SyncStatus.CompletedWithErrors, report.Status);
        Assert.Equal(1, report.Downloaded);
        Assert.Equal((_store.Checks[0].Item1, false), _store.Checks[0]);
    }

    [Fact]
    public async Task MisleadingHintTagsCannotBypassVerification()
    {
        var notice = _gateway.Publish(TxBuilder.Notice(Fixtures.BeginnerId, "revoke", 1));
        notice.HintTags = TxBuilder.PuzzleTags(Fixtures.EasyId);
        _store.Locals[Fixtures.EasyId] = new(Fixtures.EasyId, LocalPuzzleSource.Official, true, true, "x", "t");
        var report = await Service().SyncAsync(SyncTrigger.Manual, Ct);
        Assert.Empty(_store.Deleted);
        Assert.Empty(_store.Saved);
        Assert.Contains(report.Failures, f => f.Reason == ContentFailureReason.InvalidTags);
    }

    [Fact]
    public async Task CancellationPropagates()
    {
        _gateway.Publish(Puzzle("beginner.goodpixel", Fixtures.BeginnerId));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().SyncAsync(SyncTrigger.Manual, cts.Token));
        Assert.Empty(_store.Saved);
    }

    /// <summary>Rewrites GraphQL requests so the gateway returns transactions for any owner (a lying gateway).</summary>
    private sealed class OwnerSpoofingHandler(FakeGateway inner, string claimedOwner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/graphql")
            {
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                var owners = inner.Published.Select(p => p.Built.Tx.OwnerAddress).Distinct();
                body = body.Replace(claimedOwner, string.Join("\",\"", owners), StringComparison.Ordinal);
                request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            }

            return await base.SendAsync(request, cancellationToken);
        }
    }
}
