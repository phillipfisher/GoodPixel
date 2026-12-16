using GoodPixel.Content.Network;
using GoodPixel.Content.Protocol;
using GoodPixel.Content.Transactions;
using GoodPixel.Formats.Json;

namespace GoodPixel.Content.Sync;

/// <summary>
/// Orchestrates an official content check: policy gate, GraphQL discovery (hints only), raw transaction fetch and
/// local envelope verification, confirmation check, payload download with data-root verification, notice
/// reconciliation and storage through <see cref="IContentStore"/>. Network failures never throw; they are reported.
/// Re-running is idempotent; cancellation propagates as <see cref="OperationCanceledException"/> and leaves the store consistent.
/// </summary>
public sealed class ContentSyncService
{
    private readonly PublisherConfig _config;
    private readonly IContentStore _store;
    private readonly INetworkPolicy _policy;
    private readonly ArweaveGatewayClient _gateway;
    private readonly ArweaveGraphQlClient _graphQl;
    private readonly TimeProvider _time;
    private readonly Dictionary<Uri, int> _gatewayFailures = [];
    private int _running;

    /// <summary>Creates the service. <paramref name="http"/> is used for all requests and is not disposed.</summary>
    public ContentSyncService(PublisherConfig config, IContentStore store, INetworkPolicy policy, HttpClient http, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(http);
        _config = config;
        _store = store;
        _policy = policy;
        _time = timeProvider ?? TimeProvider.System;
        _gateway = new ArweaveGatewayClient(http, config.RequestTimeout);
        _graphQl = new ArweaveGraphQlClient(http, config.RequestTimeout, config.MaxGraphQlResponseBytes, config.MaxDiscoveryPages);
    }

    /// <summary>True when remote content is configured.</summary>
    public bool IsConfigured => _config.IsConfigured;

    /// <summary>Runs one check.</summary>
    public async Task<SyncReport> SyncAsync(SyncTrigger trigger, CancellationToken cancellationToken = default)
    {
        if (!_config.IsConfigured)
        {
            return new SyncReport(SyncStatus.NotConfigured);
        }

        if (!_policy.IsOnline)
        {
            return new SyncReport(SyncStatus.Offline);
        }

        if (trigger == SyncTrigger.Automatic && !_policy.AutomaticDownloadsEnabled)
        {
            return new SyncReport(SyncStatus.AutomaticChecksDisabled);
        }

        var cellularBlocked = _policy.IsCellular && !_policy.CellularDownloadsAllowed;
        if (cellularBlocked && trigger == SyncTrigger.Automatic)
        {
            return new SyncReport(SyncStatus.WifiRequired);
        }

        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            return new SyncReport(SyncStatus.AlreadyRunning);
        }

