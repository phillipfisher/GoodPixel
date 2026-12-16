namespace GoodPixel.Content.Sync;

/// <summary>Overall result of a content check.</summary>
public enum SyncStatus
{
    /// <summary>Discovery completed and every candidate was processed or deliberately deferred.</summary>
    Completed,

    /// <summary>The check ran but discovery was partial or some candidates failed; retry later.</summary>
    CompletedWithErrors,

    /// <summary>No publisher address configured; no network I/O was performed.</summary>
    NotConfigured,

    /// <summary>Device offline; no network I/O was performed.</summary>
    Offline,

    /// <summary>Automatic check on cellular with cellular downloads disabled; no network I/O was performed.</summary>
    WifiRequired,

    /// <summary>Automatic check while automatic downloads are disabled; no network I/O was performed.</summary>
    AutomaticChecksDisabled,

    /// <summary>Another check is running.</summary>
    AlreadyRunning,

    /// <summary>No gateway could be reached or returned usable data.</summary>
    GatewaysUnavailable,
}

/// <summary>A per-transaction failure or deferral reason.</summary>
/// <param name="TransactionId">Transaction concerned, when known.</param>
/// <param name="PuzzleId">Puzzle concerned, when known.</param>
/// <param name="Reason">Machine-readable reason.</param>
public sealed record SyncFailure(string? TransactionId, Guid? PuzzleId, ContentFailureReason Reason);

/// <summary>Summary of a content check.</summary>
public sealed class SyncReport
{
    internal SyncReport(SyncStatus status) => Status = status;

    /// <summary>Overall status.</summary>
    public SyncStatus Status { get; internal set; }

    /// <summary>True when payload downloads were withheld because the device is on cellular (manual metadata-only check).</summary>
    public bool MetadataOnly { get; internal set; }

    /// <summary>Verified, confirmed official puzzles not yet stored locally (downloaded or not).</summary>
    public int NewPuzzles { get; internal set; }

    /// <summary>Packages downloaded, verified and stored.</summary>
    public int Downloaded { get; internal set; }

    /// <summary>Puzzles waiting for Wi-Fi.</summary>
    public int DeferredForWifi { get; internal set; }

    /// <summary>Puzzles not downloaded because the quota or disk space would be exceeded.</summary>
    public int DeferredForQuota { get; internal set; }

    /// <summary>Candidates waiting for more confirmations.</summary>
    public int PendingConfirmation { get; internal set; }

    /// <summary>Puzzle candidates skipped because they are retired or revoked.</summary>
    public int SkippedWithdrawn { get; internal set; }

    /// <summary>Candidates already present locally with identical bytes.</summary>
    public int AlreadyPresent { get; internal set; }

    /// <summary>Notices accepted as new state.</summary>
    public int NoticesApplied { get; internal set; }

    /// <summary>Notices ignored as stale, duplicate or conflict-lost.</summary>
    public int NoticesIgnored { get; internal set; }

    /// <summary>Puzzles newly retired.</summary>
    public int Retired { get; internal set; }

    /// <summary>Puzzles revoked (package and progress deleted).</summary>
    public int Revoked { get; internal set; }

    /// <summary>Puzzles reinstated.</summary>
    public int Reinstated { get; internal set; }

    /// <summary>Failures and their reasons (deferrals for confirmations are included with <see cref="ContentFailureReason.InsufficientConfirmations"/>).</summary>
    public IReadOnlyList<SyncFailure> Failures => _failures;

    private readonly List<SyncFailure> _failures = [];

    internal void Fail(string? transactionId, Guid? puzzleId, ContentFailureReason reason) => _failures.Add(new(transactionId, puzzleId, reason));
}

/// <summary>Bounded exponential backoff with jitter for scheduling retries after failed checks.</summary>
public static class ContentCheckBackoff
{
    /// <summary>First retry delay.</summary>
    public static readonly TimeSpan BaseDelay = TimeSpan.FromMinutes(1);

    /// <summary>Upper bound (the normal hourly cadence).</summary>
    public static readonly TimeSpan MaxDelay = TimeSpan.FromHours(1);

    /// <summary>
    /// Delay after <paramref name="consecutiveFailures"/> failures: base * 2^(n-1), capped, scaled by a jitter factor in [0.8, 1.2]
    /// derived from <paramref name="jitter01"/> in [0, 1).
    /// </summary>
    public static TimeSpan NextDelay(int consecutiveFailures, double jitter01)
    {
        if (consecutiveFailures <= 0)
        {
            return MaxDelay;
        }

        var exp = Math.Min(consecutiveFailures - 1, 10);
        var raw = Math.Min(BaseDelay.TotalSeconds * Math.Pow(2, exp), MaxDelay.TotalSeconds);
        var factor = 0.8 + (0.4 * Math.Clamp(jitter01, 0, 1));
        return TimeSpan.FromSeconds(Math.Min(raw * factor, MaxDelay.TotalSeconds));
    }
}
