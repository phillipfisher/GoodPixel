using GoodPixel.Content.Protocol;
using GoodPixel.Formats.Packages;

namespace GoodPixel.Content.Sync;

/// <summary>Where a local puzzle came from.</summary>
public enum LocalPuzzleSource
{
    /// <summary>Shipped inside the app.</summary>
    Bundled,

    /// <summary>Created or imported by the user; never affected by notices.</summary>
    Personal,

    /// <summary>Downloaded and verified from Arweave.</summary>
    Official,
}

/// <summary>Local knowledge about a puzzle UUID.</summary>
/// <param name="PuzzleId">Puzzle UUID.</param>
/// <param name="Source">Provenance.</param>
/// <param name="HasPackage">True when the package bytes are stored locally.</param>
/// <param name="HasProgress">True when player progress exists.</param>
/// <param name="Sha256">Lowercase hex SHA-256 of the local package, when known.</param>
/// <param name="TransactionId">Arweave transaction the package was verified from, for official packages.</param>
public sealed record LocalPuzzleInfo(
    Guid PuzzleId,
    LocalPuzzleSource Source,
    bool HasPackage,
    bool HasProgress,
    string? Sha256,
    string? TransactionId);

/// <summary>Availability derived from the latest accepted notice.</summary>
public enum PuzzleAvailability
{
    /// <summary>Normal (no notice, or reinstated).</summary>
    Active,

    /// <summary>Hidden from Discover; started artwork may continue; no new starts.</summary>
    Retired,

    /// <summary>Unavailable everywhere; package and progress removed.</summary>
    Revoked,
}

/// <summary>Persisted per-puzzle notice state: the highest accepted sequence and its action.</summary>
/// <param name="PuzzleId">Puzzle UUID.</param>
/// <param name="Sequence">Highest accepted sequence.</param>
/// <param name="Action">Action of the accepted notice.</param>
/// <param name="TransactionId">Notice transaction ID.</param>
/// <param name="BlockHeight">Confirming block height (deterministic tie metadata).</param>
public sealed record PuzzleNoticeState(Guid PuzzleId, long Sequence, NoticeAction Action, string TransactionId, long BlockHeight)
{
    /// <summary>Availability implied by <see cref="Action"/>.</summary>
    public PuzzleAvailability Availability => Action switch
    {
        NoticeAction.Retire => PuzzleAvailability.Retired,
        NoticeAction.Revoke => PuzzleAvailability.Revoked,
        _ => PuzzleAvailability.Active,
    };
}

/// <summary>A fully verified notice with its provenance material (for backups/audit).</summary>
/// <param name="Notice">Parsed notice.</param>
/// <param name="TransactionId">Verified transaction ID.</param>
/// <param name="BlockHeight">Confirming block height.</param>
/// <param name="TransactionJson">Exact transaction envelope JSON.</param>
/// <param name="NoticeJson">Exact notice bytes.</param>
public sealed record VerifiedNotice(ContentNotice Notice, string TransactionId, long BlockHeight, ReadOnlyMemory<byte> TransactionJson, ReadOnlyMemory<byte> NoticeJson);

/// <summary>A fully verified official package with its provenance material.</summary>
/// <param name="Package">Validated package (exact bytes in <see cref="PuzzlePackage.Bytes"/>).</param>
/// <param name="TransactionId">Verified transaction ID.</param>
/// <param name="OwnerAddress">Verified signer address.</param>
/// <param name="BlockHeight">Confirming block height.</param>
/// <param name="TransactionJson">Exact transaction envelope JSON.</param>
public sealed record VerifiedPackage(PuzzlePackage Package, string TransactionId, string OwnerAddress, long BlockHeight, ReadOnlyMemory<byte> TransactionJson);

/// <summary>
/// Persistence used by <see cref="ContentSyncService"/>. Implementations must make each call atomic and idempotent.
/// </summary>
public interface IContentStore
{
    /// <summary>All persisted notice states keyed by puzzle UUID.</summary>
    Task<IReadOnlyDictionary<Guid, PuzzleNoticeState>> GetNoticeStatesAsync(CancellationToken cancellationToken);

    /// <summary>Local information for a UUID, or <c>null</c> when nothing is known locally.</summary>
    Task<LocalPuzzleInfo?> GetLocalPuzzleAsync(Guid puzzleId, CancellationToken cancellationToken);

    /// <summary>True when the transaction was fully processed earlier (stored, deduplicated or permanently rejected).</summary>
    Task<bool> IsTransactionHandledAsync(string transactionId, CancellationToken cancellationToken);

    /// <summary>Records a transaction as processed so later checks skip it.</summary>
    Task MarkTransactionHandledAsync(string transactionId, CancellationToken cancellationToken);

    /// <summary>True when the download quota and disk can accommodate <paramref name="bytes"/> more downloaded bytes.</summary>
    Task<bool> HasSpaceForAsync(long bytes, CancellationToken cancellationToken);

    /// <summary>Atomically stores a verified official package (read-only) and its provenance.</summary>
    Task SaveOfficialPackageAsync(VerifiedPackage package, CancellationToken cancellationToken);

    /// <summary>Revoke effect: deletes the downloaded package and the player's progress for the puzzle. Never called for personal puzzles.</summary>
    Task DeletePackageAndProgressAsync(Guid puzzleId, CancellationToken cancellationToken);

    /// <summary>Persists the accepted notice state (and its evidence) for a puzzle.</summary>
    Task SaveNoticeStateAsync(PuzzleNoticeState state, VerifiedNotice evidence, CancellationToken cancellationToken);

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
