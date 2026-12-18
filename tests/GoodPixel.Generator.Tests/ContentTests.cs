using GoodPixel.Formats.Content;
using System.Text;
using GoodPixel.Generator.Content;

namespace GoodPixel.Generator.Tests;

public class WithdrawalListTests
{
    private static readonly Guid A = Guid.Parse("11111111-1111-4111-8111-111111111111");

    private static WithdrawalList Parse(string json) => WithdrawalList.Parse(Encoding.UTF8.GetBytes(json), "withdrawn.json");

    private static string Entry(long seq, string action, Guid? id = null, string extra = "") =>
        $"{{\"sequence\":{seq},\"puzzleId\":\"{id ?? A}\",\"action\":\"{action}\",\"date\":\"2026-12-01T00:00:00Z\"{extra}}}";

    [Fact]
    public void Latest_entry_determines_state()
    {
        var list = Parse($"{{\"version\":\"1.0\",\"entries\":[{Entry(1, "retire")},{Entry(5, "reinstate", extra: ",\"reason\":\"ok\"")},{Entry(9, "revoke")}]}}");

        Assert.Equal(3, list.Entries.Count);
        Assert.Equal("ok", list.Entries[1].Reason);
        Assert.Equal(WithdrawalAction.Revoke, list.StateOf(A));
        Assert.True(list.IsWithdrawn(A));
        Assert.Null(list.StateOf(Guid.NewGuid()));

        var reinstated = Parse($"{{\"version\":\"1.0\",\"entries\":[{Entry(1, "retire")},{Entry(2, "reinstate")}]}}");
        Assert.Equal(WithdrawalAction.Reinstate, reinstated.StateOf(A));
        Assert.False(reinstated.IsWithdrawn(A));
        Assert.Empty(Parse("{\"version\":\"1.0\",\"entries\":[]}").Entries);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{\"entries\":[]}")]
    [InlineData("{\"version\":\"2.0\",\"entries\":[]}")]
    [InlineData("{\"version\":\"1.0\"}")]
    [InlineData("{\"version\":\"1.0\",\"entries\":[],\"extra\":true}")]
    [InlineData("{\"version\":\"1.0\",\"entries\":[ENTRY2,ENTRY1]}")]
    [InlineData("{\"version\":\"1.0\",\"entries\":[ENTRY1,ENTRY1]}")]
    [InlineData("{\"version\":\"1.0\",\"entries\":[ENTRY0]}")]
    [InlineData("{\"version\":\"1.0\",\"entries\":[UNKNOWN_ACTION]}")]
    [InlineData("{\"version\":\"1.0\",\"entries\":[EXTRA_FIELD]}")]
    [InlineData("{\"version\":\"1.0\",\"entries\":[BAD_ID]}")]
    [InlineData("{\"version\":\"1.0\",\"entries\":[BAD_DATE]}")]
    [InlineData("{\"version\":\"1.0\",\"entries\":[42]}")]
    [InlineData("not json")]
    public void Invalid_lists_are_rejected(string template)
    {
        var json = template
            .Replace("ENTRY0", Entry(0, "retire"), StringComparison.Ordinal)
            .Replace("ENTRY1", Entry(1, "retire"), StringComparison.Ordinal)
            .Replace("ENTRY2", Entry(2, "revoke"), StringComparison.Ordinal)
            .Replace("UNKNOWN_ACTION", Entry(1, "delete"), StringComparison.Ordinal)
            .Replace("EXTRA_FIELD", Entry(1, "retire", extra: ",\"who\":\"me\""), StringComparison.Ordinal)
            .Replace("BAD_ID", "{\"sequence\":1,\"puzzleId\":\"nope\",\"action\":\"retire\",\"date\":\"2026-12-01T00:00:00Z\"}", StringComparison.Ordinal)
            .Replace("BAD_DATE", "{\"sequence\":1,\"puzzleId\":\"" + A + "\",\"action\":\"retire\",\"date\":\"yesterday\"}", StringComparison.Ordinal);

        var ex = Assert.Throws<GeneratorException>(() => Parse(json));
        Assert.Equal("content.withdrawn_invalid", ex.Code);
        Assert.Equal(ErrorKind.Validation, ex.Kind);
    }

    [Fact]
    public void Missing_file_is_empty()
    {
        using var tmp = new TempDir();
        Assert.Empty(WithdrawalList.Load(tmp.File("withdrawn.json")).Entries);
        Assert.Null(CategoryList.Load(tmp.File("categories.json")));
    }
}

