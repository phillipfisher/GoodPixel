using System.Text;
using GoodPixel.Generator.Batch;

namespace GoodPixel.Generator.Tests;

public class BatchTests
{
    private static BatchManifest Parse(string json, string dir) => BatchManifestParser.Parse(Encoding.UTF8.GetBytes(json), Path.Combine(dir, "batch.json"));

    private static string Error(string json)
    {
        using var tmp = new TempDir();
        var ex = Assert.Throws<GeneratorException>(() => Parse(json, tmp.Path));
        Assert.Equal(ErrorKind.InvalidOptions, ex.Kind);
        return ex.Code;
    }

    private const string Job = """{"source":"a.png","name":"A","category":"Animals","difficulty":"beginner"}""";

    [Theory]
    [InlineData("""{"version":"1.0","puzzles":[JOB],"extra":1}""", "batch.unknown_field")]
    [InlineData("""{"puzzles":[JOB]}""", "batch.version_missing")]
    [InlineData("""{"version":"2.0","puzzles":[JOB]}""", "batch.unsupported_version")]
    [InlineData("""{"version":"1.0","puzzles":[]}""", "batch.no_puzzles")]
    [InlineData("""{"version":"1.0","version":"1.0","puzzles":[JOB]}""", "batch.malformed_json")]
    [InlineData("""{"version":"1.0","puzzles":[JOB""", "batch.malformed_json")]
    [InlineData("""{"version":"1.0","defaults":{"name":"x"},"puzzles":[JOB]}""", "batch.invalid_default")]
    [InlineData("""{"version":"1.0","defaults":{"colour":"x"},"puzzles":[JOB]}""", "batch.unknown_field")]
    [InlineData("""{"version":"1.0","puzzles":[{"source":"a.png","name":"A","category":"Animals","difficulty":"beginner","typo":1}]}""", "batch.unknown_field")]
    [InlineData("""{"version":"1.0","puzzles":[{"name":"A","category":"Animals","difficulty":"beginner"}]}""", "batch.field_missing")]
    [InlineData("""{"version":"1.0","puzzles":[{"source":"a.png","name":"A","category":"Animals","difficulty":"beginner","width":16}]}""", "options.preset_and_custom")]
    [InlineData("""{"version":"1.0","puzzles":[{"source":"a.png","name":"A","category":"Animals","difficulty":"legendary"}]}""", "batch.invalid_field")]
    [InlineData("""{"version":"1.0","puzzles":[{"source":"a.png","name":"A","category":"Animals","width":"16","height":16,"colors":4}]}""", "batch.invalid_field")]
    [InlineData("""{"version":"1.0","puzzles":[{"source":"a.png","name":"A","category":"Animals","difficulty":"easy","output":"../escape.goodpixel"}]}""", "batch.unsafe_output")]
    [InlineData("""{"version":"1.0","puzzles":[{"source":"a.png","name":"A","category":"Animals","difficulty":"easy","output":"C:/x.goodpixel"}]}""", "batch.unsafe_output")]
    [InlineData("""{"version":"1.0","puzzles":[{"source":"a.png","name":"A","category":"Animals","difficulty":"easy","output":"x.zip"}]}""", "batch.unsafe_output")]
    [InlineData("""{"version":"1.0","puzzles":[{"source":"a.png","name":"A","category":"Animals","difficulty":"easy","output":"X.goodpixel"},{"source":"b.png","name":"B","category":"Animals","difficulty":"easy","output":"x.goodpixel"}]}""", "batch.duplicate_output")]
    [InlineData("""{"version":"1.0","puzzles":[{"source":"a.png","name":"A","category":"Animals","difficulty":"easy","id":"0f8fad5b-d9cb-469f-a165-70867728950e"},{"source":"b.png","name":"B","category":"Animals","difficulty":"easy","id":"0f8fad5b-d9cb-469f-a165-70867728950e"}]}""", "batch.duplicate_id")]
    [InlineData("""{"version":"1.0","puzzles":[{"source":"a.png","name":"A","category":"Animals","difficulty":"easy","id":"nope"}]}""", "options.invalid_id")]
    [InlineData("""{"version":"1.0","puzzles":[{"source":"a.png","name":"","category":"Animals","difficulty":"easy"}]}""", "metadata.name_missing")]
    public void Invalid_manifests_fail_before_any_work(string json, string code)
    {
        Assert.Equal(code, Error(json.Replace("JOB", Job, StringComparison.Ordinal)));
    }

