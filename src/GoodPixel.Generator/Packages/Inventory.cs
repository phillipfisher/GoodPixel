using System.Globalization;
using System.Numerics;
using System.Text;

namespace GoodPixel.Generator.Packages;

public sealed record CountEntry(string Key, int Count);

public sealed record InventorySummary
{
    public required int Total { get; init; }

    public required int Valid { get; init; }

    public required int Invalid { get; init; }

    public required long TotalBytes { get; init; }

    public required IReadOnlyList<CountEntry> ByCategory { get; init; }

    public required IReadOnlyList<CountEntry> ByDifficulty { get; init; }

    public required IReadOnlyList<CountEntry> ByTag { get; init; }
}

public sealed record InventoryReport(IReadOnlyList<PackageInfo> Packages, InventorySummary Summary);

/// <summary>Local, derived inventory of package files. There is no maintained central catalog.</summary>
public static class Inventory
{
    public static InventoryReport Build(string path, bool recursive, CancellationToken ct = default)
    {
        var packages = new List<PackageInfo>();
        foreach (var (full, display) in PackageValidator.Enumerate(path, recursive))
        {
            ct.ThrowIfCancellationRequested();
            packages.Add(PackageInspector.InspectFile(full, displayPath: display));
        }

        return Summarize(packages);
    }

    public static InventoryReport Summarize(IReadOnlyList<PackageInfo> packages)
    {
        ArgumentNullException.ThrowIfNull(packages);
        var valid = packages.Where(p => p.Valid).ToList();
        static List<CountEntry> Count(IEnumerable<string> keys) => keys
            .GroupBy(k => k, StringComparer.Ordinal)
            .Select(g => new CountEntry(g.Key, g.Count()))
            .OrderByDescending(e => e.Count)
            .ThenBy(e => e.Key, StringComparer.Ordinal)
            .ToList();

        var difficulties = Enum.GetValues<Core.Difficulty>()
            .Select(d => new CountEntry(Names.Difficulty(d), valid.Count(p => p.Difficulty == Names.Difficulty(d))))
            .ToList();
        return new InventoryReport(packages, new InventorySummary
        {
            Total = packages.Count,
            Valid = valid.Count,
            Invalid = packages.Count - valid.Count,
            TotalBytes = packages.Sum(p => p.FileSizeBytes),
            ByCategory = Count(valid.Select(p => p.Category!)),
            ByDifficulty = difficulties,
            ByTag = Count(valid.SelectMany(p => p.Tags!.Select(t => t.ToLowerInvariant()))),
        });
    }

    /// <summary>RFC 4180 CSV, one row per package, for spreadsheets and PR review.</summary>
    public static string ToCsv(InventoryReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var sb = new StringBuilder();
        sb.Append("path,valid,puzzleId,name,category,tags,datePublished,width,height,playablePixels,colors,difficulty,fileSizeBytes,sha256,errors\n");
        foreach (var p in report.Packages)
        {
            string[] cells =
            [
                p.Path, p.Valid ? "true" : "false", p.PuzzleId ?? string.Empty, p.Name ?? string.Empty, p.Category ?? string.Empty,
                string.Join(';', p.Tags ?? []), p.DatePublished ?? string.Empty, I(p.Width), I(p.Height), I(p.PlayablePixels), I(p.Colors),
                p.Difficulty ?? string.Empty, p.FileSizeBytes.ToString(CultureInfo.InvariantCulture), p.Sha256 ?? string.Empty,
                string.Join("; ", p.Errors.Select(e => e.Code)),
            ];
            sb.AppendJoin(',', cells.Select(Csv)).Append('\n');
        }

        return sb.ToString();
    }

    private static string I(int? v) => v?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static string Csv(string v)
    {
        // Neutralise spreadsheet formula injection as well as quoting.
        if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            v = "'" + v;
        }

        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : v;
    }
}

public sealed record DuplicateGroup(string Kind, string Severity, string Detail, IReadOnlyList<string> Paths);

public sealed record DuplicateReport(int Scanned, int Invalid, IReadOnlyList<DuplicateGroup> Groups)
{
    public bool HasConflicts => Groups.Any(g => g.Severity == "error");
}