/// <summary>A real temporary Git content repository with categories.json and withdrawn.json committed on main.</summary>
internal sealed class ContentRepoFixture : IDisposable
{
    public static readonly Guid WithdrawnId = Guid.Parse("22222222-2222-4222-8222-222222222222");

    public ContentRepoFixture()
    {
        Repo = Tmp.Dir("repo");
        Git.Init(Repo);
        File.WriteAllText(Path.Combine(Repo, "categories.json"), "{\"version\":\"1.0\",\"categories\":[\"Animals\",\"Nature\"]}");
        WriteWithdrawn(Revoke(1, WithdrawnId));
        Tmp.Dir("repo", "puzzles");
        File.WriteAllText(Path.Combine(Repo, "puzzles", ".gitkeep"), string.Empty);
        File.WriteAllText(Path.Combine(Repo, "README.md"), "content");
        Git.CommitAll(Repo, "init");
    }

    public TempDir Tmp { get; } = new();

    public string Repo { get; }

    public static string Revoke(long seq, Guid id, string action = "revoke", string reason = "rights") =>
        $"{{\"sequence\":{seq},\"puzzleId\":\"{id}\",\"action\":\"{action}\",\"date\":\"2026-12-01T00:00:00Z\",\"reason\":\"{reason}\"}}";

    public void WriteWithdrawn(params string[] entries) =>
        File.WriteAllText(Path.Combine(Repo, "withdrawn.json"), "{\"version\":\"1.0\",\"entries\":[" + string.Join(",", entries) + "]}");

    public async Task<GenerateResult> MakePackageAsync(string name, Guid id, string category = "Animals", int seed = 1, string dir = "candidates")
    {
        var src = Art.WritePng(Tmp.File("src", $"{id:N}-{seed}.png"), Art.Photo(24, 24, seed));
        return await new PuzzleGenerator().GenerateAsync(Art.Request(src, Tmp.Dir(dir), Art.Custom(16, 16, 6, ProcessingMode.Photo), name, category, id), TestContext.Current.CancellationToken);
    }

    /// <summary>Places a generated package at its canonical path inside the repo (not committed).</summary>
    public async Task<string> AddToRepoAsync(string name, Guid id, string category = "Animals", int seed = 1)
    {
        var made = await MakePackageAsync(name, id, category, seed, "made-" + Guid.NewGuid().ToString("N"));
        var rel = ContentRepository.DestinationFor(category, name, id);
        var full = Path.Combine(Repo, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.Copy(made.Output!, full);
        return rel;
    }

    public void Dispose() => Tmp.Dispose();
}

public class ContentRepositoryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Stages_new_package_at_canonical_path_and_restaging_is_already_present()
    {
        using var fx = new ContentRepoFixture();
        var id = Guid.Parse("33333333-3333-4333-8333-333333333333");
        var made = await fx.MakePackageAsync("Red Fox", id);
        var repo = new ContentRepository(fx.Repo);

        var dry = await repo.StageAsync(fx.Tmp.File("candidates"), dryRun: true, Ct);
        Assert.True(dry.Success);
        var dryEntry = Assert.Single(dry.Entries);
        Assert.Equal("would-stage", dryEntry.Status);
        Assert.Equal($"puzzles/animals/red-fox--{id}.goodpixel", dryEntry.Destination);
        Assert.False(Directory.Exists(Path.Combine(fx.Repo, "puzzles", "animals")));

