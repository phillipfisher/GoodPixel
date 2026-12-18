using GoodPixel.Formats.Content;
using GoodPixel.Generator.Packages;

namespace GoodPixel.Generator.Content;

public sealed record ContentCheckResult
{
    public required string RepoDir { get; init; }

    public string? BaseRef { get; init; }

    public required int Packages { get; init; }

    /// <summary>Packages added relative to <see cref="BaseRef"/> (all packages when no base is given).</summary>
    public required IReadOnlyList<PackageInfo> Added { get; init; }

    public required int WithdrawalEntries { get; init; }

    public required IReadOnlyList<Diagnostic> Errors { get; init; }

    public required IReadOnlyList<Diagnostic> Warnings { get; init; }

    public bool Success => Errors.Count == 0;
}

/// <summary>
/// Validates a whole content repository checkout against the publication contract: valid packages only under
/// <c>puzzles/&lt;category-key&gt;/&lt;slug&gt;--&lt;uuid&gt;.goodpixel</c>, no symlinks or stray files, conflict-free IDs,
/// a valid append-only <c>withdrawn.json</c>, optional <c>categories.json</c>, and (with a base ref) published
/// packages never modified, renamed or deleted. Intended for the content repository's pull-request CI.
/// </summary>
public sealed class ContentChecker
{
    private readonly IProcessRunner _runner;

    public ContentChecker(IProcessRunner? runner = null) => _runner = runner ?? ProcessRunner.Instance;