    [Fact]
    public void Manifest_with_utf8_bom_is_accepted()
    {
        using var tmp = new TempDir();
        var json = Encoding.UTF8.GetBytes("""{"version":"1.0","puzzles":[JOB]}""".Replace("JOB", Job, StringComparison.Ordinal));
        var m = BatchManifestParser.Parse([0xEF, 0xBB, 0xBF, .. json], Path.Combine(tmp.Path, "batch.json"));
        Assert.Single(m.Jobs);
    }

    [Fact]
    public void Defaults_apply_and_jobs_override_sizing_style_and_paths_resolve_against_manifest()
    {
        using var tmp = new TempDir();
        var m = Parse(
            """
            {"version":"1.0","defaults":{"category":"Animals","difficulty":"easy","tags":["Zoo"],"datePublished":"2026-01-02"},
             "puzzles":[
               {"source":"art/a.png","name":"A"},
               {"source":"b.png","name":"B","width":20,"height":10,"colors":6,"category":"Food","crop":[1,2,3,4]}
             ]}
            """,
            tmp.Path);

        Assert.Equal(Path.Combine(tmp.Path, "art", "a.png"), m.Jobs[0].Source);
        Assert.Equal(Core.Difficulty.Easy, m.Jobs[0].Image.Difficulty);
        Assert.Equal(["zoo"], m.Jobs[0].Tags);
        Assert.True(m.Jobs[0].DateIsDateOnly);
        Assert.Null(m.Jobs[1].Image.Difficulty);
        Assert.Equal((20, 10, 6), (m.Jobs[1].Image.Width, m.Jobs[1].Image.Height, m.Jobs[1].Image.Colors));
        Assert.Equal("Food", m.Jobs[1].Category);
        Assert.Equal(new SourceRect(1, 2, 3, 4), m.Jobs[1].Image.Crop);
    }

    private static string WriteManifest(TempDir tmp, IEnumerable<string> jobs)
    {
        var path = tmp.File("batch.json");
        File.WriteAllText(path, "{\"version\":\"1.0\",\"defaults\":{\"category\":\"Animals\",\"datePublished\":\"2026-12-01\"},\"puzzles\":[" + string.Join(",", jobs) + "]}");
        return path;
    }

    private static string JobJson(string source, string name, string sizing = "\"difficulty\":\"beginner\"") =>
        $"{{\"source\":\"{source}\",\"name\":\"{name}\",{sizing}}}";

    [Fact]
    public async Task Receipts_make_reruns_idempotent()
    {
        using var tmp = new TempDir();
        Art.WritePng(tmp.File("a.png"), Art.Photo(32, 32, 1));
        Art.WritePng(tmp.File("b.png"), Art.Sprite(2));
        var manifest = BatchManifestParser.Load(WriteManifest(tmp, [JobJson("a.png", "Alpha"), JobJson("b.png", "Beta", "\"width\":16,\"height\":16,\"colors\":8")]));
        var options = new BatchOptions { OutputDirectory = tmp.File("out"), Jobs = 2 };
        var runner = new BatchRunner();

        var first = await runner.RunAsync(manifest, options, TestContext.Current.CancellationToken);
        Assert.True(first.Success);
        Assert.Equal(2, first.Created);
        Assert.True(File.Exists(tmp.File("batch.json.receipts.json")));

        var second = await runner.RunAsync(manifest, options, TestContext.Current.CancellationToken);
        Assert.True(second.Success);
        Assert.Equal(0, second.Created);
        Assert.Equal(2, second.Unchanged);
        Assert.Equal(first.Jobs.Select(j => j.Result!.PuzzleId), second.Jobs.Select(j => j.Result!.PuzzleId));
        Assert.Equal(2, Directory.GetFiles(tmp.File("out")).Length);
    }

    [Fact]
    public async Task Receipts_inside_output_directory_are_refused()
    {
        using var tmp = new TempDir();
        Art.WritePng(tmp.File("a.png"), Art.Photo(16, 16));
        var manifest = BatchManifestParser.Load(WriteManifest(tmp, [JobJson("a.png", "Alpha")]));

        var ex = await Assert.ThrowsAsync<GeneratorException>(() => new BatchRunner().RunAsync(manifest, new BatchOptions { OutputDirectory = tmp.File("out"), ReceiptPath = tmp.File("out", "r.json") }, TestContext.Current.CancellationToken));
        Assert.Equal("batch.receipt_in_output", ex.Code);
    }