        var staged = await repo.StageAsync(fx.Tmp.File("candidates"), dryRun: false, Ct);
        Assert.True(staged.Success);
        Assert.Equal("staged", Assert.Single(staged.Entries).Status);
        var dest = Path.Combine(fx.Repo, "puzzles", "animals", $"red-fox--{id}.goodpixel");
        Assert.Equal(File.ReadAllBytes(made.Output!), File.ReadAllBytes(dest));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(dest)!, "*.part"));

        // Staging never commits; the next stage refuses the now-dirty tree until it is committed.
        var dirty = await Assert.ThrowsAsync<GeneratorException>(() => repo.StageAsync(fx.Tmp.File("candidates"), false, Ct));
        Assert.Equal("content.dirty", dirty.Code);
        Assert.Equal(ErrorKind.Conflict, dirty.Kind);

        Git.CommitAll(fx.Repo, "add fox");
        var again = await repo.StageAsync(fx.Tmp.File("candidates"), false, Ct);
        Assert.True(again.Success);
        Assert.Equal("already-present", Assert.Single(again.Entries).Status);
        Assert.Equal(1, again.ExistingPackages);
        Assert.Empty(Git.Run(fx.Repo, "status", "--porcelain"));
    }

    [Fact]
    public async Task Untracked_file_under_puzzles_is_refused()
    {
        using var fx = new ContentRepoFixture();
        await fx.MakePackageAsync("Owl", Guid.NewGuid());
        File.WriteAllText(Path.Combine(fx.Repo, "puzzles", "stray.txt"), "x");

        var ex = await Assert.ThrowsAsync<GeneratorException>(() => new ContentRepository(fx.Repo).StageAsync(fx.Tmp.File("candidates"), false, Ct));
        Assert.Equal("content.dirty", ex.Code);
    }

    [Fact]
    public async Task Withdrawn_id_and_unknown_category_are_rejected_without_copying()
    {
        using var fx = new ContentRepoFixture();
        await fx.MakePackageAsync("Revoked", ContentRepoFixture.WithdrawnId);
        await fx.MakePackageAsync("Pizza", Guid.NewGuid(), category: "Food", seed: 2);

        var result = await new ContentRepository(fx.Repo).StageAsync(fx.Tmp.File("candidates"), false, Ct);

        Assert.False(result.Success);
        Assert.All(result.Entries, e => Assert.Equal("rejected", e.Status));
        Assert.Equal(
            ["content.unknown_category", "content.withdrawn_id"],
            result.Entries.Select(e => e.Error!.Code).Order(StringComparer.Ordinal));
        Assert.Equal([".gitkeep"], Directory.GetFiles(Path.Combine(fx.Repo, "puzzles"), "*", SearchOption.AllDirectories).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Non_git_directory_is_refused()
    {
        using var tmp = new TempDir();
        var ex = await Assert.ThrowsAsync<GeneratorException>(() => new ContentRepository(tmp.Path).StageAsync(tmp.Path, false, Ct));
        Assert.Equal("content.not_git", ex.Code);
    }
}

public class SubmitServiceTests
{
    private sealed class FakeRunner(string remote, string status, bool supportsAttachments = true) : IProcessRunner
    {
        public List<string> Calls { get; } = [];
        public string? GalleryBody { get; private set; }
        public List<byte[]> AttachmentBytes { get; } = [];

        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, string workingDirectory, CancellationToken ct = default)
        {
            var args = arguments.Count > 1 && arguments[0] == "-C" ? arguments.Skip(2).ToList() : arguments.ToList();
            Calls.Add(fileName + " " + string.Join(' ', args));
            if (fileName == "gh" && args.Contains("--help"))
            {
                return Task.FromResult(new ProcessResult(0, supportsAttachments ? "--attach file" : "old gh", string.Empty));
            }

            if (fileName == "gh" && args.Contains("--body-file"))
            {
                GalleryBody = File.ReadAllText(Path.Combine(workingDirectory, args[args.IndexOf("--body-file") + 1]));
                for (var i = 0; i < args.Count - 1; i++)
                {
                    if (args[i] == "--attach")
                    {
                        AttachmentBytes.Add(File.ReadAllBytes(Path.Combine(workingDirectory, args[i + 1])));
                    }
                }
            }

            var output = fileName == "gh"
                ? "https://github.com/goodpixel/content/pull/7\n"
                : args[0] switch
                {
                    "remote" => remote + "\n",
                    "status" => status,
                    _ => string.Empty,
                };
            return Task.FromResult(new ProcessResult(0, output, string.Empty));
        }
    }

    private static SubmitOptions Options(string repo, bool dryRun = false) => new()
    {
        RepoDir = repo,
        Branch = "content/2026-12-winter",
        Title = "Winter puzzles",
        AllowedRepositories = ["goodpixel/content"],
        DryRun = dryRun,
    };

    private static async Task<(ContentRepoFixture Fx, string Rel)> RepoWithNewPackageAsync()
    {
        var fx = new ContentRepoFixture();
        var rel = await fx.AddToRepoAsync("Snow Owl", Guid.NewGuid());
        return (fx, rel);
    }

    [Theory]
    [InlineData("https://github.com/someone/fork.git")]
    [InlineData("https://gitlab.com/goodpixel/content.git")]
    public async Task Remote_outside_allowlist_is_refused_before_any_change(string remote)
    {
        var (fx, rel) = await RepoWithNewPackageAsync();
        using (fx)
        {
            var runner = new FakeRunner(remote, $"?? {rel}\n");
            var ex = await Assert.ThrowsAsync<GeneratorException>(() => new SubmitService(runner).SubmitAsync(Options(fx.Repo), Ct));

            Assert.Equal(ErrorKind.External, ex.Kind);
            Assert.Contains(ex.Code, new[] { "submit.repo_not_allowed", "submit.not_github" });
            Assert.Equal(["git remote get-url origin"], runner.Calls);
        }
    }

    [Fact]
    public async Task Dry_run_lists_commands_without_running_them()
    {
        var (fx, rel) = await RepoWithNewPackageAsync();
        using (fx)
        {
            var runner = new FakeRunner("git@github.com:goodpixel/content.git", $"?? {rel}\n?? notes.txt\n");
            var result = await new SubmitService(runner).SubmitAsync(Options(fx.Repo, dryRun: true), Ct);

            Assert.True(result.DryRun);
            Assert.Equal("goodpixel/content", result.Repository);
            Assert.Equal([rel], result.Paths);
            Assert.Equal(["notes.txt"], result.IgnoredChanges);
            Assert.Contains(result.Commands, c => c.StartsWith("gh pr create --repo", StringComparison.Ordinal));
            Assert.DoesNotContain(result.Commands, c => c.Contains("merge", StringComparison.Ordinal) || c.Contains("--draft", StringComparison.Ordinal));
            Assert.Equal(["git remote get-url origin", "git status --porcelain=v1 --untracked-files=all"], runner.Calls);
        }
    }

    [Theory]
    [InlineData(" M")]
    [InlineData(" D")]
    [InlineData("R ")]
    public async Task Modified_published_package_is_refused(string code)
    {
        var (fx, rel) = await RepoWithNewPackageAsync();
        using (fx)
        {
            var runner = new FakeRunner("https://github.com/goodpixel/content", $"{code} {rel}\n");
            var ex = await Assert.ThrowsAsync<GeneratorException>(() => new SubmitService(runner).SubmitAsync(Options(fx.Repo), Ct));
            Assert.Equal("submit.package_modified", ex.Code);
            Assert.Equal(ErrorKind.Conflict, ex.Kind);
            Assert.DoesNotContain(runner.Calls, c => c.StartsWith("git push", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Success_pushes_branch_and_opens_regular_pull_request_only()
    {
        var (fx, rel) = await RepoWithNewPackageAsync();
        using (fx)
        {
            var runner = new FakeRunner("https://github.com/goodpixel/content.git", $"?? {rel}\n M withdrawn.json\n");
            var result = await new SubmitService(runner).SubmitAsync(Options(fx.Repo), Ct);

            Assert.False(result.DryRun);
            Assert.Equal("https://github.com/goodpixel/content/pull/7", result.PullRequestUrl);
            Assert.Equal([rel, "withdrawn.json"], result.Paths);
            Assert.Equal("git switch -c content/2026-12-winter", runner.Calls[2]);
            Assert.Contains(runner.Calls, c => c == "git push -u origin content/2026-12-winter");
            var gh = Assert.Single(runner.Calls, c => c.StartsWith("gh ", StringComparison.Ordinal));
            Assert.StartsWith("gh pr create --repo goodpixel/content --base main --head content/2026-12-winter", gh, StringComparison.Ordinal);
            Assert.Equal(gh, runner.Calls[^1]);
            Assert.DoesNotContain(runner.Calls, c => c.Contains("merge", StringComparison.Ordinal) || c.Contains("--force", StringComparison.Ordinal) || c.Contains("--draft", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Attach_previews_renders_exact_package_and_opens_regular_pull_request_only()
    {
        var (fx, rel) = await RepoWithNewPackageAsync();
        using (fx)
        {
            var runner = new FakeRunner("https://github.com/goodpixel/content.git", $"?? {rel}\n");
            var result = await new SubmitService(runner).SubmitAsync(Options(fx.Repo) with { AttachPreviews = true }, Ct);
            Assert.Equal(1, result.PreviewAttachments);
            Assert.Contains("Snow Owl", runner.GalleryBody!);
            Assert.Contains("<!-- goodpixel-inline-gallery -->", runner.GalleryBody!);
            Assert.Contains("![Solution](./", runner.GalleryBody!);
            var png = Assert.Single(runner.AttachmentBytes);
            Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png[..8]);
            Assert.Equal([rel], result.Paths);
            Assert.Contains(runner.Calls, c => c.StartsWith("gh pr create --repo", StringComparison.Ordinal) && c.Contains("--attach", StringComparison.Ordinal));
            Assert.DoesNotContain(runner.Calls, c => c.Contains("--draft", StringComparison.Ordinal) || c.Contains("gh pr merge", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Old_gh_rejected_before_changing_git()
    {
        var (fx, rel) = await RepoWithNewPackageAsync();
        using (fx)
        {
            var runner = new FakeRunner("https://github.com/goodpixel/content.git", $"?? {rel}\n", supportsAttachments: false);
            var ex = await Assert.ThrowsAsync<GeneratorException>(() => new SubmitService(runner).SubmitAsync(Options(fx.Repo) with { AttachPreviews = true }, Ct));
            Assert.Equal("external.gh_attach_unavailable", ex.Code);
            Assert.DoesNotContain(runner.Calls, c => c.StartsWith("git switch", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("-bad", "submit.invalid_branch")]
    [InlineData("a..b", "submit.invalid_branch")]
    [InlineData("main", "submit.branch_is_base")]
    public async Task Invalid_branch_fails_before_running_git(string branch, string code)
    {
        var runner = new FakeRunner("https://github.com/goodpixel/content", string.Empty);
        var ex = await Assert.ThrowsAsync<GeneratorException>(() => new SubmitService(runner).SubmitAsync(Options("C:\\nowhere") with { Branch = branch }, Ct));
        Assert.Equal(code, ex.Code);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public void Credentials_in_remote_urls_are_redacted()
    {
        Assert.Equal("https://***@github.com/a/b", SubmitService.Redact("https://user:token@github.com/a/b"));
        Assert.Equal("goodpixel/content", SubmitService.ParseGitHubRepository("https://x-access-token:abc@github.com/goodpixel/content.git"));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
}

public class ContentCheckerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<ContentCheckResult> Check(string repo, string? baseRef = null) => new ContentChecker().CheckAsync(repo, baseRef, Ct);

    [Fact]
    public async Task Valid_repository_passes()
    {
        using var fx = new ContentRepoFixture();
        await fx.AddToRepoAsync("Fox", Guid.NewGuid());
        await fx.AddToRepoAsync("Tree", Guid.NewGuid(), "Nature", 2);
        Git.CommitAll(fx.Repo, "content");

        var result = await Check(fx.Repo);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Code)));
        Assert.Equal(2, result.Packages);
        Assert.Equal(1, result.WithdrawalEntries);
    }

    [Fact]
    public async Task Stray_and_misplaced_files_are_errors()
    {
        using var fx = new ContentRepoFixture();
        var rel = await fx.AddToRepoAsync("Fox", Guid.NewGuid());
        File.WriteAllText(Path.Combine(fx.Repo, "puzzles", "animals", "notes.txt"), "x");
        var wrongDir = Path.Combine(fx.Repo, "puzzles", "nature");
        Directory.CreateDirectory(wrongDir);
        File.Move(Path.Combine(fx.Repo, rel.Replace('/', Path.DirectorySeparatorChar)), Path.Combine(wrongDir, Path.GetFileName(rel)));

        var result = await Check(fx.Repo);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Code == "content.unexpected_file" && e.Path == "puzzles/animals/notes.txt");
        Assert.Contains(result.Errors, e => e.Code == "content.misplaced" && e.Path == "puzzles/nature/" + Path.GetFileName(rel));
    }

    [Fact]
    public async Task Base_comparison_lists_added_packages()
    {
        using var fx = new ContentRepoFixture();
        await fx.AddToRepoAsync("Fox", Guid.NewGuid());
        Git.CommitAll(fx.Repo, "published");
        Git.Run(fx.Repo, "switch", "-q", "-c", "pr");
        var added = await fx.AddToRepoAsync("Owl", Guid.NewGuid(), seed: 2);
        Git.CommitAll(fx.Repo, "new owl");

        var result = await Check(fx.Repo, "main");

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Code)));
        Assert.Equal(2, result.Packages);
        Assert.Equal(added, Assert.Single(result.Added).Path);
    }

    [Fact]
    public async Task Modified_published_package_is_an_error()
    {
        using var fx = new ContentRepoFixture();
        var id = Guid.NewGuid();
        var rel = await fx.AddToRepoAsync("Fox", id);
        Git.CommitAll(fx.Repo, "published");
        Git.Run(fx.Repo, "switch", "-q", "-c", "pr");
        var full = Path.Combine(fx.Repo, rel.Replace('/', Path.DirectorySeparatorChar));
        File.Delete(full);
        await fx.AddToRepoAsync("Fox", id, seed: 7);
        Git.CommitAll(fx.Repo, "edit fox");

        var result = await Check(fx.Repo, "main");

        Assert.Contains(result.Errors, e => e.Code == "content.package_modified" && e.Path == rel);
    }

    [Fact]
    public async Task Deleting_a_package_requires_a_withdrawal_entry()
    {
        using var fx = new ContentRepoFixture();
        var id = Guid.NewGuid();
        var rel = await fx.AddToRepoAsync("Fox", id);
        Git.CommitAll(fx.Repo, "published");
        Git.Run(fx.Repo, "switch", "-q", "-c", "pr");
        File.Delete(Path.Combine(fx.Repo, rel.Replace('/', Path.DirectorySeparatorChar)));
        Git.CommitAll(fx.Repo, "delete fox");

        var deleted = await Check(fx.Repo, "main");
        Assert.Contains(deleted.Errors, e => e.Code == "content.package_deleted" && e.Path == rel);

        fx.WriteWithdrawn(ContentRepoFixture.Revoke(1, ContentRepoFixture.WithdrawnId), ContentRepoFixture.Revoke(2, id, "retire", "old"));
        Git.CommitAll(fx.Repo, "retire fox");

        var retired = await Check(fx.Repo, "main");
        Assert.True(retired.Success, string.Join("; ", retired.Errors.Select(e => e.Code)));
        Assert.Equal(2, retired.WithdrawalEntries);
    }

    [Fact]
    public async Task Rewriting_withdrawal_history_is_an_error()
    {
        using var fx = new ContentRepoFixture();
        Git.Run(fx.Repo, "switch", "-q", "-c", "pr");
        fx.WriteWithdrawn(ContentRepoFixture.Revoke(1, ContentRepoFixture.WithdrawnId, "retire"));
        Git.CommitAll(fx.Repo, "rewrite");

        var result = await Check(fx.Repo, "main");

        Assert.Contains(result.Errors, e => e.Code == "content.withdrawn_rewritten");
    }

    [Fact]
    public async Task Missing_puzzles_directory_and_bad_base_are_reported()
    {
        using var tmp = new TempDir();
        var result = await Check(tmp.Path);
        Assert.Contains(result.Errors, e => e.Code == "content.no_puzzles_dir");
        Assert.Contains(result.Warnings, w => w.Code == "content.withdrawn_missing");

        var ex = await Assert.ThrowsAsync<GeneratorException>(() => Check(tmp.Path, "--output=x"));
        Assert.Equal("options.invalid_base", ex.Code);
    }
}
