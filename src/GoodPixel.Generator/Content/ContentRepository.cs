using GoodPixel.Formats.Content;
using GoodPixel.Generator.IO;
using GoodPixel.Generator.Packages;

namespace GoodPixel.Generator.Content;

public sealed record StageEntry
{
    public required string Source { get; init; }

    public string? Destination { get; init; }

    public string? PuzzleId { get; init; }

    public string? Sha256 { get; init; }

    /// <summary>staged, would-stage, already-present or rejected.</summary>
    public required string Status { get; init; }

    public Diagnostic? Error { get; init; }
}

public sealed record StageResult
{
    public required string RepoDir { get; init; }

    public required bool DryRun { get; init; }

    public required IReadOnlyList<StageEntry> Entries { get; init; }

    public required IReadOnlyList<Diagnostic> Errors { get; init; }

    public required IReadOnlyList<Diagnostic> Warnings { get; init; }

    public int ExistingPackages { get; init; }

    public bool Success => Errors.Count == 0 && Entries.All(e => e.Status != "rejected");
}

/// <summary>
/// Local checkout of the GitHub content repository (<c>puzzles/&lt;category&gt;/&lt;slug&gt;--&lt;uuid&gt;.goodpixel</c>,
/// <c>withdrawn.json</c>, optional <c>categories.json</c>). Staging validates every candidate and all existing content,
/// then copies new immutable files into place. It never commits, pushes, deletes or alters existing bytes.
/// </summary>
public sealed class ContentRepository
{
    public const string PuzzlesDirectory = "puzzles";
    public const int MaxRelativePathLength = 180;

    private readonly IProcessRunner _runner;

