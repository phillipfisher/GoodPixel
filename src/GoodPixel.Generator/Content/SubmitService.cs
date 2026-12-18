using System.Text.RegularExpressions;
using GoodPixel.Generator.Packages;

namespace GoodPixel.Generator.Content;

public sealed record SubmitOptions
{
    public required string RepoDir { get; init; }

    /// <summary>Review branch to create, e.g. <c>content/2026-12-winter</c>.</summary>
    public required string Branch { get; init; }

    public required string Title { get; init; }

    public string Body { get; init; } = "New puzzles generated with the goodpixel CLI. Reviewer: check artwork, rights and all-ages suitability before merging.";

    public string Remote { get; init; } = "origin";

    public string Base { get; init; } = "main";

    /// <summary>owner/name values allowed as the push/PR target. The remote must match one exactly.</summary>
    public required IReadOnlyList<string> AllowedRepositories { get; init; }

    public bool DryRun { get; init; }

    /// <summary>Render the submitted packages and attach their solutions to the draft PR using a recent gh.</summary>
    public bool AttachPreviews { get; init; }
}

public sealed record SubmitResult
{
    public required string Repository { get; init; }

    public required string Branch { get; init; }

    public required bool DryRun { get; init; }

    public required IReadOnlyList<string> Paths { get; init; }

    public IReadOnlyList<string> IgnoredChanges { get; init; } = [];

    public string? PullRequestUrl { get; init; }

    public int PreviewAttachments { get; init; }

    public IReadOnlyList<string> Commands { get; init; } = [];
}

/// <summary>
/// Creates a review branch, commits only new validated package files (and withdrawn.json), pushes and opens a
/// <b>draft</b> pull request with <c>gh</c>. Never merges, never force-pushes, never stores or passes credentials
/// (git/gh use the user's existing authentication; prompts are disabled).
/// </summary>
public sealed partial class SubmitService
{
    private readonly IProcessRunner _runner;

    public SubmitService(IProcessRunner? runner = null) => _runner = runner ?? ProcessRunner.Instance;

    public async Task<SubmitResult> SubmitAsync(SubmitOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!BranchPattern().IsMatch(options.Branch) || options.Branch.Contains("..", StringComparison.Ordinal) || options.Branch.EndsWith(".lock", StringComparison.Ordinal))
        {
            throw GeneratorException.Options("submit.invalid_branch", "Branch names may use letters, digits, '/', '-', '_' and '.' only (e.g. content/2026-12-winter).", "branch");
        }

        if (string.Equals(options.Branch, options.Base, StringComparison.Ordinal))
        {
            throw GeneratorException.Options("submit.branch_is_base", "The review branch must differ from the base branch.", "branch");
        }

        if (string.IsNullOrWhiteSpace(options.Title) || options.Title.Length > 200)
        {
            throw GeneratorException.Options("submit.invalid_title", "--title is required (at most 200 characters).", "title");
        }

        if (options.AllowedRepositories.Count == 0)
        {
            throw GeneratorException.Options("submit.no_allowlist", "At least one --allow-repo owner/name is required.", "allowRepo");
        }

        var root = Path.GetFullPath(options.RepoDir);
        var url = (await Git(root, ["remote", "get-url", options.Remote], ct).ConfigureAwait(false)).Trim();
        var repo = ParseGitHubRepository(url)
            ?? throw new GeneratorException(ErrorKind.External, "submit.not_github", $"Remote '{options.Remote}' ({Redact(url)}) is not a GitHub repository.", root);
        if (!options.AllowedRepositories.Contains(repo, StringComparer.OrdinalIgnoreCase))
        {
            throw new GeneratorException(ErrorKind.External, "submit.repo_not_allowed", $"Remote repository {repo} is not in the allowlist.", root, "allowRepo", "Pass --allow-repo with the exact owner/name of the official content repository.");
        }

        var status = await Git(root, ["status", "--porcelain=v1", "--untracked-files=all"], ct).ConfigureAwait(false);
        var intended = new List<string>();
        var ignored = new List<string>();
        foreach (var line in status.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length < 4)
            {
                continue;
            }

            var code = line[..2];
            var path = line[3..].Trim().Trim('"');
            var isPackage = path.StartsWith(ContentRepository.PuzzlesDirectory + "/", StringComparison.Ordinal) && path.EndsWith(Formats.Packages.PuzzlePackage.FileExtension, StringComparison.Ordinal);
            if (isPackage && code != "??" && code.Trim() != "A")
            {
                throw new GeneratorException(ErrorKind.Conflict, "submit.package_modified", $"Existing package '{path}' was modified or deleted ({code.Trim()}). Published packages are immutable.", path);
            }

