using GoodPixel.Formats.Content;
using GoodPixel.Formats.Packages;

namespace GoodPixel.Content.Sync;

/// <summary>Where a local puzzle came from.</summary>
public enum LocalPuzzleSource
{
    /// <summary>Shipped inside the app.</summary>
    Bundled,

    /// <summary>Created or imported by the user; never affected by withdrawals.</summary>
    Personal,

    /// <summary>Downloaded from the official GitHub content repository.</summary>
    Official,
}

/// <summary>Local knowledge about a puzzle UUID.</summary>
/// <param name="PuzzleId">Puzzle UUID.</param>
/// <param name="Source">Provenance.</param>
/// <param name="HasPackage">True when the package bytes are stored locally.</param>
/// <param name="HasProgress">True when player progress exists.</param>
/// <param name="Sha256">Lowercase hex SHA-256 of the local package, when known.</param>
/// <param name="SourcePath">Repository path the official package was downloaded from.</param>
public sealed record LocalPuzzleInfo(
    Guid PuzzleId,
    LocalPuzzleSource Source,
    bool HasPackage,
    bool HasProgress,
    string? Sha256,
    string? SourcePath);

/// <summary>Availability derived from the latest accepted withdrawal entry.</summary>
public enum PuzzleAvailability
{
    /// <summary>Normal (never withdrawn, or reinstated).</summary>
    Active,

    /// <summary>Hidden from Discover; started artwork may continue; no new starts.</summary>
    Retired,

    /// <summary>Unavailable everywhere; package and progress removed.</summary>
    Revoked,
}

/// <summary>Persisted per-puzzle withdrawal state: the highest accepted sequence and its action.</summary>
/// <param name="PuzzleId">Puzzle UUID.</param>
/// <param name="Sequence">Highest accepted sequence.</param>
/// <param name="Action">Action of the accepted entry.</param>
/// <param name="Revision">Content repository commit SHA the entry was read from.</param>
public sealed record PuzzleNoticeState(Guid PuzzleId, long Sequence, WithdrawalAction Action, string Revision)
{
    /// <summary>Availability implied by <see cref="Action"/>.</summary>
    public PuzzleAvailability Availability => Action switch
    {
        WithdrawalAction.Retire => PuzzleAvailability.Retired,
        WithdrawalAction.Revoke => PuzzleAvailability.Revoked,
        _ => PuzzleAvailability.Active,
    };
}

/// <summary>A withdrawal entry read from a specific repository revision.</summary>
/// <param name="Entry">Parsed entry.</param>
/// <param name="Revision">Commit SHA of <c>withdrawn.json</c>.</param>
public sealed record VerifiedNotice(WithdrawalEntry Entry, string Revision);

/// <summary>An official package downloaded from the content repository and validated.</summary>
/// <param name="Package">Validated package (exact bytes in <see cref="PuzzlePackage.Bytes"/>).</param>
/// <param name="SourcePath">Repository path, e.g. <c>puzzles/animals/little-red-fox--&lt;uuid&gt;.goodpixel</c>.</param>
/// <param name="Revision">Commit SHA the file was read at.</param>
/// <param name="BlobSha">Git blob SHA-1 of the bytes (verified against the tree).</param>
public sealed record OfficialPackage(PuzzlePackage Package, string SourcePath, string Revision, string BlobSha);

/// <summary>
/// Persistence used by <see cref="ContentSyncService"/>. Implementations must make each call atomic and idempotent.
/// </summary>
public interface IContentStore
{
    /// <summary>All persisted withdrawal states keyed by puzzle UUID.</summary>
    Task<IReadOnlyDictionary<Guid, PuzzleNoticeState>> GetNoticeStatesAsync(CancellationToken cancellationToken);

    /// <summary>Local information for a UUID, or <c>null</c> when nothing is known locally.</summary>
    Task<LocalPuzzleInfo?> GetLocalPuzzleAsync(Guid puzzleId, CancellationToken cancellationToken);

    /// <summary>True when the git blob was fully processed earlier (stored, deduplicated or permanently rejected).</summary>
    Task<bool> IsBlobHandledAsync(string blobSha, CancellationToken cancellationToken);

    /// <summary>Records a git blob as processed so later checks skip it.</summary>
    Task MarkBlobHandledAsync(string blobSha, CancellationToken cancellationToken);

    /// <summary>Adds blob SHAs seen as official package files (used to recognise official packages in restored backups).</summary>
    Task AddKnownBlobsAsync(IReadOnlyCollection<string> blobShas, CancellationToken cancellationToken);

    /// <summary>The repository commit SHA last fully processed, or null.</summary>
    Task<string?> GetProcessedRevisionAsync(CancellationToken cancellationToken);

    /// <summary>Records the repository commit SHA as fully processed.</summary>
    Task SetProcessedRevisionAsync(string revision, CancellationToken cancellationToken);

    /// <summary>True when the download quota and disk can accommodate <paramref name="bytes"/> more downloaded bytes.</summary>
    Task<bool> HasSpaceForAsync(long bytes, CancellationToken cancellationToken);

    /// <summary>Atomically stores a validated official package (read-only).</summary>
    Task SaveOfficialPackageAsync(OfficialPackage package, CancellationToken cancellationToken);

    /// <summary>Revoke effect: deletes the downloaded package and the player's progress for the puzzle. Never called for personal puzzles.</summary>
    Task DeletePackageAndProgressAsync(Guid puzzleId, CancellationToken cancellationToken);

    /// <summary>Persists the accepted withdrawal state for a puzzle.</summary>
    Task SaveNoticeStateAsync(PuzzleNoticeState state, CancellationToken cancellationToken);

    /// <summary>Records a check: attempt time always, and whether it completed successfully (last successful complete check).</summary>
    Task RecordCheckAsync(DateTimeOffset attemptedUtc, bool completedSuccessfully, CancellationToken cancellationToken);
}

/// <summary>Why a check runs.</summary>
public enum SyncTrigger
{
    /// <summary>Launch, hourly foreground, network recovery or OS background task.</summary>
    Automatic,

    /// <summary>User tapped "Check for New Puzzles Now".</summary>
    Manual,
}

/// <summary>User network settings and current connectivity.</summary>
public interface INetworkPolicy
{
    /// <summary>True when a network is available.</summary>
    bool IsOnline { get; }

    /// <summary>True when the active network is cellular/metered.</summary>
    bool IsCellular { get; }

    /// <summary>User setting "Allow cellular downloads" (off by default).</summary>
    bool CellularDownloadsAllowed { get; }

    /// <summary>User setting "Automatic downloads" (on by default).</summary>
    bool AutomaticDownloadsEnabled { get; }
}
