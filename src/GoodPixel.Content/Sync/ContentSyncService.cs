using System.Text.RegularExpressions;
using GoodPixel.Content.Network;
using GoodPixel.Formats;
using GoodPixel.Formats.Content;
using GoodPixel.Formats.Packages;

namespace GoodPixel.Content.Sync;

/// <summary>
/// Orchestrates an official content check against the public GitHub content repository: policy gate, head commit,
/// recursive tree listing, <c>withdrawn.json</c> reconciliation, then download of new <c>.goodpixel</c> files pinned to
/// the commit, verified against their git blob SHA and validated as packages before being stored through
/// <see cref="IContentStore"/>. Network failures never throw; they are reported. Re-running is idempotent; cancellation
/// propagates as <see cref="OperationCanceledException"/> and leaves the store consistent.
/// </summary>
public sealed partial class ContentSyncService
{
    private readonly ContentRepositoryConfig _config;
    private readonly IContentStore _store;
    private readonly INetworkPolicy _policy;
    private readonly GitHubContentClient _github;
    private readonly TimeProvider _time;
    private int _running;

    /// <summary>Creates the service. <paramref name="http"/> is used for all requests and is not disposed; it must send a User-Agent.</summary>
    public ContentSyncService(ContentRepositoryConfig config, IContentStore store, INetworkPolicy policy, HttpClient http, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(http);
        _config = config;
        _store = store;
        _policy = policy;
        _time = timeProvider ?? TimeProvider.System;
        _github = new GitHubContentClient(http, config);
    }

    /// <summary>True when remote content is configured.</summary>
    public bool IsConfigured => _config.Enabled;

