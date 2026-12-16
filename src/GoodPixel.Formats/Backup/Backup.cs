using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using GoodPixel.Formats.Json;
using GoodPixel.Formats.Zip;

namespace GoodPixel.Formats.Backup;

public enum BackupSource
{
    Bundled,
    Downloaded,
    Personal,
}

/// <summary>One puzzle described by a backup. Bundled (and removed official) packages may be omitted.</summary>
public sealed record BackupPuzzle
{
    public required Guid PuzzleId { get; init; }

    public required string PackageHash { get; init; }

    public required BackupSource Source { get; init; }

    public bool HasPackage { get; init; }

    public bool HasProgress { get; init; }

    /// <summary>Arweave transaction ID for downloaded content (verification material in provenance/).</summary>
    public string? TransactionId { get; init; }
}

public sealed record BackupFileEntry(string Path, long Size, string Sha256);

public sealed record BackupManifest
{
    public const string CurrentVersion = "1.0";

    public string FormatVersion { get; init; } = CurrentVersion;

    public required string AppVersion { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public bool HasSettings { get; init; }

    public IReadOnlyList<BackupPuzzle> Puzzles { get; init; } = [];

    public IReadOnlyList<BackupFileEntry> Files { get; init; } = [];
}

/// <summary>Paths used inside a .goodpixelbackup archive. No absolute or device paths are ever stored.</summary>
public static partial class BackupPaths
{
    public const string FileExtension = ".goodpixelbackup";
    public const string Manifest = "backup.json";
    public const string Settings = "settings.json";

    public static string Package(Guid id) => $"puzzles/{StrictJson.FormatUuid(id)}.goodpixel";

    public static string ProgressState(Guid id) => $"progress/{StrictJson.FormatUuid(id)}/state.json";

    public static string ProgressColored(Guid id) => $"progress/{StrictJson.FormatUuid(id)}/colored.png";

    public static string Provenance(string txId) => $"provenance/{txId}.json";

    public static string ContentEvent(string txId) => $"content-events/{txId}.json";

    public static bool IsAllowed(string path) => path == Settings || AllowedPattern().IsMatch(path);

    [GeneratedRegex(@"^(puzzles/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\.goodpixel|progress/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/(state\.json|colored\.png)|(provenance|content-events)/[A-Za-z0-9_-]{43}\.json)$", RegexOptions.CultureInvariant)]
    private static partial Regex AllowedPattern();
}

/// <summary>Streams a backup archive. Call <see cref="Add"/> for each file, then <see cref="Complete"/>.</summary>
public sealed class BackupWriter : IDisposable
{
    private readonly DeterministicZipWriter _zip;
    private readonly List<BackupFileEntry> _files = [];
    private bool _completed;

    public BackupWriter(Stream output)
    {
        _zip = new DeterministicZipWriter(output);
    }

    public long TotalBytes { get; private set; }

    public void Add(string path, ReadOnlySpan<byte> content)
    {
        if (!BackupPaths.IsAllowed(path))
        {
            throw new ArgumentException($"Path '{path}' is not allowed in a backup.", nameof(path));
        }

        _zip.Add(path, content);
        _files.Add(new BackupFileEntry(path, content.Length, Convert.ToHexStringLower(SHA256.HashData(content))));
        TotalBytes += content.Length;
    }

    public void Complete(BackupManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ObjectDisposedException.ThrowIf(_completed, this);
        var full = manifest with { Files = _files.ToArray(), HasSettings = _files.Any(f => f.Path == BackupPaths.Settings) };
        _zip.Add(BackupPaths.Manifest, BackupManifestCodec.Write(full));
        _zip.Finish();
        _completed = true;
    }