            if (isPackage || path == WithdrawalList.FileName)
            {
                intended.Add(path);
            }
            else
            {
                ignored.Add(path);
            }
        }

        if (intended.Count == 0)
        {
            throw new GeneratorException(ErrorKind.InvalidOptions, "submit.nothing_to_submit", "No new packages or withdrawn.json changes to submit. Run 'goodpixel stage' first.", root);
        }

        // Validate the whole collection, as CI will.
        var report = PackageValidator.Validate(Path.Combine(root, ContentRepository.PuzzlesDirectory), recursive: true, ct: ct);
        if (!report.Success)
        {
            throw new GeneratorException(ErrorKind.Validation, "submit.validation_failed", $"{report.Summary.Invalid} invalid package(s) and {report.CollectionErrors.Count} collection error(s); run 'goodpixel validate' for details.", root);
        }

        WithdrawalList.Load(Path.Combine(root, WithdrawalList.FileName));
        intended.Sort(StringComparer.Ordinal);

        var addedPackages = options.AttachPreviews
            ? intended.Where(p => p.EndsWith(Formats.Packages.PuzzlePackage.FileExtension, StringComparison.Ordinal)).ToList()
            : [];
        if (addedPackages.Count > ReviewGallery.MaxAttachments)
        {
            throw GeneratorException.Options("submit.too_many_previews", "A review PR can attach at most 50 solutions. Split the batch or use the content repository's automated review gallery.", "attach-previews");
        }

        var commands = new List<string>
        {
            $"git switch -c {options.Branch}",
            $"git add -- {string.Join(' ', intended)}",
            $"git commit -m \"{options.Title}\"",
            $"git push -u {options.Remote} {options.Branch}",
            $"gh pr create --draft --repo {repo} --base {options.Base} --head {options.Branch}" +
                (addedPackages.Count > 0 ? $" --body-file <gallery.md> --attach <solution.png> (×{addedPackages.Count})" : string.Empty),
        };

        if (options.DryRun)
        {
            return new SubmitResult { Repository = repo, Branch = options.Branch, DryRun = true, Paths = intended, IgnoredChanges = ignored, PreviewAttachments = addedPackages.Count, Commands = commands };
        }

        // Check capability and render before changing a branch. Only the exact validated package bytes are rendered.
        if (addedPackages.Count > 0)
        {
            var help = await _runner.RunAsync("gh", ["pr", "create", "--help"], root, ct).ConfigureAwait(false);
            if (help.ExitCode != 0 || !help.StandardOutput.Contains("--attach", StringComparison.Ordinal))
            {
                throw new GeneratorException(ErrorKind.External, "external.gh_attach_unavailable",
                    "GitHub CLI does not support image attachments. Upgrade gh, or submit without --attach-previews to use the repository's automatic review gallery.");
            }
        }

        using var gallery = addedPackages.Count > 0
            ? await ReviewGallery.CreateAsync(root, addedPackages, options.Body, ct).ConfigureAwait(false)
            : null;
        await Git(root, ["switch", "-c", options.Branch], ct).ConfigureAwait(false);
        await Git(root, ["add", "--", .. intended], ct).ConfigureAwait(false);
        await Git(root, ["commit", "-m", options.Title, "--", .. intended], ct).ConfigureAwait(false);
        await Git(root, ["push", "-u", options.Remote, options.Branch], ct).ConfigureAwait(false);
        List<string> prArgs = ["pr", "create", "--draft", "--repo", repo, "--base", options.Base, "--head", options.Branch, "--title", options.Title];
        if (gallery is null)
        {
            prArgs.AddRange(["--body", options.Body]);
        }
        else
        {
            prArgs.AddRange(["--body-file", "gallery.md"]);
            foreach (var file in gallery.Files)
            {
                prArgs.AddRange(["--attach", file]);
            }
        }

        var pr = await _runner.RunAsync("gh", prArgs, gallery?.DirectoryPath ?? root, ct).ConfigureAwait(false);
        if (pr.ExitCode != 0)
        {
            throw new GeneratorException(ErrorKind.External, "external.gh_failed", "gh pr create failed: " + Redact(pr.StandardError.Trim()), root, remediation: "The branch was already pushed and a PR may have been created. Check GitHub for the branch/PR before retrying or adding a gallery comment.");
        }

        return new SubmitResult
        {
            Repository = repo,
            Branch = options.Branch,
            DryRun = false,
            Paths = intended,
            IgnoredChanges = ignored,
            PreviewAttachments = addedPackages.Count,
            PullRequestUrl = pr.StandardOutput.Trim().Split('\n').LastOrDefault()?.Trim(),
            Commands = commands,
        };
    }

    /// <summary>Extracts owner/name from https://github.com/owner/name(.git) or git@github.com:owner/name(.git).</summary>
    public static string? ParseGitHubRepository(string url)
    {
        var m = GitHubUrl().Match(url ?? string.Empty);
        return m.Success ? $"{m.Groups["owner"].Value}/{m.Groups["name"].Value}" : null;
    }

    private async Task<string> Git(string root, IReadOnlyList<string> args, CancellationToken ct)
    {
        var r = await _runner.RunAsync("git", ["-C", root, .. args], root, ct).ConfigureAwait(false);
        if (r.ExitCode != 0)
        {
            throw new GeneratorException(ErrorKind.External, "external.git_failed", $"git {args[0]} failed: {Redact(r.StandardError.Trim())}", root);
        }

        return r.StandardOutput;
    }

    /// <summary>Removes any user:token@ credentials from URLs before they are shown.</summary>
    internal static string Redact(string text) => CredentialInUrl().Replace(text, "://***@");

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._/-]{0,99}$")]
    private static partial Regex BranchPattern();

    [GeneratedRegex(@"^(?:https://(?:[^@/]+@)?github\.com/|ssh://git@github\.com/|git@github\.com:)(?<owner>[A-Za-z0-9-]+)/(?<name>[A-Za-z0-9._-]+?)(?:\.git)?/?$")]
    private static partial Regex GitHubUrl();

    [GeneratedRegex(@"://[^/@\s]+@")]
    private static partial Regex CredentialInUrl();
}