    /// <summary>Runs one check.</summary>
    public async Task<SyncReport> SyncAsync(SyncTrigger trigger, CancellationToken cancellationToken = default)
    {
        if (!_config.Enabled)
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

    /// <summary>True when <paramref name="path"/> is an official puzzle location; returns the UUID from its file name.</summary>
    public static bool TryParsePuzzlePath(string path, out Guid puzzleId)
    {
        puzzleId = Guid.Empty;
        var m = PuzzlePath().Match(path);
        return m.Success && Guid.TryParseExact(m.Groups["id"].Value, "D", out puzzleId);
    }

    private async Task<SyncReport> RunAsync(bool metadataOnly, CancellationToken ct)
    {
        var report = new SyncReport(SyncStatus.Completed) { MetadataOnly = metadataOnly };
        var attempted = _time.GetUtcNow();

        var head = await _github.GetHeadCommitAsync(ct).ConfigureAwait(false);
        if (!head.IsOk)
        {
            return await UnavailableAsync(report, attempted, head.Status, ct).ConfigureAwait(false);
        }

        var revision = head.Value!;
        if (string.Equals(await _store.GetProcessedRevisionAsync(ct).ConfigureAwait(false), revision, StringComparison.Ordinal))
        {
            await _store.RecordCheckAsync(attempted, true, ct).ConfigureAwait(false);
            return report;
        }

        var tree = await _github.GetTreeAsync(revision, ct).ConfigureAwait(false);
        if (!tree.IsOk)
        {
            return await UnavailableAsync(report, attempted, tree.Status, ct).ConfigureAwait(false);
        }

        var listing = tree.Value!;
        if (listing.Truncated)
        {
            report.Fail(null, null, ContentFailureReason.TruncatedListing);
        }

        // withdrawn.json first: a withdrawal must never be skipped because a download was attempted earlier.
        var withdrawals = WithdrawalDocument.Empty;
        var withdrawnFile = listing.Files.FirstOrDefault(f => f.Path == WithdrawalDocument.FileName);
        if (withdrawnFile is not null)
        {
            var bytes = withdrawnFile.Size > WithdrawalDocument.MaxBytes
                ? FetchResult<byte[]>.Fail(FetchStatus.TooLarge)
                : await _github.GetRawFileAsync(revision, WithdrawalDocument.FileName, WithdrawalDocument.MaxBytes, ct).ConfigureAwait(false);
            if (!bytes.IsOk)
            {
                return await UnavailableAsync(report, attempted, bytes.Status, ct).ConfigureAwait(false);
            }

            try
            {
                withdrawals = WithdrawalDocument.Parse(bytes.Value!);
            }
            catch (FormatValidationException)
            {
                report.Fail(WithdrawalDocument.FileName, null, ContentFailureReason.InvalidWithdrawalList);
                report.Status = SyncStatus.CompletedWithErrors;
                await _store.RecordCheckAsync(attempted, false, ct).ConfigureAwait(false);
                return report;
            }
        }

        var states = await ReconcileAsync(withdrawals, revision, report, ct).ConfigureAwait(false);

        var candidates = new List<(GitTreeFile File, Guid Id)>();
        foreach (var file in listing.Files.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            if (TryParsePuzzlePath(file.Path, out var id))
            {
                candidates.Add((file, id));
            }
        }

        await _store.AddKnownBlobsAsync(candidates.Select(c => c.File.BlobSha).ToHashSet(StringComparer.Ordinal), ct).ConfigureAwait(false);

        var networkFailure = false;
        foreach (var (file, id) in candidates)
        {
            ct.ThrowIfCancellationRequested();
            networkFailure |= !await ProcessPuzzleAsync(file, id, revision, states, metadataOnly, report, ct).ConfigureAwait(false);
        }

        var complete = !listing.Truncated && report.Failures.Count == 0 && report.DeferredForWifi == 0 && report.DeferredForQuota == 0;
        report.Status = !listing.Truncated && report.Failures.Count == 0 ? SyncStatus.Completed : SyncStatus.CompletedWithErrors;
        if (complete)
        {
            await _store.SetProcessedRevisionAsync(revision, ct).ConfigureAwait(false);
        }

        await _store.RecordCheckAsync(attempted, !listing.Truncated && !networkFailure, ct).ConfigureAwait(false);
        return report;
    }

    private async Task<SyncReport> UnavailableAsync(SyncReport report, DateTimeOffset attempted, FetchStatus status, CancellationToken ct)
    {
        await _store.RecordCheckAsync(attempted, false, ct).ConfigureAwait(false);
        report.Status = SyncStatus.SourceUnavailable;
        report.Fail(null, null, Reason(status));
        return report;
    }

    private async Task<IReadOnlyDictionary<Guid, PuzzleNoticeState>> ReconcileAsync(
        WithdrawalDocument withdrawals, string revision, SyncReport report, CancellationToken ct)
    {
        var notices = withdrawals.Entries.Select(e => new VerifiedNotice(e, revision)).ToList();
        var current = await _store.GetNoticeStatesAsync(ct).ConfigureAwait(false);
        var locals = new Dictionary<Guid, LocalPuzzleInfo>();
        foreach (var id in notices.Select(v => v.Entry.PuzzleId).Concat(current.Keys).Distinct())
        {
            if (await _store.GetLocalPuzzleAsync(id, ct).ConfigureAwait(false) is { } local)
            {
                locals[id] = local;
            }
        }

        var plan = NoticeReconciler.Reconcile(current, locals, notices);

        // Effects first, then state: an interruption re-applies idempotently on the next check.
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
            await _store.SaveNoticeStateAsync(change.State, ct).ConfigureAwait(false);
        }

        foreach (var decision in plan.Decisions)
        {
            if (decision.Outcome == NoticeOutcome.Applied)
            {
                report.NoticesApplied++;
            }
            else if (decision.Outcome != NoticeOutcome.Duplicate)
            {
                report.NoticesIgnored++;
            }
        }

        return plan.FinalStates;
    }