    public void Dispose()
    {
        // An incomplete archive is intentionally left without a manifest, so it can never be restored.
        if (_completed)
        {
            _zip.Dispose();
        }
    }
}

public static class BackupManifestCodec
{
    public static byte[] Write(BackupManifest m)
    {
        ArgumentNullException.ThrowIfNull(m);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("formatVersion", m.FormatVersion);
            w.WriteString("appVersion", m.AppVersion);
            w.WriteString("createdAt", StrictJson.FormatUtcInstant(m.CreatedAt));
            w.WriteBoolean("hasSettings", m.HasSettings);
            w.WriteStartArray("puzzles");
            foreach (var p in m.Puzzles)
            {
                w.WriteStartObject();
                w.WriteString("puzzleId", StrictJson.FormatUuid(p.PuzzleId));
                w.WriteString("packageHash", p.PackageHash);
                w.WriteString("source", p.Source.ToString().ToLowerInvariant());
                w.WriteBoolean("hasPackage", p.HasPackage);
                w.WriteBoolean("hasProgress", p.HasProgress);
                if (p.TransactionId is not null)
                {
                    w.WriteString("transactionId", p.TransactionId);
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteStartArray("files");
            foreach (var f in m.Files)
            {
                w.WriteStartObject();
                w.WriteString("path", f.Path);
                w.WriteNumber("size", f.Size);
                w.WriteString("sha256", f.Sha256);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return ms.ToArray();
    }

    public static BackupManifest Read(byte[] json, FormatLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        using var doc = StrictJson.Parse(json, limits.MaxJsonBytes * 16);
        var root = doc.RootElement;
        var (major, _) = StrictJson.ParseVersion(root.RequiredString("formatVersion"));
        if (major != 1)
        {
            throw Invalid("Unsupported backup version.", FormatError.UnsupportedVersion);
        }

        var puzzles = new List<BackupPuzzle>();
        var ids = new HashSet<Guid>();
        foreach (var p in root.Required("puzzles", JsonValueKind.Array).EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.Object)
            {
                throw Invalid("Invalid puzzle entry.");
            }

            var id = StrictJson.ParseUuid(p.RequiredString("puzzleId"));
            if (!ids.Add(id))
            {
                throw Invalid("Duplicate puzzle in backup.");
            }

            var hash = p.RequiredString("packageHash");
            if (!IsSha256(hash))
            {
                throw Invalid("Invalid package hash.");
            }

            var source = p.RequiredString("source") switch
            {
                "bundled" => BackupSource.Bundled,
                "downloaded" => BackupSource.Downloaded,
                "personal" => BackupSource.Personal,
                _ => throw Invalid("Unknown puzzle source."),
            };
            var tx = p.OptionalString("transactionId");
            if (tx is not null && !Regex.IsMatch(tx, "^[A-Za-z0-9_-]{43}$", RegexOptions.CultureInvariant))
            {
                throw Invalid("Invalid transaction ID.");
            }

            puzzles.Add(new BackupPuzzle
            {
                PuzzleId = id,
                PackageHash = hash,
                Source = source,
                HasPackage = p.RequiredBool("hasPackage"),
                HasProgress = p.RequiredBool("hasProgress"),
                TransactionId = tx,
            });
        }

        var files = new List<BackupFileEntry>();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in root.Required("files", JsonValueKind.Array).EnumerateArray())
        {
            if (f.ValueKind != JsonValueKind.Object)
            {
                throw Invalid("Invalid file entry.");
            }

            var path = f.RequiredString("path");
            var size = f.RequiredInteger("size");
            var sha = f.RequiredString("sha256");
            if (!BackupPaths.IsAllowed(path) || !paths.Add(path) || size < 0 || !IsSha256(sha))
            {
                throw Invalid("Invalid file entry.");
            }

            files.Add(new BackupFileEntry(path, size, sha));
        }

        return new BackupManifest
        {
            FormatVersion = root.RequiredString("formatVersion"),
            AppVersion = root.RequiredString("appVersion"),
            CreatedAt = StrictJson.ParseUtcDate(root.RequiredString("createdAt"), out _),
            HasSettings = root.RequiredBool("hasSettings"),
            Puzzles = puzzles,
            Files = files,
        };
    }

    internal static bool IsSha256(string s) => s.Length == 64 && s.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    internal static FormatValidationException Invalid(string message, FormatError error = FormatError.BackupInvalid) => new(error, message);
}

/// <summary>
/// Opens and structurally validates a backup: the manifest must list exactly the archive's entries with matching
/// sizes, and every read is checked against its declared SHA-256. Content files are then validated by their own
/// parsers by the restore service; nothing in the manifest is trusted on its own.
/// </summary>
public sealed class BackupReader
{
    private readonly SafeZipReader _zip;
    private readonly Dictionary<string, (ZipEntryInfo Zip, BackupFileEntry File)> _entries;
    private readonly FormatLimits _limits;

