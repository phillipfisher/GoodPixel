using GoodPixel.Content.Sync;
using GoodPixel.Formats.Content;
using GoodPixel.Storage.Library;
using GoodPixel.Storage.Settings;

namespace GoodPixel.Storage.Content;

/// <summary>Persists GitHub content-sync results into the local library (index and official state).</summary>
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
            if (r.NoticeRevision is { } rev)
            {
                var action = r.Revoked ? WithdrawalAction.Revoke : r.Retired ? WithdrawalAction.Retire : WithdrawalAction.Reinstate;
                map[r.PuzzleId] = new PuzzleNoticeState(r.PuzzleId, r.LastNoticeSequence, action, rev);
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
        var path = _library.Official.Records.GetValueOrDefault(puzzleId)?.SourcePath;
        return Task.FromResult<LocalPuzzleInfo?>(new LocalPuzzleInfo(puzzleId, source, _library.IsPackageAvailable(puzzleId), e.HasProgress, e.PackageHash, path));
    }

    public Task<bool> IsBlobHandledAsync(string blobSha, CancellationToken cancellationToken) =>
        Task.FromResult(_library.Official.HandledBlobs.Contains(blobSha));

    public Task MarkBlobHandledAsync(string blobSha, CancellationToken cancellationToken) =>
        _library.UpdateOfficialAsync(
            s => s.HandledBlobs.Contains(blobSha)
                ? s
                : s with { HandledBlobs = new HashSet<string>(s.HandledBlobs, StringComparer.Ordinal) { blobSha } },
            cancellationToken);

    public Task AddKnownBlobsAsync(IReadOnlyCollection<string> blobShas, CancellationToken cancellationToken) =>
        _library.UpdateOfficialAsync(
            s => blobShas.All(s.KnownBlobs.Contains)
                ? s
                : s with { KnownBlobs = new HashSet<string>(s.KnownBlobs.Concat(blobShas), StringComparer.Ordinal) },
            cancellationToken);

    public Task<string?> GetProcessedRevisionAsync(CancellationToken cancellationToken) =>
        Task.FromResult(_library.Official.ProcessedRevision);

    public Task SetProcessedRevisionAsync(string revision, CancellationToken cancellationToken) =>
        _library.UpdateOfficialAsync(s => s with { ProcessedRevision = revision }, cancellationToken);

    public Task<bool> HasSpaceForAsync(long bytes, CancellationToken cancellationToken)
    {
        var usage = _library.GetUsage();
        var disk = usage.AvailableDisk is not { } free || free - DiskReserveBytes >= bytes;
        return Task.FromResult(disk && _library.FitsQuota(bytes, _settings.Current.DownloadQuotaBytes));
    }

    public async Task SaveOfficialPackageAsync(OfficialPackage package, CancellationToken cancellationToken)
    {
        var result = await _library.AddDownloadedAsync(package.Package, package.SourcePath, package.BlobSha, cancellationToken).ConfigureAwait(false);
        if (result.Status is ImportStatus.Invalid or ImportStatus.TooLarge)
        {
            throw new IOException($"Official package could not be stored: {result.Status}.");
        }
    }

    public async Task DeletePackageAndProgressAsync(Guid puzzleId, CancellationToken cancellationToken)
    {
        var record = _library.Official.Records.GetValueOrDefault(puzzleId);
        await _library.RevokeAsync(puzzleId, record?.LastNoticeSequence ?? 0, cancellationToken).ConfigureAwait(false);

        // Forget the blob so a later reinstate downloads the package again.
        if (record?.BlobSha is { } blob)
        {
            await _library.UpdateOfficialAsync(
                s => s.HandledBlobs.Contains(blob)
                    ? s with { HandledBlobs = new HashSet<string>(s.HandledBlobs.Where(b => b != blob), StringComparer.Ordinal), ProcessedRevision = null }
                    : s,
                cancellationToken).ConfigureAwait(false);
        }
    }

    public Task SaveNoticeStateAsync(PuzzleNoticeState state, CancellationToken cancellationToken) =>
        _library.MutateAsync(
            () =>
            {
                if (_library.Find(state.PuzzleId) is { Source: PuzzleStorageSource.Personal })
                {
                    return;
                }

                _library.SetOfficialLocked(state.PuzzleId, r => r with
                {
                    Revoked = state.Action == WithdrawalAction.Revoke,
                    Retired = state.Action == WithdrawalAction.Retire,
                    LastNoticeSequence = state.Sequence,
                    NoticeRevision = state.Revision,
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