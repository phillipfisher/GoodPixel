using GoodPixel.Core;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Png;
using GoodPixel.Generator.Packages;

namespace GoodPixel.Generator.Compatibility.Tests;

public sealed class CompatibilityTests : IDisposable
{
    private static readonly Guid FixedId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private static readonly DateTimeOffset FixedDate = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "goodpixel-compat-tests", Guid.NewGuid().ToString("N"));

    public CompatibilityTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static RgbaImage Photo(int w, int h, int seed, bool transparentBorder = false)
    {
        var rng = new Random(seed);
        var img = RgbaImage.Create(w, h);
        var border = w / 8;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var clear = transparentBorder && (x < border || y < border || x >= w - border || y >= h - border);
                img.SetPixel(
                    x,
                    y,
                    (byte)Math.Clamp((x * 255 / w) + rng.Next(-25, 26), 0, 255),
                    (byte)Math.Clamp((y * 255 / h) + rng.Next(-25, 26), 0, 255),
                    (byte)Math.Clamp(((x + y) * 255 / (w + h)) + rng.Next(-25, 26), 0, 255),
                    clear ? (byte)0 : (byte)255);
            }
        }

        return img;
    }

    private async Task<GenerateResult> Generate(RgbaImage art, ImageOptions options, string name, Guid? id = null)
    {
        var src = Path.Combine(_dir, name + ".png");
        File.WriteAllBytes(src, PngEncoder.Encode(art, allowIndexed: false));
        var request = new GenerateRequest
        {
            SourcePath = src,
            Name = name,
            Category = "Animals",
            Tags = ["compat"],
            Image = options,
            DatePublished = FixedDate,
            DateIsDateOnly = true,
            PuzzleId = id ?? Guid.NewGuid(),
            OutputDirectory = Path.Combine(_dir, "out"),
        };
        return await new PuzzleGenerator().GenerateAsync(request, TestContext.Current.CancellationToken);
    }

    private static void PlayToCompletion(PuzzleImage puzzle)
    {
        var board = new PaintBoard(puzzle);
        var last = PaintOutcome.NotPlayable;
        var playable = 0;
        for (var y = 0; y < puzzle.Height; y++)
        {
            for (var x = 0; x < puzzle.Width; x++)
            {
                var target = puzzle.TargetAt(x, y);
                if (target == PuzzleImage.Transparent)
                {
                    Assert.Equal(PaintOutcome.NotPlayable, board.Paint(x, y, 0, smartFill: false));
                    continue;
                }

                if (playable == 0 && puzzle.Palette.Count > 1)
                {
                    var wrong = (target + 1) % puzzle.Palette.Count;
                    Assert.Equal(PaintOutcome.Wrong, board.Paint(x, y, wrong, smartFill: false));
                    Assert.Equal(1, board.WrongCount);
                }

                playable++;
                Assert.False(board.IsComplete);
                last = board.Paint(x, y, target, smartFill: false);
                Assert.NotEqual(PaintOutcome.Wrong, last);
            }
        }

        Assert.Equal(puzzle.PlayableCount, playable);
        Assert.Equal(PaintOutcome.Completed, last);
        Assert.True(board.IsComplete);
        Assert.Equal(0, board.WrongCount);
        for (var c = 0; c < puzzle.Palette.Count; c++)
        {
            Assert.True(board.IsColorComplete(c));
        }
    }

    [Theory]
    [InlineData(Difficulty.Beginner)]
    [InlineData(Difficulty.Easy)]
    [InlineData(Difficulty.Medium)]
    [InlineData(Difficulty.Hard)]
    [InlineData(Difficulty.Expert)]
    public async Task Every_preset_is_readable_and_playable_to_completion(Difficulty preset)
    {
        var result = await Generate(Photo(300, 300, (int)preset + 1), new ImageOptions { Difficulty = preset }, preset.ToString());

        var package = PuzzlePackageReader.Read(File.ReadAllBytes(result.Output!));

        Assert.Equal(FixedDate, package.Metadata.DatePublished);
        Assert.Equal(result.PuzzleId, package.PuzzleId.ToString());
        Assert.Equal(preset, package.Image.Difficulty);
        Assert.Equal(result.Sha256, package.Sha256);
        Assert.DoesNotContain(result.Warnings, w => w.Code == "difficulty.mismatch");
        PlayToCompletion(package.Image);
    }

    [Fact]
    public async Task Transparent_cells_are_not_playable_and_puzzle_still_completes()
    {
        var result = await Generate(Photo(64, 64, 9, transparentBorder: true), new ImageOptions { Width = 32, Height = 32, Colors = 12, Mode = ProcessingMode.Photo }, "Framed");

        var package = PuzzlePackageReader.Read(File.ReadAllBytes(result.Output!));

        Assert.True(package.Image.PlayableCount < 32 * 32);
        Assert.Equal(result.TransparentPixels, (32 * 32) - package.Image.PlayableCount);
        PlayToCompletion(package.Image);
    }

    [Fact]
    public async Task Generator_output_round_trips_through_game_reader_and_writer()
    {
        var result = await Generate(Photo(48, 40, 3), new ImageOptions { Width = 24, Height = 20, Colors = 10 }, "Round Trip", FixedId);
        var bytes = File.ReadAllBytes(result.Output!);

        var package = PuzzlePackageReader.Read(bytes);
        var rewritten = PuzzlePackageWriter.Write(package.PuzzleId, package.Metadata, package.Image);

        Assert.Equal(bytes, rewritten);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GoodPixel.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("GoodPixel.slnx not found above the test output directory.");
    }

    [Fact]
    public void Starter_packages_validate_and_inspect_with_the_generator()
    {
        var starter = Path.Combine(RepoRoot(), "assets", "puzzles");

        var report = PackageValidator.Validate(starter, recursive: false, ct: TestContext.Current.CancellationToken);

        Assert.True(report.Success, string.Join("; ", report.Packages.SelectMany(p => p.Errors).Concat(report.CollectionErrors).Select(e => $"{e.Path}: {e.Code}")));
        Assert.Equal(5, report.Summary.Valid);
        Assert.Equal(0, report.Summary.Invalid);

        foreach (var file in Directory.GetFiles(starter, "*.goodpixel"))
        {
            var info = PackageInspector.InspectFile(file);
            Assert.True(info.Valid);
            Assert.StartsWith(info.Difficulty!, Path.GetFileName(file), StringComparison.Ordinal);
            var package = PuzzlePackageReader.Read(File.ReadAllBytes(file));
            Assert.Equal(info.Sha256, package.Sha256);
            Assert.Equal(info.PlayablePixels, package.Image.PlayableCount);
        }
    }
}
