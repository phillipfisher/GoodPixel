using GoodPixel.Formats;
using GoodPixel.Formats.Packages;

namespace GoodPixel.Generator.Packages;

public sealed record ValidationSummary(int Total, int Valid, int Invalid, int Warnings);

public sealed record ValidationReport
{
    public required IReadOnlyList<PackageInfo> Packages { get; init; }

    /// <summary>Cross-file findings (duplicate UUIDs, conflicts with --against).</summary>
    public required IReadOnlyList<Diagnostic> CollectionErrors { get; init; }

    public required IReadOnlyList<Diagnostic> CollectionWarnings { get; init; }

    public required ValidationSummary Summary { get; init; }

    public bool Success => Summary.Invalid == 0 && CollectionErrors.Count == 0;
}

/// <summary>Validates one file or a directory of packages plus collection-level identity rules.</summary>
public static class PackageValidator
{
    /// <summary>Returns package files in deterministic ordinal order of their normalised relative path.</summary>
    public static IReadOnlyList<(string FullPath, string DisplayPath)> Enumerate(string path, bool recursive)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (File.Exists(path))
        {
            return [(Path.GetFullPath(path), Normalize(path))];
        }

        if (!Directory.Exists(path))
        {
            throw new GeneratorException(ErrorKind.InvalidOptions, "io.not_found", $"'{path}' does not exist.", path, "path");
        }

        var root = Path.GetFullPath(path);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = recursive,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
            MatchCasing = MatchCasing.CaseInsensitive,
            IgnoreInaccessible = false,
        };
        return Directory.EnumerateFiles(root, "*" + PuzzlePackage.FileExtension, options)
            .Where(f => !Path.GetFileName(f).StartsWith('.'))
            .Select(f => (f, Normalize(Path.GetRelativePath(root, f))))
            .OrderBy(t => t.Item2, StringComparer.Ordinal)
            .ToList();
    }

    public static ValidationReport Validate(string path, bool recursive, IReadOnlyList<string>? against = null, FormatLimits? limits = null, CancellationToken ct = default)
    {
        var files = Enumerate(path, recursive);
        var packages = new List<PackageInfo>(files.Count);
        foreach (var (full, display) in files)
        {
            ct.ThrowIfCancellationRequested();
            packages.Add(PackageInspector.InspectFile(full, limits, display));
        }

        var existing = new List<PackageInfo>();
        foreach (var dir in against ?? [])
        {
            foreach (var (full, display) in Enumerate(dir, recursive: true))
            {
                ct.ThrowIfCancellationRequested();
                existing.Add(PackageInspector.InspectFile(full, limits, Normalize(Path.Combine(dir, display))));
            }
        }

        return Build(packages, existing);
    }

    public static ValidationReport Build(IReadOnlyList<PackageInfo> packages, IReadOnlyList<PackageInfo> existing)
    {
        ArgumentNullException.ThrowIfNull(packages);
        ArgumentNullException.ThrowIfNull(existing);
        var errors = new List<Diagnostic>();
        var warnings = new List<Diagnostic>();
        CheckIdentities(packages, errors, warnings);

        var byId = existing.Where(p => p.Valid).GroupBy(p => p.PuzzleId!).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        foreach (var p in packages.Where(p => p.Valid))
        {
            if (!byId.TryGetValue(p.PuzzleId!, out var matches))
            {
                continue;
            }

            foreach (var m in matches)
            {
                if (m.Sha256 == p.Sha256)
                {
                    warnings.Add(Diagnostic.Warn("collection.already_present", $"{p.PuzzleId} is already present with identical bytes at {m.Path}.", p.Path));
                }
                else
                {
                    errors.Add(new Diagnostic
                    {
                        Code = "collection.uuid_conflict",
                        Message = $"Puzzle ID {p.PuzzleId} is already used by {m.Path} with different bytes.",
                        Path = p.Path,
                        Field = "manifest.json",
                        Remediation = "Published packages are immutable. Generate the corrected puzzle with a new UUID.",
                    });
                }
            }
        }

        var invalid = packages.Count(p => !p.Valid);
        var warnCount = packages.Sum(p => p.Warnings.Count) + warnings.Count;
        return new ValidationReport
        {
            Packages = packages,
            CollectionErrors = errors,
            CollectionWarnings = warnings,
            Summary = new ValidationSummary(packages.Count, packages.Count - invalid, invalid, warnCount),
        };
    }

    internal static void CheckIdentities(IReadOnlyList<PackageInfo> packages, List<Diagnostic> errors, List<Diagnostic> warnings)
    {
        foreach (var group in packages.Where(p => p.Valid).GroupBy(p => p.PuzzleId!, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            var list = group.ToList();
            var paths = string.Join(", ", list.Select(p => p.Path));
            if (list.Select(p => p.Sha256).Distinct(StringComparer.Ordinal).Count() == 1)
            {
                warnings.Add(Diagnostic.Warn("collection.duplicate_copy", $"Identical copies of {group.Key}: {paths}.", list[1].Path));
            }
            else
            {
                errors.Add(new Diagnostic
                {
                    Code = "collection.uuid_conflict",
                    Message = $"Puzzle ID {group.Key} is used by packages with different bytes: {paths}.",
                    Path = list[1].Path,
                    Field = "manifest.json",
                    Remediation = "Every package needs a unique UUID. Regenerate one of them with a new UUID.",
                });
            }
        }
    }

    internal static string Normalize(string path) => path.Replace('\\', '/');
}
