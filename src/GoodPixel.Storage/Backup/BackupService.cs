using GoodPixel.Core;
using GoodPixel.Formats;
using GoodPixel.Formats.Backup;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Progress;
using GoodPixel.Storage.Library;
using GoodPixel.Storage.Progress;
using GoodPixel.Storage.Settings;

namespace GoodPixel.Storage.Backup;

/// <summary>Independently authenticates official content found in a backup (Arweave provenance).</summary>
public interface IProvenanceVerifier
{
    /// <summary>Returns true only if <paramref name="provenance"/> cryptographically proves the package is official.</summary>
    bool Verify(PuzzlePackage package, string transactionId, byte[] provenance);
}

public enum RestoreDecision
{
    /// <summary>Puzzle is new to this device and will be added (with its progress if any).</summary>
    Add,

    /// <summary>Incoming progress has more correct pixels (or same and newer) and will replace local progress.</summary>
    UseIncomingProgress,

    /// <summary>Local is at least as good; nothing changes.</summary>
    KeepLocal,

    /// <summary>Same ID but different package hash: local kept untouched, reported.</summary>
    Conflict,

    /// <summary>Could not be restored (invalid, revoked, unverifiable or unavailable).</summary>
    Skipped,
}

public enum RestoreSkipReason
{
    None,
    InvalidPackage,
    InvalidProgress,
    Revoked,
    UnverifiedOfficial,
    PackageUnavailable,
}

public sealed record RestoreItem(Guid PuzzleId, string Title, RestoreDecision Decision, RestoreSkipReason Reason = RestoreSkipReason.None, int IncomingCorrect = 0, int LocalCorrect = 0);

public sealed class RestorePlan
{
    internal RestorePlan(BackupReader reader, IReadOnlyList<RestoreItem> items, AppSettings? settings, long bytesNeeded, long? available)
    {
        Reader = reader;
        Items = items;
        Settings = settings;
        BytesNeeded = bytesNeeded;
        AvailableBytes = available;
    }

    internal BackupReader Reader { get; }

    public BackupManifest Manifest => Reader.Manifest;

    public IReadOnlyList<RestoreItem> Items { get; }

    /// <summary>Settings contained in the backup, if any (applied only when the user leaves the option checked).</summary>
    public AppSettings? Settings { get; }

    public long BytesNeeded { get; }

    public long? AvailableBytes { get; }

    public bool HasEnoughSpace => AvailableBytes is null || AvailableBytes >= BytesNeeded;

    public int Count(RestoreDecision d) => Items.Count(i => i.Decision == d);
}

public sealed record RestoreSummary(int Added, int ProgressRestored, int KeptLocal, int Conflicts, int Skipped, bool SettingsApplied);

/// <summary>Portable offline backup export and staged, rollback-safe merge restore.</summary>
public sealed class BackupService
{
    private readonly LibraryService _library;
    private readonly SettingsStore _settings;
    private readonly IProvenanceVerifier? _verifier;
    private readonly IWallClock _clock;
    private readonly string _appVersion;