    public async Task<ContentCheckResult> CheckAsync(string repoDir, string? baseRef, CancellationToken ct = default)
    {
        var root = Path.GetFullPath(repoDir);
        if (!Directory.Exists(root))
        {
            throw new GeneratorException(ErrorKind.InvalidOptions, "content.repo_missing", $"Content repository '{root}' does not exist.", root, "repoDir");
        }

        var errors = new List<Diagnostic>();
        var warnings = new List<Diagnostic>();
        var puzzlesRoot = Path.Combine(root, ContentRepository.PuzzlesDirectory);
        if (!Directory.Exists(puzzlesRoot))
        {
            errors.Add(new Diagnostic { Code = "content.no_puzzles_dir", Message = "The repository has no puzzles/ directory.", Path = ContentRepository.PuzzlesDirectory });
        }

        ContentRepository.CheckNoSymlinks(root, puzzlesRoot, errors);
        var withdrawals = Capture(() => WithdrawalList.Load(Path.Combine(root, WithdrawalList.FileName)), errors) ?? WithdrawalList.Empty;
        if (!File.Exists(Path.Combine(root, WithdrawalList.FileName)))
        {
            warnings.Add(Diagnostic.Warn("content.withdrawn_missing", "withdrawn.json is missing; add {\"version\":\"1.0\",\"entries\":[]}.", WithdrawalList.FileName));
        }

        var categories = Capture(() => CategoryList.Load(Path.Combine(root, CategoryList.FileName)), errors);

        var infos = new List<PackageInfo>();
        if (Directory.Exists(puzzlesRoot))
        {
            foreach (var file in Directory.EnumerateFiles(puzzlesRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (!rel.EndsWith(".goodpixel", StringComparison.Ordinal))
                {
                    if (!Path.GetFileName(file).Equals(".gitkeep", StringComparison.Ordinal))
                    {
                        errors.Add(new Diagnostic { Code = "content.unexpected_file", Message = "Only .goodpixel packages may live under puzzles/.", Path = rel, Remediation = "Move or delete the file." });
                    }

                    continue;
                }

                var info = PackageInspector.InspectFile(file, displayPath: rel);
                infos.Add(info);
                if (!info.Valid)
                {
                    errors.AddRange(info.Errors);
                    continue;
                }

                var expected = ContentRepository.DestinationFor(info.Category!, info.Name!, Guid.Parse(info.PuzzleId!));
                if (!string.Equals(expected, rel, StringComparison.Ordinal))
                {
                    errors.Add(new Diagnostic { Code = "content.misplaced", Message = $"Package should be at '{expected}'.", Path = rel, Remediation = "Use 'goodpixel stage' to place packages; folder and file names derive from category, title and UUID." });
                }

                if (rel.Length > ContentRepository.MaxRelativePathLength)
                {
                    errors.Add(new Diagnostic { Code = "content.path_too_long", Message = $"Path exceeds {ContentRepository.MaxRelativePathLength} characters.", Path = rel });
                }

                if (categories is not null && !categories.Allows(info.Category!))
                {
                    errors.Add(new Diagnostic { Code = "content.unknown_category", Message = $"Category '{info.Category}' is not listed in categories.json.", Path = rel, Field = "category" });
                }

                if (withdrawals.StateOf(Guid.Parse(info.PuzzleId!)) is { } state && state != WithdrawalAction.Reinstate)
                {
                    warnings.Add(Diagnostic.Warn("content.withdrawn_present", $"Package is {state.ToString().ToLowerInvariant()}d in withdrawn.json; clients will not offer it.", rel));
                }
            }
        }

        PackageValidator.CheckIdentities(infos, errors, warnings);

        IReadOnlyList<PackageInfo> added = infos;
        if (baseRef is not null)
        {
            added = await CheckAgainstBaseAsync(root, baseRef, infos, withdrawals, errors, ct).ConfigureAwait(false);
        }

        return new ContentCheckResult
        {
            RepoDir = root.Replace('\\', '/'),
            BaseRef = baseRef,
            Packages = infos.Count,
            Added = added,
            WithdrawalEntries = withdrawals.Entries.Count,
            Errors = errors,
            Warnings = warnings,
        };
    }

    private async Task<IReadOnlyList<PackageInfo>> CheckAgainstBaseAsync(string root, string baseRef, List<PackageInfo> infos, WithdrawalList head, List<Diagnostic> errors, CancellationToken ct)
    {
        if (baseRef.StartsWith('-') || baseRef.Any(char.IsWhiteSpace))
        {
            throw GeneratorException.Options("options.invalid_base", "--base must be a Git revision such as origin/main.", "base");
        }

        var diff = await Git(root, ct, "diff", "--no-renames", "--name-status", "-z", baseRef + "...HEAD", "--", ContentRepository.PuzzlesDirectory).ConfigureAwait(false);
        var parts = diff.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var addedPaths = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i + 1 < parts.Length; i += 2)
        {
            var status = parts[i];
            var path = parts[i + 1];
            switch (status[0])
            {
                case 'A':
                    addedPaths.Add(path);
                    break;
                case 'D':
                    if (!WithdrawnId(path, head))
                    {
                        errors.Add(new Diagnostic { Code = "content.package_deleted", Message = "Published packages may not be deleted unless their UUID is retired or revoked in withdrawn.json.", Path = path, Remediation = "Restore the file, or add a withdrawn.json entry first." });
                    }

                    break;
                default:
                    errors.Add(new Diagnostic { Code = "content.package_modified", Message = "Published packages are immutable; create a new package with a new UUID instead.", Path = path, Remediation = "Restore the original bytes." });
                    break;
            }
        }

        var show = await _runner.RunAsync("git", ["-C", root, "show", baseRef + ":" + WithdrawalList.FileName], root, ct).ConfigureAwait(false);
        if (show.ExitCode == 0)
        {
            try
            {
                var before = WithdrawalList.Parse(System.Text.Encoding.UTF8.GetBytes(show.StandardOutput), baseRef + ":" + WithdrawalList.FileName);
                var prefixOk = before.Entries.Count <= head.Entries.Count && before.Entries.Select((e, i) => e == head.Entries[i]).All(x => x);
                if (!prefixOk)
                {
                    errors.Add(new Diagnostic { Code = "content.withdrawn_rewritten", Message = "withdrawn.json is append-only; existing entries were changed or removed.", Path = WithdrawalList.FileName, Remediation = "Restore earlier entries and append new ones with higher sequence numbers." });
                }
            }
            catch (GeneratorException)
            {
                // The base version was already invalid; the head version is validated separately.
            }
        }

        return infos.Where(p => addedPaths.Contains(p.Path)).ToList();
    }

    private static bool WithdrawnId(string path, WithdrawalList head)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var sep = name.LastIndexOf("--", StringComparison.Ordinal);
        return sep >= 0 && Guid.TryParse(name[(sep + 2)..], out var id) && head.IsWithdrawn(id);
    }

    private async Task<string> Git(string root, CancellationToken ct, params string[] args)
    {
        var r = await _runner.RunAsync("git", ["-C", root, .. args], root, ct).ConfigureAwait(false);
        if (r.ExitCode != 0)
        {
            throw new GeneratorException(ErrorKind.External, "external.git_failed", $"git {args[0]} failed: {r.StandardError.Trim()}", root, remediation: "Fetch the base branch first (actions/checkout with fetch-depth: 0).");
        }

        return r.StandardOutput;
    }

    private static T? Capture<T>(Func<T?> load, List<Diagnostic> errors)
        where T : class
    {
        try
        {
            return load();
        }
        catch (GeneratorException ex)
        {
            errors.Add(ex.ToDiagnostic());
            return null;
        }
    }
}
