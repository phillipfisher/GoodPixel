using System.Text.Json;

namespace GoodPixel.Generator.Cli.Tests;

public class CliTests
{
    [Fact]
    public async Task Version_and_help_exit_zero()
    {
        var version = await Cli.Run("--version");
        Assert.Equal(0, version.ExitCode);
        Assert.False(string.IsNullOrWhiteSpace(version.Stdout));

        var help = await Cli.Run("--help");
        Assert.Equal(0, help.ExitCode);
        Assert.Contains("generate", help.Stdout, StringComparison.Ordinal);
        Assert.Contains("check-content", help.Stdout, StringComparison.Ordinal);

        Assert.Equal(0, (await Cli.Run("generate", "--help")).ExitCode);
    }

    [Theory]
    [InlineData("frobnicate", "--json")]
    [InlineData("generate", "--json")]
    [InlineData("generate", "x.png", "--name", "A", "--category", "B", "--width", "abc", "--json")]
    [InlineData("--json", "validate")]
    public async Task Parse_errors_exit_2_with_one_envelope(params string[] args)
    {
        var run = await Cli.Run(args);

        Assert.Equal(2, run.ExitCode);
        Assert.Contains("usage.invalid", run.ErrorCodes());
        Assert.Equal(JsonValueKind.Null, run.Envelope().GetProperty("result").ValueKind);
        Assert.Equal(string.Empty, run.Stderr);
    }