    public BackupService(LibraryService library, SettingsStore settings, string appVersion, IProvenanceVerifier? verifier = null, IWallClock? clock = null)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _appVersion = appVersion;
        _verifier = verifier;
        _clock = clock ?? SystemClock.Instance;
    }

    public static string SuggestedFileName(DateTimeOffset now) =>
        $"GoodPixel-Backup-{now.UtcDateTime:yyyy-MM-dd}{BackupPaths.FileExtension}";

    /// <summary>Writes a consistent snapshot (taken while library mutations are paused) to <paramref name="destination"/>.</summary>
    public Task<int> ExportAsync(Stream destination, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        return _library.MutateAsync(() =>
        {
            var puzzles = new List<BackupPuzzle>();
            using var writer = new BackupWriter(destination);
            writer.Add(BackupPaths.Settings, SettingsCodec.Write(_settings.Current));
            foreach (var e in _library.Entries.OrderBy(e => e.PuzzleId))
            {
                ct.ThrowIfCancellationRequested();
                if (_library.Official.IsRevoked(e.PuzzleId))
                {
                    continue;
                }

                var includePackage = e.Source != PuzzleStorageSource.Bundled && e.PackageBytes > 0;
                if (!includePackage && !e.HasProgress)
                {
                    continue;
                }

                PuzzlePackage? pkg = null;
                if (includePackage)
                {
                    var path = _library.Paths.PackageFile(e.Source, e.PuzzleId);
                    pkg = PuzzlePackageReader.Read(File.ReadAllBytes(path));
                    writer.Add(BackupPaths.Package(e.PuzzleId), pkg.Bytes.Span);
                }
                else
                {
                    pkg = _library.BundledPackage(e.PuzzleId);
                }

                string? tx = null;
                if (e.Source == PuzzleStorageSource.Downloaded && _library.Official.Records.TryGetValue(e.PuzzleId, out var rec) && rec.TransactionId is { } t)
                {
                    tx = t;
                    var prov = _library.Paths.ProvenanceFile(t);
                    if (includePackage && File.Exists(prov))
                    {
                        writer.Add(BackupPaths.Provenance(t), File.ReadAllBytes(prov));
                    }
                }

                var hasProgress = false;
                if (e.HasProgress && pkg is not null && _library.Progress.ReadRaw(e.PuzzleId, pkg.Image, e.PackageHash) is { } raw)
                {
                    writer.Add(BackupPaths.ProgressState(e.PuzzleId), raw.State);
                    writer.Add(BackupPaths.ProgressColored(e.PuzzleId), raw.Colored);
                    hasProgress = true;
                }

                if (!includePackage && !hasProgress)
                {
                    continue;
                }

                puzzles.Add(new BackupPuzzle
                {
                    PuzzleId = e.PuzzleId,
                    PackageHash = e.PackageHash,
                    Source = e.Source switch
                    {
                        PuzzleStorageSource.Downloaded => BackupSource.Downloaded,
                        PuzzleStorageSource.Personal => BackupSource.Personal,
                        _ => BackupSource.Bundled,
                    },
                    HasPackage = includePackage,
                    HasProgress = hasProgress,
                    TransactionId = tx,
                });
            }

            writer.Complete(new BackupManifest { AppVersion = _appVersion, CreatedAt = _clock.UtcNow, HasSettings = true, Puzzles = puzzles });
            return puzzles.Count;
        }, ct);
    }

    /// <summary>
    /// Validates the whole backup and computes the merge plan without changing anything. Keep
    /// <paramref name="source"/> open until <see cref="ApplyAsync"/> completes.
    /// </summary>
    public async Task<RestorePlan> PreviewAsync(Stream source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        return await Task.Run(() =>
        {
            var reader = BackupReader.Open(source);
            var items = new List<RestoreItem>();
            long needed = 0;
            foreach (var p in reader.Manifest.Puzzles)
            {
                ct.ThrowIfCancellationRequested();
                var (item, bytes) = Evaluate(reader, p);
                items.Add(item);
                needed += bytes;
            }

            AppSettings? settings = null;
            if (reader.Contains(BackupPaths.Settings))
            {
                try
                {
                    settings = SettingsCodec.Read(reader.Read(BackupPaths.Settings));
                }
                catch (FormatValidationException)
                {
                }
            }

            return new RestorePlan(reader, items, settings, needed, _library.GetUsage().AvailableDisk);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Applies a plan. Every change is recorded; if anything fails (or is cancelled) the device is rolled back to
    /// its previous state before the exception propagates.
    /// </summary>
    public async Task<RestoreSummary> ApplyAsync(RestorePlan plan, bool applySettings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.HasEnoughSpace)
        {
            throw new IOException("Not enough free space to restore this backup.");
        }

        var summary = await _library.MutateAsync(() =>
        {
            var addedPackages = new List<(PuzzleStorageSource Source, Guid Id)>();
            var progressBackups = new List<(Guid Id, (byte[] State, byte[] Colored)? Previous, PuzzleImage Image, string Hash)>();
            var added = 0;
            var restored = 0;

            // Re-evaluate under the gate so play that happened after the preview is never overwritten.
            var items = plan.Manifest.Puzzles.Select(p => Evaluate(plan.Reader, p).Item).ToList();
            try
            {
                foreach (var item in items)
                {
                    ct.ThrowIfCancellationRequested();
                    if (item.Decision is not (RestoreDecision.Add or RestoreDecision.UseIncomingProgress))
                    {
                        continue;
                    }

                    var p = plan.Manifest.Puzzles.First(x => x.PuzzleId == item.PuzzleId);
                    PuzzlePackage pkg;
                    if (item.Decision == RestoreDecision.Add && p.HasPackage)
                    {
                        pkg = PuzzlePackageReader.Read(plan.Reader.Read(BackupPaths.Package(p.PuzzleId)));
                        if (pkg.Sha256 != p.PackageHash || pkg.PuzzleId != p.PuzzleId)
                        {
                            throw new FormatValidationException(FormatError.HashMismatch, "Backup changed during restore.");
                        }

                        var source = p.Source == BackupSource.Downloaded ? PuzzleStorageSource.Downloaded : PuzzleStorageSource.Personal;
                        if (source == PuzzleStorageSource.Downloaded && p.TransactionId is { } tx)
                        {
                            var prov = plan.Reader.Read(BackupPaths.Provenance(tx));
                            AtomicFile.WriteAllBytes(_library.Paths.ProvenanceFile(tx), prov);
                            _library.SetOfficialLocked(pkg.PuzzleId, r => r with { TransactionId = tx });
                        }

                        var r = _library.AddPackageLocked(pkg, source);
                        if (r.Status == ImportStatus.Added)
                        {
                            addedPackages.Add((source, pkg.PuzzleId));
                            added++;
                        }
                    }
                    else
                    {
                        pkg = LocalPackage(p.PuzzleId) ?? throw new InvalidOperationException("Local package disappeared during restore.");
                    }

                    if (p.HasProgress && item.Decision is RestoreDecision.Add or RestoreDecision.UseIncomingProgress)
                    {
                        var state = plan.Reader.Read(BackupPaths.ProgressState(p.PuzzleId));
                        var colored = plan.Reader.Read(BackupPaths.ProgressColored(p.PuzzleId));
                        var snap = ProgressStore.Parse(state, colored, p.PuzzleId, pkg.Image, pkg.Sha256)
                            ?? throw new FormatValidationException(FormatError.ProgressMismatch, "Backup progress changed during restore.");
                        progressBackups.Add((p.PuzzleId, _library.Progress.ReadRaw(p.PuzzleId, pkg.Image, pkg.Sha256), pkg.Image, pkg.Sha256));
                        _library.Progress.Save(p.PuzzleId, snap.State, colored);
                        var board = PaintBoard.FromPainted(pkg.Image, snap.Painted);
                        _library.UpdateSummaryLocked(p.PuzzleId, true, board.CorrectCount, snap.State.LastPlayed);
                        if (item.Decision == RestoreDecision.UseIncomingProgress || !p.HasPackage)
                        {
                            restored++;
                        }
                    }
                }
            }
            catch
            {
                Rollback(addedPackages, progressBackups);
                throw;
            }

            return new RestoreSummary(
                added,
                restored,
                items.Count(i => i.Decision == RestoreDecision.KeepLocal),
                items.Count(i => i.Decision == RestoreDecision.Conflict),
                items.Count(i => i.Decision == RestoreDecision.Skipped),
                false);
        }, ct).ConfigureAwait(false);

        if (applySettings && plan.Settings is { } s)
        {
            _settings.Update(_ => s);
            summary = summary with { SettingsApplied = true };
        }

        return summary;
    }

    private void Rollback(List<(PuzzleStorageSource Source, Guid Id)> packages, List<(Guid Id, (byte[] State, byte[] Colored)? Previous, PuzzleImage Image, string Hash)> progress)
    {
        for (var i = progress.Count - 1; i >= 0; i--)
        {
            var (id, previous, image, hash) = progress[i];
            try
            {
                if (previous is { } prev && ProgressStore.Parse(prev.State, prev.Colored, id, image, hash) is { } snap)
                {
                    _library.Progress.Save(id, snap.State, prev.Colored);
                    _library.UpdateSummaryLocked(id, true, PaintBoard.FromPainted(image, snap.Painted).CorrectCount, snap.State.LastPlayed);
                }
                else
                {
                    _library.Progress.Delete(id);
                    _library.UpdateSummaryLocked(id, false, 0, null);
                }
            }
            catch (IOException)
            {
            }
        }

        foreach (var (source, id) in packages)
        {
            AtomicFile.TryDelete(_library.Paths.PackageFile(source, id));
            _library.RemoveEntryLocked(id);
        }
    }

    private PuzzlePackage? LocalPackage(Guid id)
    {
        if (_library.BundledPackage(id) is { } b)
        {
            return b;
        }

        if (_library.Find(id) is { } e && e.Source != PuzzleStorageSource.Bundled)
        {
            var path = _library.Paths.PackageFile(e.Source, id);
            if (File.Exists(path))
            {
                try
                {
                    return PuzzlePackageReader.Read(File.ReadAllBytes(path));
                }
                catch (FormatValidationException)
                {
                    return null;
                }
            }
        }

        return null;
    }

    private (RestoreItem Item, long Bytes) Evaluate(BackupReader reader, BackupPuzzle p)
    {
        var local = _library.Find(p.PuzzleId);
        var title = local?.Title ?? string.Empty;
        if (_library.Official.IsRevoked(p.PuzzleId) && p.Source != BackupSource.Personal)
        {
            return (new RestoreItem(p.PuzzleId, title, RestoreDecision.Skipped, RestoreSkipReason.Revoked), 0);
        }

        if (local is not null && local.PackageHash != p.PackageHash)
        {
            return (new RestoreItem(p.PuzzleId, title, RestoreDecision.Conflict), 0);
        }

        long bytes = 0;
        PuzzlePackage? pkg = LocalPackage(p.PuzzleId);
        if (pkg is null)
        {
            if (!p.HasPackage)
            {
                return (new RestoreItem(p.PuzzleId, title, RestoreDecision.Skipped, RestoreSkipReason.PackageUnavailable), 0);
            }

            try
            {
                pkg = PuzzlePackageReader.Read(reader.Read(BackupPaths.Package(p.PuzzleId)));
            }
            catch (FormatValidationException)
            {
                return (new RestoreItem(p.PuzzleId, title, RestoreDecision.Skipped, RestoreSkipReason.InvalidPackage), 0);
            }

            if (pkg.PuzzleId != p.PuzzleId || pkg.Sha256 != p.PackageHash)
            {
                return (new RestoreItem(p.PuzzleId, title, RestoreDecision.Skipped, RestoreSkipReason.InvalidPackage), 0);
            }

            title = pkg.Metadata.Name;
            if (p.Source == BackupSource.Bundled)
            {
                // A "bundled" puzzle this app doesn't ship cannot be trusted as official.
                return (new RestoreItem(p.PuzzleId, title, RestoreDecision.Skipped, RestoreSkipReason.PackageUnavailable), 0);
            }

            if (p.Source == BackupSource.Downloaded)
            {
                var ok = p.TransactionId is { } tx && reader.Contains(BackupPaths.Provenance(tx)) && _verifier is not null
                    && SafeVerify(pkg, tx, reader.Read(BackupPaths.Provenance(tx)));
                if (!ok)
                {
                    return (new RestoreItem(p.PuzzleId, title, RestoreDecision.Skipped, RestoreSkipReason.UnverifiedOfficial), 0);
                }
            }

            bytes += pkg.Bytes.Length;
        }
        else
        {
            title = pkg.Metadata.Name;
        }

        var localCorrect = local is { HasProgress: true } ? local.CorrectCount : -1;
        if (!p.HasProgress)
        {
            return local is null
                ? (new RestoreItem(p.PuzzleId, title, RestoreDecision.Add), bytes)
                : (new RestoreItem(p.PuzzleId, title, RestoreDecision.KeepLocal, LocalCorrect: Math.Max(0, localCorrect)), 0);
        }

        var snap = ProgressStore.Parse(reader.Read(BackupPaths.ProgressState(p.PuzzleId)), reader.Read(BackupPaths.ProgressColored(p.PuzzleId)), p.PuzzleId, pkg.Image, pkg.Sha256);
        if (snap is null)
        {
            return (new RestoreItem(p.PuzzleId, title, RestoreDecision.Skipped, RestoreSkipReason.InvalidProgress), 0);
        }

        var incoming = PaintBoard.FromPainted(pkg.Image, snap.Painted).CorrectCount;
        bytes += 64 * 1024;
        if (local is null)
        {
            return (new RestoreItem(p.PuzzleId, title, RestoreDecision.Add, IncomingCorrect: incoming), bytes);
        }

        // Compare real computed counts; on a tie the newer lastPlayed wins; an exact tie keeps local.
        var localSnap = localCorrect >= 0 ? _library.Progress.Load(p.PuzzleId, pkg.Image, pkg.Sha256).Snapshot : null;
        var actualLocal = localSnap is null ? -1 : PaintBoard.FromPainted(pkg.Image, localSnap.Painted).CorrectCount;
        var useIncoming = incoming > actualLocal
            || (incoming == actualLocal && localSnap is not null && snap.State.LastPlayed > localSnap.State.LastPlayed);
        return useIncoming
            ? (new RestoreItem(p.PuzzleId, title, RestoreDecision.UseIncomingProgress, IncomingCorrect: incoming, LocalCorrect: Math.Max(0, actualLocal)), bytes)
            : (new RestoreItem(p.PuzzleId, title, RestoreDecision.KeepLocal, IncomingCorrect: incoming, LocalCorrect: Math.Max(0, actualLocal)), 0);
    }

    private bool SafeVerify(PuzzlePackage pkg, string tx, byte[] provenance)
    {
        try
        {
            return _verifier!.Verify(pkg, tx, provenance);
        }
        catch (Exception ex) when (ex is FormatValidationException or ArgumentException or FormatException or System.Text.Json.JsonException)
        {
            return false;
        }
    }
}
