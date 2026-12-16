using GoodPixel.Content.Protocol;
using GoodPixel.Content.Sync;
using GoodPixel.Storage.Library;
using GoodPixel.Storage.Settings;

namespace GoodPixel.Storage.Content;

/// <summary>Persists Arweave content-sync results into the local library (index, official state, provenance).</summary>
public sealed class LibraryContentStore : IContentStore
{
    /// <summary>Space always left free on the device beyond a download.</summary>
    public const long DiskReserveBytes = 50L * 1024 * 1024;

    private readonly LibraryService _library;
    private readonly SettingsStore _settings;

    public LibraryContentStore(LibraryService library, SettingsStore settings)
    {
        _library = library;
        _settings = settings;
    }

    public Task<IReadOnlyDictionary<Guid, PuzzleNoticeState>> GetNoticeStatesAsync(CancellationToken cancellationToken)
    {
        var map = new Dictionary<Guid, PuzzleNoticeState>();
        foreach (var r in _library.Official.Records.Values)
        {
            if (r.NoticeTransactionId is { } tx)
            {
                var action = r.Revoked ? NoticeAction.Revoke : r.Retired ? NoticeAction.Retire : NoticeAction.Reinstate;
                map[r.PuzzleId] = new PuzzleNoticeState(r.PuzzleId, r.LastNoticeSequence, action, tx, r.NoticeBlockHeight);
            }
        }

        return Task.FromResult<IReadOnlyDictionary<Guid, PuzzleNoticeState>>(map);
    }

    public Task<LocalPuzzleInfo?> GetLocalPuzzleAsync(Guid puzzleId, CancellationToken cancellationToken)
    {
        var e = _library.Find(puzzleId);
        if (e is null)
        {
            return Task.FromResult<LocalPuzzleInfo?>(null);
        }

        var source = e.Source switch
        {
            PuzzleStorageSource.Bundled => LocalPuzzleSource.Bundled,
            PuzzleStorageSource.Personal => LocalPuzzleSource.Personal,
            _ => LocalPuzzleSource.Official,
        };
        var tx = _library.Official.Records.GetValueOrDefault(puzzleId)?.TransactionId;
        return Task.FromResult<LocalPuzzleInfo?>(new LocalPuzzleInfo(puzzleId, source, _library.IsPackageAvailable(puzzleId), e.HasProgress, e.PackageHash, tx));
    }

    public Task<bool> IsTransactionHandledAsync(string transactionId, CancellationToken cancellationToken) =>
        Task.FromResult(_library.Official.HandledTransactions.Contains(transactionId));

    public Task MarkTransactionHandledAsync(string transactionId, CancellationToken cancellationToken) =>
        _library.UpdateOfficialAsync(
            s => s.HandledTransactions.Contains(transactionId)
                ? s
                : s with { HandledTransactions = new HashSet<string>(s.HandledTransactions, StringComparer.Ordinal) { transactionId } },
            cancellationToken);

    public Task<bool> HasSpaceForAsync(long bytes, CancellationToken cancellationToken)
    {
        var usage = _library.GetUsage();
        var disk = usage.AvailableDisk is not { } free || free - DiskReserveBytes >= bytes;
        return Task.FromResult(disk && _library.FitsQuota(bytes, _settings.Current.DownloadQuotaBytes));
    }

    public async Task SaveOfficialPackageAsync(VerifiedPackage package, CancellationToken cancellationToken)
    {
        var result = await _library.AddDownloadedAsync(package.Package, package.TransactionId, package.TransactionJson.ToArray(), cancellationToken).ConfigureAwait(false);
        if (result.Status is ImportStatus.Invalid or ImportStatus.TooLarge)
        {
            throw new IOException($"Verified package could not be stored: {result.Status}.");
        }
    }

    public Task DeletePackageAndProgressAsync(Guid puzzleId, CancellationToken cancellationToken)
    {
        var seq = _library.Official.Records.GetValueOrDefault(puzzleId)?.LastNoticeSequence ?? 0;
        return _library.RevokeAsync(puzzleId, seq, cancellationToken);
    }

    public Task SaveNoticeStateAsync(PuzzleNoticeState state, VerifiedNotice evidence, CancellationToken cancellationToken) =>
        _library.MutateAsync(
            () =>
            {
                if (_library.Find(state.PuzzleId) is { Source: PuzzleStorageSource.Personal })
                {
                    return;
                }

                AtomicFile.WriteAllBytes(_library.Paths.ProvenanceFile(evidence.TransactionId), evidence.TransactionJson.Span);
                _library.SetOfficialLocked(state.PuzzleId, r => r with
                {
                    Revoked = state.Action == NoticeAction.Revoke,
                    Retired = state.Action == NoticeAction.Retire,
                    LastNoticeSequence = state.Sequence,
                    NoticeTransactionId = state.TransactionId,
                    NoticeBlockHeight = state.BlockHeight,
                });
            },
            cancellationToken);

    public Task RecordCheckAsync(DateTimeOffset attemptedUtc, bool completedSuccessfully, CancellationToken cancellationToken) =>
        _library.UpdateOfficialAsync(
            s => s with
            {
                LastCheckAttempt = attemptedUtc,
                LastSuccessfulCheck = completedSuccessfully ? attemptedUtc : s.LastSuccessfulCheck,
            },
            cancellationToken);
}