    [Fact]
    public async Task Parse_error_in_human_mode_goes_to_stderr()
    {
        var run = await Cli.Run("generate");
        Assert.Equal(2, run.ExitCode);
        Assert.Equal(string.Empty, run.Stdout);
        Assert.Contains("error [usage.invalid]", run.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Generate_json_creates_then_reports_unchanged_and_conflict()
    {
        using var tmp = new TempDir();
        var src = Cli.WritePhoto(tmp.File("a.png"));
        var outDir = tmp.File("out");

        var first = await Cli.Run([.. Cli.GenerateArgs(src, outDir), "--json"]);
        Assert.Equal(0, first.ExitCode);
        var env = first.Envelope();
        Assert.Equal("generate", env.GetProperty("command").GetString());
        var result = env.GetProperty("result");
        Assert.Equal("created", result.GetProperty("status").GetString());
        Assert.Equal(Cli.FixedId, result.GetProperty("puzzleId").GetString());
        var output = result.GetProperty("output").GetString()!;
        Assert.True(File.Exists(output));
        var bytes = File.ReadAllBytes(output);

        var again = await Cli.Run([.. Cli.GenerateArgs(src, outDir), "--json"]);
        Assert.Equal(0, again.ExitCode);
        Assert.Equal("unchanged", again.Envelope().GetProperty("result").GetProperty("status").GetString());

        var other = Cli.WritePhoto(tmp.File("b.png"), seed: 2);
        var conflict = await Cli.Run([.. Cli.GenerateArgs(other, outDir), "--json"]);
        Assert.Equal(5, conflict.ExitCode);
        Assert.Contains("output.conflict", conflict.ErrorCodes());
        Assert.Equal(bytes, File.ReadAllBytes(output));
        Assert.Single(Directory.GetFiles(outDir));
    }

    [Fact]
    public async Task Generate_dry_run_writes_nothing()
    {
        using var tmp = new TempDir();
        var src = Cli.WritePhoto(tmp.File("a.png"));

        var run = await Cli.Run([.. Cli.GenerateArgs(src, tmp.File("out")), "--dry-run", "--preview-dir", tmp.File("previews"), "--json"]);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("dry-run", run.Envelope().GetProperty("result").GetProperty("status").GetString());
        Assert.False(Directory.Exists(tmp.File("out")));
        Assert.False(Directory.Exists(tmp.File("previews")));
    }

    [Fact]
    public async Task Missing_source_and_invalid_options_exit_2()
    {
        using var tmp = new TempDir();
        var missing = await Cli.Run([.. Cli.GenerateArgs(tmp.File("missing.png"), tmp.File("out")), "--json"]);
        Assert.Equal(2, missing.ExitCode);
        Assert.Contains("source.not_found", missing.ErrorCodes());

        var src = Cli.WritePhoto(tmp.File("a.png"));
        var both = await Cli.Run([.. Cli.GenerateArgs(src, tmp.File("out")), "--width", "16", "--json"]);
        Assert.Equal(2, both.ExitCode);
        Assert.Contains("options.preset_and_custom", both.ErrorCodes());
        Assert.False(Directory.Exists(tmp.File("out")));
    }

    [Fact]
    public async Task Corrupt_source_is_a_validation_failure()
    {
        using var tmp = new TempDir();
        File.WriteAllText(tmp.File("bad.png"), "not an image");
        var run = await Cli.Run([.. Cli.GenerateArgs(tmp.File("bad.png"), tmp.File("out")), "--json"]);
        Assert.Equal(3, run.ExitCode);
        Assert.Single(run.ErrorCodes());
    }

    [Fact]
    public async Task Human_mode_sends_warnings_and_errors_to_stderr()
    {
        using var tmp = new TempDir();
        var src = Cli.WritePhoto(tmp.File("a.png"), 64, 64);

        // A 64x64 photo forced to 300x300 cells triggers compatibility review warnings.
        var ok = await Cli.Run("generate", src, "--name", "Big", "--category", "Animals", "--width", "300", "--height", "300", "--colors", "100", "--output-dir", tmp.File("out"));
        Assert.Equal(0, ok.ExitCode);
        Assert.StartsWith("Created: ", ok.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("warning [", ok.Stdout, StringComparison.Ordinal);
        Assert.Contains("warning [", ok.Stderr, StringComparison.Ordinal);

        var failed = await Cli.Run([.. Cli.GenerateArgs(tmp.File("missing.png"), tmp.File("out"))]);
        Assert.Equal(2, failed.ExitCode);
        Assert.Equal(string.Empty, failed.Stdout);
        Assert.Contains("error [source.not_found]", failed.Stderr, StringComparison.Ordinal);

        var quiet = await Cli.Run([.. Cli.GenerateArgs(src, tmp.File("out2")), "--quiet"]);
        Assert.Equal(0, quiet.ExitCode);
        Assert.Equal(string.Empty, quiet.Stdout);
    }

    private static async Task<string> MakePackage(TempDir tmp, string dir = "pkgs", string name = "Test Fox", string id = Cli.FixedId, int seed = 1)
    {
        var src = Cli.WritePhoto(tmp.File($"src-{seed}.png"), seed: seed);
        var run = await Cli.Run([.. Cli.GenerateArgs(src, tmp.File(dir), name, id), "--json"]);
        Assert.Equal(0, run.ExitCode);
        return run.Envelope().GetProperty("result").GetProperty("output").GetString()!;
    }

    [Fact]
    public async Task Validate_inspect_and_preview_emit_envelopes()
    {
        using var tmp = new TempDir();
        var pkg = await MakePackage(tmp);

        var validate = await Cli.Run("validate", tmp.File("pkgs"), "--json");
        Assert.Equal(0, validate.ExitCode);
        Assert.Equal("validate", validate.Envelope().GetProperty("command").GetString());

        var inspect = await Cli.Run("inspect", pkg, "--json");
        Assert.Equal(0, inspect.ExitCode);
        var info = inspect.Envelope().GetProperty("result");
        Assert.Equal(Cli.FixedId, info.GetProperty("puzzleId").GetString());
        Assert.Equal("beginner", info.GetProperty("difficulty").GetString());

        var png = tmp.File("preview.png");
        var preview = await Cli.Run("preview", pkg, "--output", png, "--scale", "4", "--json");
        Assert.Equal(0, preview.ExitCode);
        preview.Envelope();
        var decoded = Formats.Png.PngDecoder.Decode(File.ReadAllBytes(png));
        Assert.Equal((64, 64), (decoded.Width, decoded.Height));
    }

    [Fact]
    public async Task Invalid_package_exits_3_and_uuid_conflict_exits_5()
    {
        using var tmp = new TempDir();
        await MakePackage(tmp);
        Directory.CreateDirectory(tmp.File("bad"));
        File.WriteAllBytes(tmp.File("bad", "junk.goodpixel"), []);

        var invalid = await Cli.Run("validate", tmp.File("bad", "junk.goodpixel"), "--json");
        Assert.Equal(3, invalid.ExitCode);
        Assert.NotEmpty(invalid.ErrorCodes());
        Assert.Equal(3, (await Cli.Run("inspect", tmp.File("bad", "junk.goodpixel"), "--json")).ExitCode);

        await MakePackage(tmp, "other", "Different", Cli.FixedId, seed: 5);
        var conflict = await Cli.Run("validate", tmp.File("other"), "--against", tmp.File("pkgs"), "--json");
        Assert.Equal(5, conflict.ExitCode);
        Assert.Contains("collection.uuid_conflict", conflict.ErrorCodes());

        var dupes = await Cli.Run("duplicates", tmp.File("other"), "--against", tmp.File("pkgs"), "--json");
        Assert.Equal(5, dupes.ExitCode);
        dupes.Envelope();
    }

    [Fact]
    public async Task Batch_inventory_and_duplicates_emit_envelopes()
    {
        using var tmp = new TempDir();
        Cli.WritePhoto(tmp.File("art", "a.png"));
        Cli.WritePhoto(tmp.File("art", "b.png"), seed: 2);
        var manifest = tmp.File("batch.json");
        File.WriteAllText(manifest, """
            {"version":"1.0","defaults":{"category":"Animals","difficulty":"beginner","datePublished":"2026-12-01"},
             "puzzles":[{"source":"art/a.png","name":"Alpha"},{"source":"art/b.png","name":"=Beta"}]}
            """);

        var batch = await Cli.Run("batch", manifest, "--output-dir", tmp.File("out"), "--json");
        Assert.Equal(0, batch.ExitCode);
        Assert.Equal("batch", batch.Envelope().GetProperty("command").GetString());
        Assert.Equal(2, Directory.GetFiles(tmp.File("out")).Length);

        var rerun = await Cli.Run("batch", manifest, "--output-dir", tmp.File("out"), "--json");
        Assert.Equal(0, rerun.ExitCode);
        Assert.Equal(2, rerun.Envelope().GetProperty("result").GetProperty("unchanged").GetInt32());

        var csv = tmp.File("inv.csv");
        var inventory = await Cli.Run("inventory", tmp.File("out"), "--csv", csv, "--json");
        Assert.Equal(0, inventory.ExitCode);
        inventory.Envelope();
        Assert.Contains(",'=Beta,", File.ReadAllText(csv), StringComparison.Ordinal);

        var dupes = await Cli.Run("duplicates", tmp.File("out"), "--json");
        Assert.Equal(0, dupes.ExitCode);
        dupes.Envelope();

        File.WriteAllText(manifest, "{\"version\":\"1.0\",\"puzzles\":[],\"x\":1}");
        var bad = await Cli.Run("batch", manifest, "--output-dir", tmp.File("out"), "--json");
        Assert.Equal(2, bad.ExitCode);
        Assert.Contains("batch.unknown_field", bad.ErrorCodes());
    }

    [Fact]
    public async Task Stage_and_submit_refuse_bad_inputs_with_envelopes()
    {
        using var tmp = new TempDir();
        var pkg = await MakePackage(tmp);
        Directory.CreateDirectory(tmp.File("notgit"));

        var stage = await Cli.Run("stage", pkg, "--repo-dir", tmp.File("notgit"), "--json");
        Assert.Equal(2, stage.ExitCode);
        Assert.Contains("content.not_git", stage.ErrorCodes());

        var submit = await Cli.Run("submit", "--repo-dir", tmp.File("notgit"), "--branch", "-bad", "--title", "T", "--json");
        Assert.Equal(2, submit.ExitCode);
        Assert.Contains("submit.invalid_branch", submit.ErrorCodes());
    }

    [Fact]
    public async Task Check_content_reports_valid_and_invalid_repositories()
    {
        using var tmp = new TempDir();
        var repo = tmp.File("repo");
        Directory.CreateDirectory(Path.Combine(repo, "puzzles"));
        Cli.Git(repo, "init", "-q", "-b", "main");
        Cli.Git(repo, "config", "user.name", "GoodPixel Tests");
        Cli.Git(repo, "config", "user.email", "tests@example.invalid");
        Cli.Git(repo, "config", "commit.gpgsign", "false");
        File.WriteAllText(Path.Combine(repo, "withdrawn.json"), "{\"version\":\"1.0\",\"entries\":[]}");
        File.WriteAllText(Path.Combine(repo, "categories.json"), "{\"version\":\"1.0\",\"categories\":[\"Animals\"]}");
        File.WriteAllText(Path.Combine(repo, "puzzles", ".gitkeep"), string.Empty);
        Cli.Git(repo, "add", "-A");
        Cli.Git(repo, "commit", "-q", "-m", "init");
        Cli.Git(repo, "switch", "-q", "-c", "pr");

        var pkg = await MakePackage(tmp);
        var staged = await Cli.Run("stage", pkg, "--repo-dir", repo, "--json");
        Assert.Equal(0, staged.ExitCode);
        Cli.Git(repo, "add", "-A");
        Cli.Git(repo, "commit", "-q", "-m", "add");

        var ok = await Cli.Run("check-content", repo, "--base", "main", "--json");
        Assert.Equal(0, ok.ExitCode);
        var result = ok.Envelope().GetProperty("result");
        Assert.Equal("check-content", ok.Envelope().GetProperty("command").GetString());
        Assert.Equal(1, result.GetProperty("packages").GetInt32());
        Assert.Equal(1, result.GetProperty("added").GetArrayLength());

        File.WriteAllText(Path.Combine(repo, "puzzles", "notes.txt"), "stray");
        var bad = await Cli.Run("check-content", repo, "--json");
        Assert.Equal(3, bad.ExitCode);
        Assert.Contains("content.unexpected_file", bad.ErrorCodes());
    }
}