        try
        {
            return await RunAsync(cellularBlocked, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private async Task<SyncReport> RunAsync(bool metadataOnly, CancellationToken ct)
    {
        var report = new SyncReport(SyncStatus.Completed) { MetadataOnly = metadataOnly };
        var attempted = _time.GetUtcNow();
        var owners = _config.WhitelistedOwners;
        var run = new RunContext();

        var discovery = await _graphQl.DiscoverAsync(OrderedGateways(), owners, ct).ConfigureAwait(false);
        if (!discovery.IsComplete && discovery.Hints.Count == 0)
        {
            await _store.RecordCheckAsync(attempted, false, ct).ConfigureAwait(false);
            report.Status = SyncStatus.GatewaysUnavailable;
            report.Fail(null, null, ContentFailureReason.NetworkError);
            return report;
        }

        var notices = new List<DiscoveryHint>();
        var puzzles = new List<DiscoveryHint>();
        foreach (var hint in discovery.Hints
                     .OrderBy(h => h.BlockHeight ?? long.MaxValue)
                     .ThenBy(h => h.TransactionId, StringComparer.Ordinal))
        {
            if (await _store.IsTransactionHandledAsync(hint.TransactionId, ct).ConfigureAwait(false))
            {
                continue;
            }

            var isPuzzle = ProtocolTagNames.TryParseKind(hint.Tag(ProtocolTagNames.Type), out var kind) && kind == ContentKind.Puzzle;
            (isPuzzle ? puzzles : notices).Add(hint);
        }

        var states = await ProcessNoticesAsync(notices, report, run, ct).ConfigureAwait(false);
        foreach (var hint in puzzles)
        {
            ct.ThrowIfCancellationRequested();
            await ProcessPuzzleAsync(hint, states, metadataOnly, report, run, ct).ConfigureAwait(false);
        }

        var clean = discovery.IsComplete && report.Failures.All(f => f.Reason == ContentFailureReason.InsufficientConfirmations);
        report.Status = clean ? SyncStatus.Completed : SyncStatus.CompletedWithErrors;
        await _store.RecordCheckAsync(attempted, discovery.IsComplete && !run.NetworkFailures, ct).ConfigureAwait(false);
        return report;
    }

    private async Task<IReadOnlyDictionary<Guid, PuzzleNoticeState>> ProcessNoticesAsync(
        List<DiscoveryHint> hints, SyncReport report, RunContext run, CancellationToken ct)
    {
        var verified = new List<VerifiedNotice>();
        foreach (var hint in hints)
        {
            ct.ThrowIfCancellationRequested();
            var (tx, tags, height) = await FetchConfirmedAsync(hint, report, run, ct).ConfigureAwait(false);
            if (tx is null || tags is null)
            {
                continue;
            }

            if (tags.Kind == ContentKind.Puzzle)
            {
                report.Fail(tx.Id, tags.PuzzleId, ContentFailureReason.InvalidTags);
                continue;
            }

            if (tx.DataSize > ContentNotice.MaxBytes)
            {
                report.Fail(tx.Id, tags.PuzzleId, ContentFailureReason.TooLarge);
                await _store.MarkTransactionHandledAsync(tx.Id, ct).ConfigureAwait(false);
                continue;
            }

            var (payload, data) = await DownloadVerifiedAsync(tx, ContentNotice.MaxBytes, run, ct).ConfigureAwait(false);
            if (payload is not { IsValid: true, Notice: { } notice })
            {
                report.Fail(tx.Id, tags.PuzzleId, payload?.Reason ?? ContentFailureReason.NetworkError);
                if (payload is { Reason: ContentFailureReason.InvalidNotice or ContentFailureReason.TagContentMismatch })
                {
                    await _store.MarkTransactionHandledAsync(tx.Id, ct).ConfigureAwait(false);
                }

                continue;
            }

            verified.Add(new VerifiedNotice(notice, tx.Id, height, tx.RawJson, data));
        }

        var current = await _store.GetNoticeStatesAsync(ct).ConfigureAwait(false);
        var locals = new Dictionary<Guid, LocalPuzzleInfo>();
        foreach (var id in verified.Select(v => v.Notice.PuzzleId).Concat(current.Keys).Distinct())
        {
            if (await _store.GetLocalPuzzleAsync(id, ct).ConfigureAwait(false) is { } local)
            {
                locals[id] = local;
            }
        }

        var plan = NoticeReconciler.Reconcile(current, locals, verified);

        // Effects first, then state, then handled marks: an interruption re-applies idempotently on the next check.
        foreach (var action in plan.Actions)
        {
            switch (action.Kind)
            {
                case ContentActionKind.Revoke:
                    await _store.DeletePackageAndProgressAsync(action.PuzzleId, ct).ConfigureAwait(false);
                    report.Revoked++;
                    break;
                case ContentActionKind.Retire:
                    report.Retired++;
                    break;
                case ContentActionKind.Reinstate:
                    report.Reinstated++;
                    break;
            }
        }

        foreach (var change in plan.StateChanges)
        {
            await _store.SaveNoticeStateAsync(change.State, change.Evidence, ct).ConfigureAwait(false);
        }

        foreach (var decision in plan.Decisions)
        {
            if (decision.Outcome == NoticeOutcome.Applied)
            {
                report.NoticesApplied++;
            }
            else if (decision.Outcome == NoticeOutcome.TargetMismatch)
            {
                report.Fail(decision.Notice.TransactionId, decision.Notice.Notice.PuzzleId, ContentFailureReason.NoticeTargetMismatch);
            }
            else
            {
                report.NoticesIgnored++;
            }

            await _store.MarkTransactionHandledAsync(decision.Notice.TransactionId, ct).ConfigureAwait(false);
        }

        return plan.FinalStates;
    }

    private async Task ProcessPuzzleAsync(
        DiscoveryHint hint, IReadOnlyDictionary<Guid, PuzzleNoticeState> states, bool metadataOnly, SyncReport report, RunContext run, CancellationToken ct)
    {
        Guid? hintedId = TryUuid(hint.Tag(ProtocolTagNames.PuzzleId));
        if (hintedId is { } hid && IsWithdrawn(states, hid))
        {
            report.SkippedWithdrawn++;
            return;
        }

        if (hintedId is { } hid2 && await _store.GetLocalPuzzleAsync(hid2, ct).ConfigureAwait(false) is { HasPackage: true } known
            && string.Equals(known.TransactionId, hint.TransactionId, StringComparison.Ordinal))
        {
            report.AlreadyPresent++;
            await _store.MarkTransactionHandledAsync(hint.TransactionId, ct).ConfigureAwait(false);
            return;
        }

        var (tx, tags, height) = await FetchConfirmedAsync(hint, report, run, ct).ConfigureAwait(false);
        if (tx is null || tags is null)
        {
            return;
        }

        if (tags.Kind != ContentKind.Puzzle)
        {
            report.Fail(tx.Id, tags.PuzzleId, ContentFailureReason.InvalidTags);
            return;
        }

        if (IsWithdrawn(states, tags.PuzzleId))
        {
            report.SkippedWithdrawn++;
            return;
        }

        if (tx.DataSize > _config.Limits.MaxPackageBytes)
        {
            report.Fail(tx.Id, tags.PuzzleId, ContentFailureReason.TooLarge);
            await _store.MarkTransactionHandledAsync(tx.Id, ct).ConfigureAwait(false);
            return;
        }

        var local = await _store.GetLocalPuzzleAsync(tags.PuzzleId, ct).ConfigureAwait(false);
        if (local is { HasPackage: true } && tags.PackageSha256 is { } signedSha)
        {
            await ResolveExistingAsync(tx.Id, tags.PuzzleId, local, signedSha, report, ct).ConfigureAwait(false);
            return;
        }

        if (local is not { HasPackage: true })
        {
            report.NewPuzzles++;
        }

        if (metadataOnly)
        {
            report.DeferredForWifi++;
            return;
        }

        if (local is not { HasPackage: true } && !await _store.HasSpaceForAsync(tx.DataSize, ct).ConfigureAwait(false))
        {
            report.DeferredForQuota++;
            return;
        }

        var (payload, _) = await DownloadVerifiedAsync(tx, _config.Limits.MaxPackageBytes, run, ct).ConfigureAwait(false);
        if (payload is not { IsValid: true, Package: { } package })
        {
            var reason = payload?.Reason ?? ContentFailureReason.NetworkError;
            report.Fail(tx.Id, tags.PuzzleId, reason);
            if (reason is ContentFailureReason.InvalidPackage or ContentFailureReason.TagContentMismatch)
            {
                await _store.MarkTransactionHandledAsync(tx.Id, ct).ConfigureAwait(false);
            }

            return;
        }

        if (local is { HasPackage: true })
        {
            await ResolveExistingAsync(tx.Id, tags.PuzzleId, local, package.Sha256, report, ct).ConfigureAwait(false);
            return;
        }

        await _store.SaveOfficialPackageAsync(new VerifiedPackage(package, tx.Id, tx.OwnerAddress, height, tx.RawJson), ct).ConfigureAwait(false);
        await _store.MarkTransactionHandledAsync(tx.Id, ct).ConfigureAwait(false);
        report.Downloaded++;
    }

    private async Task ResolveExistingAsync(string txId, Guid puzzleId, LocalPuzzleInfo local, string sha256, SyncReport report, CancellationToken ct)
    {
        if (string.Equals(local.Sha256, sha256, StringComparison.Ordinal))
        {
            report.AlreadyPresent++;
        }
        else
        {
            report.Fail(txId, puzzleId, ContentFailureReason.PuzzleIdCollision);
        }

        await _store.MarkTransactionHandledAsync(txId, ct).ConfigureAwait(false);
    }

    private static bool IsWithdrawn(IReadOnlyDictionary<Guid, PuzzleNoticeState> states, Guid id) =>
        states.TryGetValue(id, out var s) && s.Availability != PuzzleAvailability.Active;

    private static Guid? TryUuid(string? text)
    {
        try
        {
            return text is null ? null : StrictJson.ParseUuid(text);
        }
        catch (GoodPixel.Formats.FormatValidationException)
        {
            return null;
        }
    }

    /// <summary>Fetches the raw envelope, verifies it locally, validates protocol tags and checks confirmations.</summary>
    private async Task<(ArweaveTransaction? Tx, ProtocolTags? Tags, long Height)> FetchConfirmedAsync(
        DiscoveryHint hint, SyncReport report, RunContext run, CancellationToken ct)
    {
        var (tx, reason) = await FetchVerifiedTransactionAsync(hint.TransactionId, run, ct).ConfigureAwait(false);
        if (tx is null)
        {
            report.Fail(hint.TransactionId, null, reason);
            return default;
        }

        if (!ProtocolTagNames.TryRead(tx, out var tags))
        {
            report.Fail(tx.Id, null, ContentFailureReason.InvalidTags);
            await _store.MarkTransactionHandledAsync(tx.Id, ct).ConfigureAwait(false);
            return default;
        }

        var (height, confirmationReason) = await GetConfirmedHeightAsync(tx.Id, run, ct).ConfigureAwait(false);
        if (height is null)
        {
            if (confirmationReason == ContentFailureReason.InsufficientConfirmations)
            {
                report.PendingConfirmation++;
            }

            report.Fail(tx.Id, tags.PuzzleId, confirmationReason);
            return default;
        }

        return (tx, tags, height.Value);
    }

    private async Task<(ArweaveTransaction? Tx, ContentFailureReason Reason)> FetchVerifiedTransactionAsync(string id, RunContext run, CancellationToken ct)
    {
        var reason = ContentFailureReason.NetworkError;
        foreach (var gw in OrderedGateways())
        {
            var r = await _gateway.GetTransactionJsonAsync(gw, id, ct).ConfigureAwait(false);
            if (!r.IsOk)
            {
                NoteFailure(gw, r.Status, run);
                reason = r.Status == GatewayStatus.TooLarge ? ContentFailureReason.TooLarge : reason;
                continue;
            }

            if (!ArweaveTransactionParser.TryParse(r.Value, out var tx, out var parseReason))
            {
                reason = parseReason;
                continue;
            }

            if (!string.Equals(tx.Id, id, StringComparison.Ordinal))
            {
                reason = ContentFailureReason.IdMismatch;
                continue;
            }

            var v = ArweaveTransactionVerifier.Verify(tx, _config.WhitelistedOwners);
            if (!v.IsValid)
            {
                reason = v.Reason;
                continue;
            }

            return (tx, ContentFailureReason.None);
        }

        return (null, reason);
    }

    /// <summary>Downloads data from gateways in order until the bytes match the signed size and data root.</summary>
    private async Task<(PayloadVerificationResult? Result, ReadOnlyMemory<byte> Data)> DownloadVerifiedAsync(
        ArweaveTransaction tx, long maxBytes, RunContext run, CancellationToken ct)
    {
        PayloadVerificationResult? last = null;
        foreach (var gw in OrderedGateways())
        {
            var r = await _gateway.GetDataAsync(gw, tx.Id, Math.Min(maxBytes, tx.DataSize), ct).ConfigureAwait(false);
            if (!r.IsOk)
            {
                NoteFailure(gw, r.Status, run);
                if (r.Status == GatewayStatus.TooLarge)
                {
                    last = new PayloadVerificationResult(ContentFailureReason.DataSizeMismatch);
                }

                continue;
            }

            var result = ContentVerifier.VerifyPayload(tx, r.Value, _config.Limits);
            if (result.IsValid || result.Reason is not (ContentFailureReason.DataSizeMismatch or ContentFailureReason.DataRootMismatch))
            {
                return (result, r.Value);
            }

            last = result;
        }

        return (last, default);
    }

    private async Task<(long? Height, ContentFailureReason Reason)> GetConfirmedHeightAsync(string id, RunContext run, CancellationToken ct)
    {
        var gateways = OrderedGateways();
        var needed = Math.Clamp(_config.MinimumGatewayAgreement, 1, gateways.Count);
        TransactionStatus? agreed = null;
        var agreeing = 0;
        var pending = false;
        foreach (var gw in gateways)
        {
            var r = await _gateway.GetStatusAsync(gw, id, ct).ConfigureAwait(false);
            if (r.Status is GatewayStatus.Pending or GatewayStatus.NotFound)
            {
                pending = true;
                continue;
            }

            if (!r.IsOk)
            {
                NoteFailure(gw, r.Status, run);
                continue;
            }

            if (agreed is null)
            {
                agreed = r.Value;
                agreeing = 1;
            }
            else if (agreed.Value == r.Value)
            {
                agreeing++;
            }
            else
            {
                return (null, ContentFailureReason.ConfirmationUnavailable);
            }

            if (agreeing >= needed)
            {
                break;
            }
        }

        if (agreed is null)
        {
            return (null, pending ? ContentFailureReason.InsufficientConfirmations : ContentFailureReason.NetworkError);
        }

        if (agreeing < needed)
        {
            return (null, ContentFailureReason.ConfirmationUnavailable);
        }

        run.NetworkHeight ??= await GetNetworkHeightAsync(run, ct).ConfigureAwait(false);
        if (run.NetworkHeight is not { } tip)
        {
            return (null, ContentFailureReason.NetworkError);
        }

        var confirmations = tip - agreed.Value.BlockHeight + 1;
        return confirmations >= _config.MinimumConfirmations
            ? (agreed.Value.BlockHeight, ContentFailureReason.None)
            : (null, ContentFailureReason.InsufficientConfirmations);
    }

    /// <summary>Conservative tip: the minimum height reported by responding gateways.</summary>
    private async Task<long?> GetNetworkHeightAsync(RunContext run, CancellationToken ct)
    {
        long? min = null;
        foreach (var gw in OrderedGateways())
        {
            var r = await _gateway.GetNetworkHeightAsync(gw, ct).ConfigureAwait(false);
            if (r.IsOk)
            {
                min = min is null ? r.Value : Math.Min(min.Value, r.Value);
            }
            else
            {
                NoteFailure(gw, r.Status, run);
            }
        }

        return min;
    }

    private List<Uri> OrderedGateways() =>
        _config.Gateways.OrderBy(g => _gatewayFailures.GetValueOrDefault(g)).ToList();

    private void NoteFailure(Uri gateway, GatewayStatus status, RunContext run)
    {
        if (status is GatewayStatus.NetworkError or GatewayStatus.HttpError)
        {
            _gatewayFailures[gateway] = _gatewayFailures.GetValueOrDefault(gateway) + 1;
            run.NetworkFailures = true;
        }
    }

    private sealed class RunContext
    {
        public long? NetworkHeight { get; set; }

        public bool NetworkFailures { get; set; }
    }
}
