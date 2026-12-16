using GoodPixel.Core;
using GoodPixel.Core.Library;
using GoodPixel.Formats;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Progress;
using GoodPixel.Storage.Progress;

namespace GoodPixel.Storage.Library;

/// <summary>Read-only access to packages shipped inside the app bundle.</summary>
public interface IBundledContent
{
    IReadOnlyList<string> AssetNames { get; }

    Task<byte[]> ReadAsync(string assetName, CancellationToken ct = default);
}

public enum ImportStatus
{
    Added,
    AlreadyPresent,
    Conflict,
    Invalid,
    Revoked,
    TooLarge,
}

public sealed record ImportResult(ImportStatus Status, Guid? PuzzleId = null, FormatError? Error = null);

public sealed record StorageUsage(long Bundled, long Downloaded, long Personal, long Progress, long? AvailableDisk);

public sealed record OpenedPuzzle(PuzzlePackage Package, PaintBoard Board, ProgressState? State, ProgressLoadStatus LoadStatus);

/// <summary>
/// Central library facade: owns the derived index, immutable package files, progress generations and official
/// withdrawal state. All mutations are serialized; reads return immutable snapshots.
/// </summary>
public sealed class LibraryService : IDisposable
{
    private readonly StoragePaths _paths;
    private readonly IBundledContent _bundled;
    private readonly IWallClock _clock;
    private readonly ProgressStore _progress;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<Guid, PuzzlePackage> _bundledPackages = [];
    private readonly LinkedList<PuzzlePackage> _recent = new();
    private Dictionary<Guid, IndexEntry> _entries = [];
    private OfficialState _official = new();
    private bool _initialized;

    public LibraryService(StoragePaths paths, IBundledContent bundled, IWallClock? clock = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _bundled = bundled ?? throw new ArgumentNullException(nameof(bundled));
        _clock = clock ?? SystemClock.Instance;
        _progress = new ProgressStore(paths);
    }

    /// <summary>Raised after a committed change to the library or progress summaries.</summary>
    public event EventHandler? Changed;

    public StoragePaths Paths => _paths;

    public void Dispose() => _gate.Dispose();

    public ProgressStore Progress => _progress;

    public OfficialState Official => Volatile.Read(ref _official);

    public long PersonalPackageLimit { get; init; } = FormatLimits.Default.MaxPackageBytes;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            _paths.EnsureCreated();
            AtomicFile.TryDeleteDirectory(_paths.Temp);
            Directory.CreateDirectory(_paths.Temp);
            _official = OfficialStateCodec.Read(_paths.OfficialStateFile);
            var cached = (IndexCodec.Read(_paths.IndexFile) ?? []).ToDictionary(e => e.PuzzleId);
            var entries = new Dictionary<Guid, IndexEntry>();

            foreach (var name in _bundled.AssetNames)
            {
                try
                {
                    var pkg = PuzzlePackageReader.Read(await _bundled.ReadAsync(name, ct).ConfigureAwait(false));
                    _bundledPackages[pkg.PuzzleId] = pkg;
                    cached.TryGetValue(pkg.PuzzleId, out var old);
                    entries[pkg.PuzzleId] = Merge(FromPackage(pkg, PuzzleStorageSource.Bundled, name, old?.AddedAt), old);
                }
                catch (FormatValidationException)
                {
                    // A broken bundled asset is a build defect; skip it rather than crash.
                }
            }

            foreach (var source in new[] { PuzzleStorageSource.Downloaded, PuzzleStorageSource.Personal })
            {
                var dir = source == PuzzleStorageSource.Downloaded ? _paths.Downloaded : _paths.Personal;
                AtomicFile.CleanTemps(dir);
                foreach (var file in Directory.EnumerateFiles(dir, "*.goodpixel"))
                {
                    if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "D", out var id) || entries.ContainsKey(id))
                    {
                        continue;
                    }