    /// <returns>False when a network failure occurred for this file.</returns>
    private async Task<bool> ProcessPuzzleAsync(
        GitTreeFile file, Guid pathId, string revision, IReadOnlyDictionary<Guid, PuzzleNoticeState> states, bool metadataOnly, SyncReport report, CancellationToken ct)
    {
        if (await _store.IsBlobHandledAsync(file.BlobSha, ct).ConfigureAwait(false))
        {
            return true;
        }

        if (IsWithdrawn(states, pathId))
        {
            report.SkippedWithdrawn++;
            return true;
        }

        if (file.Size > _config.Limits.MaxPackageBytes)
        {
            report.Fail(file.Path, pathId, ContentFailureReason.TooLarge);
            await _store.MarkBlobHandledAsync(file.BlobSha, ct).ConfigureAwait(false);
            return true;
        }

        var local = await _store.GetLocalPuzzleAsync(pathId, ct).ConfigureAwait(false);
        if (local is not { HasPackage: true })
        {
            report.NewPuzzles++;
        }

        if (metadataOnly)
        {
            report.DeferredForWifi++;
            return true;
        }

        if (local is not { HasPackage: true } && !await _store.HasSpaceForAsync(file.Size, ct).ConfigureAwait(false))
        {
            report.DeferredForQuota++;
            return true;
        }

        var download = await _github.GetRawFileAsync(revision, file.Path, _config.Limits.MaxPackageBytes, ct).ConfigureAwait(false);
        if (!download.IsOk)
        {
            report.Fail(file.Path, pathId, Reason(download.Status));
            return download.Status is not (FetchStatus.NetworkError or FetchStatus.RateLimited or FetchStatus.HttpError);
        }

        var bytes = download.Value!;
        if (!string.Equals(GitBlob.Sha1(bytes), file.BlobSha, StringComparison.Ordinal))
        {
            // Not marked handled: a corrupted or racing transfer is retried on the next check.
            report.Fail(file.Path, pathId, ContentFailureReason.BlobHashMismatch);
            return true;
        }

        PuzzlePackage package;
        try
        {
            package = PuzzlePackageReader.Read(bytes, _config.Limits);
        }
        catch (FormatValidationException)
        {
            report.Fail(file.Path, pathId, ContentFailureReason.InvalidPackage);
            await _store.MarkBlobHandledAsync(file.BlobSha, ct).ConfigureAwait(false);
            return true;
        }

        if (package.PuzzleId != pathId)
        {
            report.Fail(file.Path, package.PuzzleId, ContentFailureReason.PathMismatch);
            await _store.MarkBlobHandledAsync(file.BlobSha, ct).ConfigureAwait(false);
            return true;
        }

        if (local is { HasPackage: true })
        {
            if (local.Source == LocalPuzzleSource.Official && string.Equals(local.Sha256, package.Sha256, StringComparison.Ordinal))
            {
                report.AlreadyPresent++;
            }
            else
            {
                report.Fail(file.Path, pathId, ContentFailureReason.PuzzleIdCollision);
            }

            await _store.MarkBlobHandledAsync(file.BlobSha, ct).ConfigureAwait(false);
            return true;
        }

        await _store.SaveOfficialPackageAsync(new OfficialPackage(package, file.Path, revision, file.BlobSha), ct).ConfigureAwait(false);
        await _store.MarkBlobHandledAsync(file.BlobSha, ct).ConfigureAwait(false);
        report.Downloaded++;
        return true;
    }

    private static bool IsWithdrawn(IReadOnlyDictionary<Guid, PuzzleNoticeState> states, Guid id) =>
        states.TryGetValue(id, out var s) && s.Availability != PuzzleAvailability.Active;

    private static ContentFailureReason Reason(FetchStatus status) => status switch
    {
        FetchStatus.RateLimited => ContentFailureReason.RateLimited,
        FetchStatus.TooLarge => ContentFailureReason.TooLarge,
        FetchStatus.Invalid => ContentFailureReason.InvalidResponse,
        _ => ContentFailureReason.NetworkError,
    };

    [GeneratedRegex(@"^puzzles/[a-z0-9](?:[a-z0-9-]{0,78}[a-z0-9])?/[a-z0-9](?:[a-z0-9-]{0,118}[a-z0-9])?--(?<id>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\.goodpixel$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PuzzlePath();
}