    [Fact]
    public async Task Missing_source_fails_before_any_write()
    {
        using var tmp = new TempDir();
        Art.WritePng(tmp.File("a.png"), Art.Photo(16, 16));
        var manifest = BatchManifestParser.Load(WriteManifest(tmp, [JobJson("a.png", "Alpha"), JobJson("missing.png", "Gone")]));

        var ex = await Assert.ThrowsAsync<GeneratorException>(() => new BatchRunner().RunAsync(manifest, new BatchOptions { OutputDirectory = tmp.File("out") }, TestContext.Current.CancellationToken));
        Assert.Equal("source.not_found", ex.Code);
        Assert.Empty(Art.FilesIn(tmp.File("out")));
    }

    private static BatchManifest FailingManifest(TempDir tmp)
    {
        File.WriteAllBytes(tmp.File("bad.png"), "not an image at all"u8.ToArray());
        Art.WritePng(tmp.File("a.png"), Art.Photo(16, 16, 1));
        Art.WritePng(tmp.File("b.png"), Art.Photo(16, 16, 2));
        return BatchManifestParser.Load(WriteManifest(tmp, [JobJson("bad.png", "Bad"), JobJson("a.png", "Alpha"), JobJson("b.png", "Beta")]));
    }

    [Fact]
    public async Task Fail_fast_marks_later_jobs_skipped()
    {
        using var tmp = new TempDir();
        var result = await new BatchRunner().RunAsync(FailingManifest(tmp), new BatchOptions { OutputDirectory = tmp.File("out"), Jobs = 1 }, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(["failed", "skipped", "skipped"], result.Jobs.Select(j => j.Status));
        Assert.Equal("source.unsupported", result.Jobs[0].Error!.Code);
        Assert.Equal((1, 2, 0), (result.Failed, result.Skipped, result.Created));
        Assert.Empty(Art.FilesIn(tmp.File("out")));
    }

    [Fact]
    public async Task Continue_on_error_runs_remaining_jobs()
    {
        using var tmp = new TempDir();
        var result = await new BatchRunner().RunAsync(FailingManifest(tmp), new BatchOptions { OutputDirectory = tmp.File("out"), Jobs = 1, ContinueOnError = true }, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(["failed", "created", "created"], result.Jobs.Select(j => j.Status));
        Assert.Equal(2, Directory.GetFiles(tmp.File("out")).Length);
    }

    [Fact]
    public async Task Dry_run_batch_writes_nothing()
    {
        using var tmp = new TempDir();
        Art.WritePng(tmp.File("a.png"), Art.Photo(16, 16));
        var manifest = BatchManifestParser.Load(WriteManifest(tmp, [JobJson("a.png", "Alpha")]));

        var result = await new BatchRunner().RunAsync(manifest, new BatchOptions { OutputDirectory = tmp.File("out"), DryRun = true }, TestContext.Current.CancellationToken);

        Assert.Equal("dry-run", Assert.Single(result.Jobs).Status);
        Assert.Null(result.ReceiptPath);
        Assert.False(Directory.Exists(tmp.File("out")));
        Assert.False(File.Exists(tmp.File("batch.json.receipts.json")));
    }

    [Fact]
    public async Task Batch_of_26_mixed_jobs_completes()
    {
        using var tmp = new TempDir();
        var jobs = new List<string>();
        string[] sizing =
        [
            "\"difficulty\":\"beginner\"",
            "\"difficulty\":\"easy\"",
            "\"width\":24,\"height\":16,\"colors\":10",
            "\"width\":20,\"height\":20,\"colors\":6,\"fit\":\"contain\"",
        ];
        for (var i = 0; i < 26; i++)
        {
            var file = $"art/img-{i:00}.png";
            Art.WritePng(tmp.File("art", $"img-{i:00}.png"), i % 3 == 0 ? Art.Sprite(1 + (i % 4)) : Art.Photo(16 + (i * 2), 16 + i, seed: i));
            jobs.Add(JobJson(file, $"Puzzle {i}", sizing[i % sizing.Length]));
        }

        var manifest = BatchManifestParser.Load(WriteManifest(tmp, jobs));
        var started = System.Diagnostics.Stopwatch.StartNew();
        var result = await new BatchRunner().RunAsync(manifest, new BatchOptions { OutputDirectory = tmp.File("out"), Jobs = 4 }, TestContext.Current.CancellationToken);

        Assert.True(result.Success, string.Join("; ", result.Jobs.Where(j => j.Error is not null).Select(j => j.Error!.Message)));
        Assert.Equal(26, result.Created);
        Assert.Equal(26, Directory.GetFiles(tmp.File("out")).Length);
        Assert.Equal(26, result.Jobs.Select(j => j.Result!.PuzzleId).Distinct().Count());
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(60), $"Batch took {started.Elapsed}.");
    }
}