    public ContentRepository(string repoDir, IProcessRunner? runner = null)
    {
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoDir));
        _runner = runner ?? ProcessRunner.Instance;
    }

    public string Root { get; }

    public string PuzzlesRoot => Path.Combine(Root, PuzzlesDirectory);

    /// <summary>Canonical relative destination for a package (forward slashes).</summary>
    public static string DestinationFor(string category, string name, Guid id) =>
        $"{PuzzlesDirectory}/{MetadataRules.CategoryKey(category)}/{Names.PackageFileName(name, id)}";

    public async Task<StageResult> StageAsync(string candidatesPath, bool dryRun, CancellationToken ct = default)
    {
        if (!Directory.Exists(Root))
        {
            throw new GeneratorException(ErrorKind.InvalidOptions, "content.repo_missing", $"Content repository '{Root}' does not exist.", Root, "repoDir");
        }

        if (!Directory.Exists(Path.Combine(Root, ".git")) && !File.Exists(Path.Combine(Root, ".git")))
        {
            throw new GeneratorException(ErrorKind.InvalidOptions, "content.not_git", $"'{Root}' is not a Git checkout.", Root, "repoDir", "Clone the content repository first (git clone).");
        }

        await EnsureCleanAsync(ct).ConfigureAwait(false);
        var errors = new List<Diagnostic>();
        var warnings = new List<Diagnostic>();
        CheckNoSymlinks(Root, PuzzlesRoot, errors);

        var withdrawals = WithdrawalList.Load(Path.Combine(Root, WithdrawalList.FileName));
        var categories = CategoryList.Load(Path.Combine(Root, CategoryList.FileName));

        // Existing official content must itself be valid and conflict-free.
        var existing = new List<PackageInfo>();
        if (Directory.Exists(PuzzlesRoot))
        {
            foreach (var (full, display) in PackageValidator.Enumerate(PuzzlesRoot, recursive: true))
            {
                ct.ThrowIfCancellationRequested();
                var info = PackageInspector.InspectFile(full, displayPath: PuzzlesDirectory + "/" + display);
                existing.Add(info);
                if (!info.Valid)
                {
                    errors.AddRange(info.Errors);
                }
            }
        }

        var existingErrors = new List<Diagnostic>();
        PackageValidator.CheckIdentities(existing, existingErrors, warnings);
        errors.AddRange(existingErrors);

        var candidates = PackageValidator.Enumerate(candidatesPath, recursive: true)
            .Select(f => PackageInspector.InspectFile(f.FullPath, displayPath: File.Exists(candidatesPath) ? f.DisplayPath : PackageValidator.Normalize(Path.Combine(candidatesPath, f.DisplayPath))))
            .ToList();
        if (candidates.Count == 0)
        {
            throw new GeneratorException(ErrorKind.InvalidOptions, "stage.no_candidates", $"No .goodpixel files found in '{candidatesPath}'.", candidatesPath, "candidates");
        }

        var entries = new List<StageEntry>();
        var plannedIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var plannedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in candidates)
        {
            entries.Add(Plan(c, existing, withdrawals, categories, plannedIds, plannedPaths));
        }

        var ok = errors.Count == 0 && entries.All(e => e.Status != "rejected");
        if (!ok || dryRun)
        {
            return new StageResult
            {
                RepoDir = Root.Replace('\\', '/'),
                DryRun = dryRun,
                // Nothing was copied: report what would have been staged.
                Entries = entries.Select(e => e.Status == "staged" ? e with { Status = "would-stage" } : e).ToList(),
                Errors = errors,
                Warnings = warnings,
                ExistingPackages = existing.Count,
            };
        }

        var final = new List<StageEntry>();
        foreach (var e in entries)
        {
            if (e.Status != "staged")
            {
                final.Add(e);
                continue;
            }

            var bytes = candidates.First(c => c.Path == e.Source).Package!.Bytes;
            var target = Path.Combine(Root, e.Destination!.Replace('/', Path.DirectorySeparatorChar));
            var outcome = await AtomicFile.WriteNewAsync(target, bytes, ct).ConfigureAwait(false);
            final.Add(outcome == WriteOutcome.Created ? e : e with { Status = "already-present" });
        }

        return new StageResult
        {
            RepoDir = Root.Replace('\\', '/'),
            DryRun = false,
            Entries = final,
            Errors = errors,
            Warnings = warnings,
            ExistingPackages = existing.Count,
        };
    }

    private StageEntry Plan(
        PackageInfo c,
        List<PackageInfo> existing,
        WithdrawalList withdrawals,
        CategoryList? categories,
        Dictionary<string, string> plannedIds,
        HashSet<string> plannedPaths)
    {
        StageEntry Reject(string code, string message, string? remediation = null) => new()
        {
            Source = c.Path,
            PuzzleId = c.PuzzleId,
            Sha256 = c.Sha256,
            Status = "rejected",
            Error = new Diagnostic { Code = code, Message = message, Path = c.Path, Remediation = remediation },
        };

        if (!c.Valid)
        {
            return new StageEntry { Source = c.Path, Status = "rejected", Sha256 = c.Sha256, Error = c.Errors[0] };
        }

        var id = Guid.Parse(c.PuzzleId!);
        if (plannedIds.TryGetValue(c.PuzzleId!, out var otherSha))
        {
            if (otherSha != c.Sha256)
            {
                return Reject("collection.uuid_conflict", $"Another candidate uses puzzle ID {c.PuzzleId} with different bytes.");
            }

            return new StageEntry { Source = c.Path, PuzzleId = c.PuzzleId, Sha256 = c.Sha256, Status = "already-present" };
        }

        plannedIds[c.PuzzleId!] = c.Sha256!;
        var same = existing.Where(e => e.Valid && e.PuzzleId == c.PuzzleId).ToList();
        if (same.Any(e => e.Sha256 != c.Sha256))
        {
            return Reject("collection.uuid_conflict", $"Puzzle ID {c.PuzzleId} already exists in the content repository with different bytes ({same[0].Path}).", "Published packages are immutable; regenerate the correction with a new UUID.");
        }

        if (same.Count > 0)
        {
            return new StageEntry { Source = c.Path, Destination = same[0].Path, PuzzleId = c.PuzzleId, Sha256 = c.Sha256, Status = "already-present" };
        }

        var state = withdrawals.StateOf(id);
        if (state is WithdrawalAction.Revoke or WithdrawalAction.Retire)
        {
            return Reject("content.withdrawn_id", $"Puzzle ID {c.PuzzleId} was {state.ToString()!.ToLowerInvariant()}d in withdrawn.json and cannot be re-added.", "Use a new UUID, or append a reinstate entry after review.");
        }

        if (categories is not null && !categories.Allows(c.Category!))
        {
            return Reject("content.unknown_category", $"Category '{c.Category}' is not listed in categories.json.", "Use an existing category or add it to categories.json in a reviewed change.");
        }

        var dest = DestinationFor(c.Category!, c.Name!, id);
        if (dest.Length > MaxRelativePathLength)
        {
            return Reject("content.path_too_long", $"Destination path is longer than {MaxRelativePathLength} characters.");
        }

        var full = Path.GetFullPath(Path.Combine(Root, dest));
        if (!Batch.BatchRunner.IsInside(full, PuzzlesRoot))
        {
            return Reject("content.path_escape", "Destination escapes the puzzles directory.");
        }

        if (!plannedPaths.Add(dest))
        {
            return Reject("content.path_collision", $"Two candidates map to {dest}.");
        }

        if (File.Exists(full) && !AtomicFile.SameBytes(full, c.Package!.Bytes.Span))
        {
            return Reject("output.conflict", $"{dest} already exists with different content.");
        }

        return new StageEntry { Source = c.Path, Destination = dest, PuzzleId = c.PuzzleId, Sha256 = c.Sha256, Status = "staged" };
    }

    private async Task EnsureCleanAsync(CancellationToken ct)
    {
        var result = await _runner.RunAsync("git", ["-C", Root, "status", "--porcelain=v1", "--untracked-files=all", "--", PuzzlesDirectory, WithdrawalList.FileName, CategoryList.FileName], Root, ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new GeneratorException(ErrorKind.External, "external.git_failed", "git status failed: " + result.StandardError.Trim(), Root);
        }

        if (!string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            throw new GeneratorException(
                ErrorKind.Conflict,
                "content.dirty",
                "The content repository has uncommitted changes under puzzles/ or in withdrawn.json/categories.json:\n" + result.StandardOutput.TrimEnd(),
                Root,
                remediation: "Commit, stash or discard those changes, then stage again. Staging never mixes with unrelated edits.");
        }
    }

    internal static void CheckNoSymlinks(string root, string dir, List<Diagnostic> errors)
    {
        if (!Directory.Exists(dir))
        {
            return;
        }

        var stack = new Stack<string>();
        stack.Push(dir);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            foreach (var entry in new DirectoryInfo(current).EnumerateFileSystemInfos())
            {
                if (entry.LinkTarget is not null || entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    errors.Add(new Diagnostic
                    {
                        Code = "content.symlink",
                        Message = "Symbolic links are not allowed in the content repository.",
                        Path = Path.GetRelativePath(root, entry.FullName).Replace('\\', '/'),
                        Remediation = "Replace the link with a real file or remove it.",
                    });
                    continue;
                }

                if (entry is DirectoryInfo)
                {
                    stack.Push(entry.FullName);
                }
            }
        }
    }
}