                    var length = new FileInfo(file).Length;
                    if (cached.TryGetValue(id, out var old) && old.Source == source && old.PackageBytes == length)
                    {
                        entries[id] = old;
                        continue;
                    }

                    try
                    {
                        var pkg = PuzzlePackageReader.Read(await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false));
                        if (pkg.PuzzleId != id)
                        {
                            continue;
                        }

                        entries[id] = Merge(FromPackage(pkg, source, string.Empty, old?.AddedAt), null);
                    }
                    catch (FormatValidationException)
                    {
                    }
                }
            }

            // Progress for puzzles whose package is missing (e.g. removed download) stays on disk; summaries for
            // known puzzles are recomputed when absent or stale.
            foreach (var id in _progress.All())
            {
                if (entries.TryGetValue(id, out var e) && !e.HasProgress)
                {
                    entries[id] = await SummarizeAsync(e, ct).ConfigureAwait(false);
                }
            }

            foreach (var (id, e) in entries.ToList())
            {
                if (e.HasProgress && !_progress.Exists(id))
                {
                    entries[id] = e with { HasProgress = false, CorrectCount = 0, LastPlayed = null };
                }
            }

            // Removed downloads keep their progress: keep the cached row so the artwork can be re-downloaded later.
            foreach (var (id, old) in cached)
            {
                if (!entries.ContainsKey(id) && old.Source == PuzzleStorageSource.Downloaded && _progress.Exists(id) && !_official.IsRevoked(id))
                {
                    entries[id] = old with { PackageBytes = 0 };
                }
            }

            _entries = entries;
            SaveIndex();
            _initialized = true;
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<IndexEntry> Entries => Volatile.Read(ref _entries).Values.ToList();

    public IndexEntry? Find(Guid id) => Volatile.Read(ref _entries).GetValueOrDefault(id);

    /// <summary>True when the immutable package is available locally (false for removed downloads).</summary>
    public bool IsPackageAvailable(Guid id) => Find(id) is { } e && (e.Source != PuzzleStorageSource.Downloaded || e.PackageBytes > 0);

    public IReadOnlyList<LibraryItem> Items()
    {
        var official = Official;
        return Volatile.Read(ref _entries).Values.Where(e => !official.IsRevoked(e.PuzzleId)).Select(e => new LibraryItem
        {
            PuzzleId = e.PuzzleId,
            PackageHash = e.PackageHash,
            Title = e.Title,
            Category = e.Category,
            Tags = e.Tags,
            DatePublished = e.DatePublished,
            Width = e.Width,
            Height = e.Height,
            PlayableCount = e.PlayableCount,
            ColorCount = e.ColorCount,
            Source = e.ToPuzzleSource(),
            CorrectCount = e.CorrectCount,
            HasProgress = e.HasProgress,
            LastPlayed = e.LastPlayed,
            IsRetired = official.IsRetired(e.PuzzleId),
            AddedAt = e.AddedAt,
        }).ToList();
    }

    /// <summary>Discover lists official content (bundled + downloaded) that is available and not retired.</summary>
    public IReadOnlyList<LibraryItem> DiscoverItems() =>
        Items().Where(i => i.Source != PuzzleSource.Personal && !i.IsRetired && IsPackageAvailable(i.PuzzleId)).ToList();

    /// <summary>
    /// My Artwork lists every started puzzle (including retired ones) plus the player's own imports and creations,
    /// started or not; unstarted official puzzles never appear here.
    /// </summary>
    public IReadOnlyList<LibraryItem> ArtworkItems() => Items().Where(i => i.HasProgress || i.Source == PuzzleSource.Personal).ToList();

    public IReadOnlyList<LibraryItem> CreationItems() => Items().Where(i => i.Source == PuzzleSource.Personal).ToList();

    public async Task<PuzzlePackage> LoadPackageAsync(Guid id, CancellationToken ct = default)
    {
        if (_bundledPackages.TryGetValue(id, out var b))
        {
            return b;
        }

        lock (_recent)
        {
            foreach (var p in _recent)
            {
                if (p.PuzzleId == id)
                {
                    return p;
                }
            }
        }

        var entry = Find(id) ?? throw new KeyNotFoundException("Puzzle not found.");
        if (Official.IsRevoked(id))
        {
            throw new InvalidOperationException("This artwork is no longer available.");
        }

        var path = _paths.PackageFile(entry.Source, id);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Puzzle package is not stored on this device.", path);
        }

        var pkg = PuzzlePackageReader.Read(await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false));
        if (pkg.PuzzleId != id || pkg.Sha256 != entry.PackageHash)
        {
            throw new FormatValidationException(FormatError.HashMismatch, "Stored package does not match the library index.");
        }

        lock (_recent)
        {
            _recent.AddFirst(pkg);
            while (_recent.Count > 4)
            {
                _recent.RemoveLast();
            }
        }

        return pkg;
    }

    public async Task<OpenedPuzzle> OpenAsync(Guid id, CancellationToken ct = default)
    {
        var pkg = await LoadPackageAsync(id, ct).ConfigureAwait(false);
        var load = await Task.Run(() => _progress.Load(id, pkg.Image, pkg.Sha256), ct).ConfigureAwait(false);
        var board = load.Snapshot is { } s ? PaintBoard.FromPainted(pkg.Image, s.Painted) : new PaintBoard(pkg.Image);
        return new OpenedPuzzle(pkg, board, load.Snapshot?.State, load.Status);
    }

    /// <summary>Durably saves progress (serialized with all other mutations) and updates the summary.</summary>
    public async Task SaveProgressAsync(PuzzlePackage package, ProgressState state, int[] painted, int correctCount, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(state);
        var colored = ProgressCodec.WriteColored(package.Image, painted);
        await MutateAsync(() =>
        {
            _progress.Save(package.PuzzleId, state, colored);
            Update(package.PuzzleId, e => e with { HasProgress = true, CorrectCount = correctCount, LastPlayed = state.LastPlayed });
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Restart: progress becomes a clean (0 %) state but the artwork stays in My Artwork.</summary>
    public async Task RestartAsync(Guid id, CancellationToken ct = default)
    {
        var pkg = await LoadPackageAsync(id, ct).ConfigureAwait(false);
        var empty = new int[pkg.Image.Target.Length];
        Array.Fill(empty, PaintBoard.Unpainted);
        var state = new ProgressState { PuzzleId = id, PuzzleHash = pkg.Sha256, LastPlayed = _clock.UtcNow };
        await SaveProgressAsync(pkg, state, empty, 0, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Delete from My Artwork. Bundled/downloaded: progress only, source stays in Discover. Personal: package and
    /// progress (irreversible).
    /// </summary>
    public Task DeleteArtworkAsync(Guid id, CancellationToken ct = default) => MutateAsync(() =>
    {
        var e = Find(id);
        if (e is null)
        {
            return;
        }

        _progress.Delete(id);
        if (e.Source == PuzzleStorageSource.Personal)
        {
            AtomicFile.TryDelete(_paths.PackageFile(PuzzleStorageSource.Personal, id));
            Remove(id);
        }
        else if (e.Source == PuzzleStorageSource.Downloaded && e.PackageBytes == 0)
        {
            Remove(id);
        }
        else
        {
            Update(id, x => x with { HasProgress = false, CorrectCount = 0, LastPlayed = null });
        }
    }, ct);

    /// <summary>Clear Completed: removes progress for every completed puzzle; packages (including creations) remain.</summary>
    public Task<int> ClearCompletedAsync(CancellationToken ct = default) => MutateAsync(() =>
    {
        var count = 0;
        foreach (var e in Volatile.Read(ref _entries).Values.ToList())
        {
            if (e.HasProgress && e.CorrectCount >= e.PlayableCount)
            {
                _progress.Delete(e.PuzzleId);
                if (e.Source == PuzzleStorageSource.Downloaded && e.PackageBytes == 0)
                {
                    Remove(e.PuzzleId);
                }
                else
                {
                    Update(e.PuzzleId, x => x with { HasProgress = false, CorrectCount = 0, LastPlayed = null });
                }

                count++;
            }
        }

        return count;
    }, ct);

    /// <summary>Removes cached official downloads, keeping any progress. Returns bytes freed.</summary>
    public Task<long> RemoveDownloadsAsync(IEnumerable<Guid> ids, CancellationToken ct = default) => MutateAsync(() =>
    {
        long freed = 0;
        foreach (var id in ids)
        {
            if (Find(id) is not { Source: PuzzleStorageSource.Downloaded } e)
            {
                continue;
            }

            AtomicFile.TryDelete(_paths.PackageFile(PuzzleStorageSource.Downloaded, id));
            freed += e.PackageBytes;
            lock (_recent)
            {
                RemoveRecent(id);
            }

            if (_progress.Exists(id))
            {
                Update(id, x => x with { PackageBytes = 0 });
            }
            else
            {
                Remove(id);
            }
        }

        return freed;
    }, ct);

    /// <summary>Imports a user-supplied .goodpixel file as personal content.</summary>
    public async Task<ImportResult> ImportPackageAsync(byte[] bytes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.LongLength > PersonalPackageLimit)
        {
            return new ImportResult(ImportStatus.TooLarge);
        }

        PuzzlePackage pkg;
        try
        {
            pkg = await Task.Run(() => PuzzlePackageReader.Read(bytes), ct).ConfigureAwait(false);
        }
        catch (FormatValidationException ex)
        {
            return new ImportResult(ImportStatus.Invalid, Error: ex.Error);
        }

        return await MutateAsync(() => AddPackageLocked(pkg, PuzzleStorageSource.Personal), ct).ConfigureAwait(false);
    }

    /// <summary>Stores an already-validated personal package (photo creation).</summary>
    public Task<ImportResult> AddPersonalAsync(PuzzlePackage package, CancellationToken ct = default) =>
        MutateAsync(() => AddPackageLocked(package, PuzzleStorageSource.Personal), ct);

    /// <summary>Stores a verified official download. Caller is responsible for cryptographic verification.</summary>
    public Task<ImportResult> AddDownloadedAsync(PuzzlePackage package, string transactionId, byte[]? provenance, CancellationToken ct = default) =>
        MutateAsync(() =>
        {
            if (provenance is not null)
            {
                AtomicFile.WriteAllBytes(_paths.ProvenanceFile(transactionId), provenance);
            }

            var result = AddPackageLocked(package, PuzzleStorageSource.Downloaded);
            if (result.Status is ImportStatus.Added or ImportStatus.AlreadyPresent)
            {
                SetOfficialLocked(package.PuzzleId, r => r with { TransactionId = transactionId });
            }

            return result;
        }, ct);

    /// <summary>Revocation: delete the downloaded package and all player progress, and remember the revocation.</summary>
    public Task RevokeAsync(Guid id, long sequence, CancellationToken ct = default) => MutateAsync(() =>
    {
        var e = Find(id);
        if (e is { Source: PuzzleStorageSource.Personal })
        {
            return;
        }

        _progress.Delete(id);
        if (e is { Source: PuzzleStorageSource.Downloaded })
        {
            AtomicFile.TryDelete(_paths.PackageFile(PuzzleStorageSource.Downloaded, id));
            lock (_recent)
            {
                RemoveRecent(id);
            }

            Remove(id);
        }
        else if (e is not null)
        {
            Update(id, x => x with { HasProgress = false, CorrectCount = 0, LastPlayed = null });
        }

        SetOfficialLocked(id, r => r with { Revoked = true, Retired = false, LastNoticeSequence = sequence });
    }, ct);

    public Task SetRetiredAsync(Guid id, bool retired, long sequence, CancellationToken ct = default) => MutateAsync(() =>
    {
        if (Find(id) is { Source: PuzzleStorageSource.Personal })
        {
            return;
        }

        SetOfficialLocked(id, r => r with { Retired = retired, Revoked = retired && r.Revoked, LastNoticeSequence = sequence });
    }, ct);

    /// <summary>Reinstate after revocation: the puzzle may be downloaded again and starts fresh.</summary>
    public Task ReinstateAsync(Guid id, long sequence, CancellationToken ct = default) =>
        MutateAsync(() => SetOfficialLocked(id, r => r with { Revoked = false, Retired = false, LastNoticeSequence = sequence }), ct);

    public Task UpdateOfficialAsync(Func<OfficialState, OfficialState> change, CancellationToken ct = default) => MutateAsync(() =>
    {
        _official = change(_official);
        AtomicFile.WriteAllBytes(_paths.OfficialStateFile, OfficialStateCodec.Write(_official));
    }, ct);

    public long DownloadedBytes => Volatile.Read(ref _entries).Values.Where(e => e.Source == PuzzleStorageSource.Downloaded).Sum(e => e.PackageBytes);

    public bool FitsQuota(long additionalBytes, long? quota) => quota is null || DownloadedBytes + additionalBytes <= quota;

    public StorageUsage GetUsage()
    {
        var entries = Volatile.Read(ref _entries).Values;
        long? available = null;
        try
        {
            available = new DriveInfo(_paths.Root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
        }

        return new StorageUsage(
            _bundledPackages.Values.Sum(p => (long)p.Bytes.Length),
            entries.Where(e => e.Source == PuzzleStorageSource.Downloaded).Sum(e => e.PackageBytes),
            entries.Where(e => e.Source == PuzzleStorageSource.Personal).Sum(e => e.PackageBytes),
            AtomicFile.DirectorySize(_paths.Progress),
            available);
    }

    public string? PackageFilePath(Guid id) =>
        Find(id) is { Source: not PuzzleStorageSource.Bundled } e && File.Exists(_paths.PackageFile(e.Source, id)) ? _paths.PackageFile(e.Source, id) : null;

    internal async Task<T> MutateAsync<T>(Func<T> action, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        T result;
        try
        {
            result = await Task.Run(action, CancellationToken.None).ConfigureAwait(false);
            SaveIndex();
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return result;
    }

    internal Task MutateAsync(Action action, CancellationToken ct) => MutateAsync(() =>
    {
        action();
        return true;
    }, ct);

    internal ImportResult AddPackageLocked(PuzzlePackage pkg, PuzzleStorageSource source)
    {
        if (_official.IsRevoked(pkg.PuzzleId) && source == PuzzleStorageSource.Downloaded)
        {
            return new ImportResult(ImportStatus.Revoked, pkg.PuzzleId);
        }

        if (Find(pkg.PuzzleId) is { } existing)
        {
            var missingDownload = existing.Source == PuzzleStorageSource.Downloaded && existing.PackageBytes == 0;
            if (existing.PackageHash != pkg.Sha256)
            {
                return new ImportResult(ImportStatus.Conflict, pkg.PuzzleId);
            }

            if (!missingDownload)
            {
                return new ImportResult(ImportStatus.AlreadyPresent, pkg.PuzzleId);
            }

            source = PuzzleStorageSource.Downloaded;
        }

        AtomicFile.WriteAllBytes(_paths.PackageFile(source, pkg.PuzzleId), pkg.Bytes.Span);
        var old = Find(pkg.PuzzleId);
        var entry = FromPackage(pkg, source, string.Empty, _clock.UtcNow);
        Set(old is null ? entry : Merge(entry, old));
        return new ImportResult(ImportStatus.Added, pkg.PuzzleId);
    }

    internal void UpdateSummaryLocked(Guid id, bool hasProgress, int correct, DateTimeOffset? lastPlayed) =>
        Update(id, e => e with { HasProgress = hasProgress, CorrectCount = correct, LastPlayed = lastPlayed });

    internal void RemoveEntryLocked(Guid id) => Remove(id);

    internal PuzzlePackage? BundledPackage(Guid id) => _bundledPackages.GetValueOrDefault(id);

    internal void SetOfficialLocked(Guid id, Func<OfficialRecord, OfficialRecord> change)
    {
        var records = new Dictionary<Guid, OfficialRecord>(_official.Records);
        var current = records.GetValueOrDefault(id) ?? new OfficialRecord { PuzzleId = id };
        records[id] = change(current);
        _official = _official with { Records = records };
        AtomicFile.WriteAllBytes(_paths.OfficialStateFile, OfficialStateCodec.Write(_official));
    }

    private static IndexEntry FromPackage(PuzzlePackage pkg, PuzzleStorageSource source, string asset, DateTimeOffset? addedAt) => new()
    {
        PuzzleId = pkg.PuzzleId,
        PackageHash = pkg.Sha256,
        Source = source,
        AssetName = asset,
        Title = pkg.Metadata.Name,
        Category = pkg.Metadata.Category,
        Tags = pkg.Metadata.Tags,
        DatePublished = pkg.Metadata.DatePublished,
        Width = pkg.Image.Width,
        Height = pkg.Image.Height,
        PlayableCount = pkg.Image.PlayableCount,
        ColorCount = pkg.Image.UsedColorCount,
        PackageBytes = pkg.Bytes.Length,
        AddedAt = addedAt ?? DateTimeOffset.UnixEpoch,
    };

    private static IndexEntry Merge(IndexEntry fresh, IndexEntry? old) =>
        old is null || old.PackageHash != fresh.PackageHash
            ? fresh
            : fresh with { HasProgress = old.HasProgress, CorrectCount = old.CorrectCount, LastPlayed = old.LastPlayed, AddedAt = old.AddedAt };

    private async Task<IndexEntry> SummarizeAsync(IndexEntry e, CancellationToken ct)
    {
        try
        {
            PuzzlePackage pkg;
            if (e.Source == PuzzleStorageSource.Bundled)
            {
                pkg = _bundledPackages[e.PuzzleId];
            }
            else
            {
                pkg = PuzzlePackageReader.Read(await File.ReadAllBytesAsync(_paths.PackageFile(e.Source, e.PuzzleId), ct).ConfigureAwait(false));
            }

            var load = _progress.Load(e.PuzzleId, pkg.Image, pkg.Sha256);
            if (load.Snapshot is not { } s)
            {
                return e;
            }

            var board = PaintBoard.FromPainted(pkg.Image, s.Painted);
            return e with { HasProgress = true, CorrectCount = board.CorrectCount, LastPlayed = s.State.LastPlayed };
        }
        catch (Exception ex) when (ex is FormatValidationException or IOException or KeyNotFoundException or ArgumentException)
        {
            return e;
        }
    }

    private void Update(Guid id, Func<IndexEntry, IndexEntry> change)
    {
        if (Find(id) is { } e)
        {
            Set(change(e));
        }
    }

    private void Set(IndexEntry e)
    {
        var copy = new Dictionary<Guid, IndexEntry>(_entries) { [e.PuzzleId] = e };
        Volatile.Write(ref _entries, copy);
    }

    private void Remove(Guid id)
    {
        var copy = new Dictionary<Guid, IndexEntry>(_entries);
        copy.Remove(id);
        Volatile.Write(ref _entries, copy);
        lock (_recent)
        {
            RemoveRecent(id);
        }
    }

    private void RemoveRecent(Guid id)
    {
        for (var node = _recent.First; node is not null; node = node.Next)
        {
            if (node.Value.PuzzleId == id)
            {
                _recent.Remove(node);
                return;
            }
        }
    }

    private void SaveIndex() => AtomicFile.WriteAllBytes(_paths.IndexFile, IndexCodec.Write(_entries.Values));
}