    private BackupReader(SafeZipReader zip, BackupManifest manifest, Dictionary<string, (ZipEntryInfo, BackupFileEntry)> entries, FormatLimits limits)
    {
        _zip = zip;
        Manifest = manifest;
        _entries = entries;
        _limits = limits;
    }

    public BackupManifest Manifest { get; }

    public long TotalUncompressedBytes => _entries.Values.Sum(e => e.File.Size);

    public static BackupReader Open(Stream stream, FormatLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        limits ??= FormatLimits.Default;
        if (stream.Length > limits.MaxBackupBytes)
        {
            throw new FormatValidationException(FormatError.ZipTooLarge, "Backup is too large.");
        }

        var zip = SafeZipReader.Open(stream, limits.MaxBackupEntries);
        var manifestEntry = zip.Entries.FirstOrDefault(e => e.Name == BackupPaths.Manifest)
            ?? throw BackupManifestCodec.Invalid("Backup manifest missing.");
        var manifest = BackupManifestCodec.Read(zip.ReadEntry(manifestEntry, limits.MaxJsonBytes * 16), limits);

        var byName = zip.Entries.Where(e => e.Name != BackupPaths.Manifest).ToDictionary(e => e.Name, StringComparer.Ordinal);
        if (byName.Count != manifest.Files.Count)
        {
            throw BackupManifestCodec.Invalid("Backup entries do not match the manifest.");
        }

        long total = 0;
        var entries = new Dictionary<string, (ZipEntryInfo, BackupFileEntry)>(StringComparer.Ordinal);
        foreach (var f in manifest.Files)
        {
            if (!byName.TryGetValue(f.Path, out var z) || z.UncompressedSize != f.Size)
            {
                throw BackupManifestCodec.Invalid("Backup entries do not match the manifest.");
            }

            total += f.Size;
            if (total > limits.MaxBackupBytes * 4)
            {
                throw new FormatValidationException(FormatError.ZipTooLarge, "Backup expands beyond the safe limit.");
            }

            entries[f.Path] = (z, f);
        }

        foreach (var p in manifest.Puzzles)
        {
            if (p.HasPackage != entries.ContainsKey(BackupPaths.Package(p.PuzzleId)))
            {
                throw BackupManifestCodec.Invalid("Puzzle package listing is inconsistent.");
            }

            var hasState = entries.ContainsKey(BackupPaths.ProgressState(p.PuzzleId));
            var hasColored = entries.ContainsKey(BackupPaths.ProgressColored(p.PuzzleId));
            if (p.HasProgress != hasState || hasState != hasColored)
            {
                throw BackupManifestCodec.Invalid("Progress listing is inconsistent.");
            }

            if (!p.HasPackage && p.Source == BackupSource.Personal)
            {
                throw BackupManifestCodec.Invalid("Personal puzzles must include their package.");
            }
        }

        return new BackupReader(zip, manifest, entries, limits);
    }

    public bool Contains(string path) => _entries.ContainsKey(path);

    public IEnumerable<string> Paths => _entries.Keys;

    /// <summary>Reads an entry, verifying its SHA-256 against the manifest.</summary>
    public byte[] Read(string path)
    {
        if (!_entries.TryGetValue(path, out var e))
        {
            throw BackupManifestCodec.Invalid($"Backup entry '{path}' missing.");
        }

        var max = path.EndsWith(".json", StringComparison.Ordinal) ? _limits.MaxJsonBytes : _limits.MaxPackageBytes;
        var bytes = _zip.ReadEntry(e.Zip, max, _limits.SuspiciousCompressionRatio);
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != e.File.Sha256)
        {
            throw new FormatValidationException(FormatError.HashMismatch, $"Backup entry '{path}' is corrupted.");
        }

        return bytes;
    }
}