/// <summary>
/// Finds identical archives, UUID reuse, identical artwork, title/category collisions and perceptual near-duplicates.
/// Nothing is ever deleted; only UUID reuse with different bytes is an error.
/// </summary>
public static class DuplicateFinder
{
    /// <summary>dHash Hamming distance at or below which two images are flagged for review.</summary>
    public const int NearDuplicateDistance = 10;

    public static DuplicateReport Find(string path, IReadOnlyList<string>? against, bool recursive = true, int threshold = NearDuplicateDistance, CancellationToken ct = default)
    {
        var candidates = Load(path, recursive, null, ct);
        var existing = new List<PackageInfo>();
        foreach (var dir in against ?? [])
        {
            existing.AddRange(Load(dir, true, dir, ct));
        }

        return Find(candidates, existing, threshold);
    }

    public static DuplicateReport Find(IReadOnlyList<PackageInfo> candidates, IReadOnlyList<PackageInfo> existing, int threshold = NearDuplicateDistance)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(existing);
        var candidatePaths = new HashSet<string>(candidates.Select(c => c.Path), StringComparer.Ordinal);
        var all = candidates.Concat(existing).Where(p => p.Valid).ToList();
        var groups = new List<DuplicateGroup>();
        var compareAll = existing.Count == 0;

        bool Relevant(IEnumerable<PackageInfo> members) => compareAll || members.Any(m => candidatePaths.Contains(m.Path));

        void AddGroups(string kind, Func<PackageInfo, string> key, Func<List<PackageInfo>, (string Severity, string Detail)> describe)
        {
            foreach (var g in all.GroupBy(key, StringComparer.Ordinal).Where(g => g.Count() > 1).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var members = g.ToList();
                if (Relevant(members))
                {
                    var (severity, detail) = describe(members);
                    groups.Add(new DuplicateGroup(kind, severity, detail, members.Select(m => m.Path).ToList()));
                }
            }
        }

        AddGroups("identical-archive", p => p.Sha256!, m => ("info", $"Identical bytes (sha256 {m[0].Sha256})."));
        AddGroups("uuid", p => p.PuzzleId!, m => m.Select(x => x.Sha256).Distinct(StringComparer.Ordinal).Count() == 1
            ? ("info", $"Same UUID {m[0].PuzzleId} with identical bytes (same puzzle).")
            : ("error", $"UUID {m[0].PuzzleId} is used by different packages. Corrections need a new UUID."));
        AddGroups("identical-artwork", p => p.ImageHash!, m => m.Select(x => x.Sha256).Distinct(StringComparer.Ordinal).Count() == 1
            ? ("info", "Identical artwork in identical packages.")
            : ("warning", "Identical artwork (same dimensions and pixels) in different packages; possible reused art."));
        AddGroups("title-category", p => MetadataRules.CategoryKey(p.Category!) + "/" + Names.Slug(p.Name!, 200), m => ("warning", $"Same normalised title and category: '{m[0].Name}' in '{m[0].Category}'."));

        // Perceptual near duplicates: pairs only, skipping pairs already identical in artwork.
        for (var a = 0; a < all.Count; a++)
        {
            for (var b = a + 1; b < all.Count; b++)
            {
                var pa = all[a];
                var pb = all[b];
                if (pa.ImageHash == pb.ImageHash || !Relevant([pa, pb]))
                {
                    continue;
                }

                var distance = BitOperations.PopCount(ulong.Parse(pa.PerceptualHash!, NumberStyles.HexNumber, CultureInfo.InvariantCulture) ^ ulong.Parse(pb.PerceptualHash!, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                if (distance <= threshold)
                {
                    groups.Add(new DuplicateGroup("perceptual", "warning", $"Visually similar (dHash distance {distance} of 64); review for near-duplicate art. Intentional variants are fine.", [pa.Path, pb.Path]));
                }
            }
        }

        var scanned = candidates.Count + existing.Count;
        return new DuplicateReport(scanned, candidates.Concat(existing).Count(p => !p.Valid), groups);
    }

    private static List<PackageInfo> Load(string path, bool recursive, string? prefix, CancellationToken ct)
    {
        var list = new List<PackageInfo>();
        foreach (var (full, display) in PackageValidator.Enumerate(path, recursive))
        {
            ct.ThrowIfCancellationRequested();
            list.Add(PackageInspector.InspectFile(full, displayPath: prefix is null ? display : PackageValidator.Normalize(Path.Combine(prefix, display))));
        }

        return list;
    }
}
