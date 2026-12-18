using GoodPixel.Core;
using GoodPixel.Formats.Png;
using GoodPixel.Generator.Imaging;
using GoodPixel.Generator.IO;
using GoodPixel.Generator.Preview;

namespace GoodPixel.Generator.Tests;

public class MetadataAndNamesTests
{
    [Fact]
    public void Metadata_is_normalized()
    {
        var m = MetadataRules.Normalize("  Red \t  Fox  ", " Animals ", ["Forest", "forest", " Night Sky ", "FOREST"]);

        Assert.Equal("Red Fox", m.Name);
        Assert.Equal("Animals", m.Category);
        Assert.Equal(["forest", "night sky"], m.Tags);
    }

    [Theory]
    [InlineData(null, "c", "metadata.name_missing")]
    [InlineData("   ", "c", "metadata.name_missing")]
    [InlineData("Bad\u0007Name", "c", "metadata.name_invalid")]
    [InlineData("Zero\u200BWidth", "c", "metadata.name_invalid")]
    [InlineData("n", "", "metadata.category_missing")]
    public void Invalid_metadata_is_rejected(string? name, string category, string code)
    {
        var ex = Assert.Throws<GeneratorException>(() => MetadataRules.Normalize(name, category, []));
        Assert.Equal(code, ex.Code);
        Assert.Equal(ErrorKind.InvalidOptions, ex.Kind);
    }

    [Fact]
    public void Metadata_length_and_count_limits_are_enforced()
    {
        Assert.Equal("metadata.name_too_long", Assert.Throws<GeneratorException>(() => MetadataRules.Normalize(new string('a', 81), "c", [])).Code);
        Assert.Equal(80, MetadataRules.Normalize(new string('a', 80), "c", []).Name.Length);
        Assert.Equal("metadata.category_too_long", Assert.Throws<GeneratorException>(() => MetadataRules.Normalize("n", new string('c', 41), [])).Code);
        Assert.Equal("metadata.tags_too_long", Assert.Throws<GeneratorException>(() => MetadataRules.Normalize("n", "c", [new string('t', 33)])).Code);
        Assert.Equal("metadata.too_many_tags", Assert.Throws<GeneratorException>(() => MetadataRules.Normalize("n", "c", Enumerable.Range(0, 21).Select(i => "t" + i))).Code);
        Assert.Equal(20, MetadataRules.Normalize("n", "c", Enumerable.Range(0, 20).Select(i => "t" + i).Concat(["T0"])).Tags.Count);
        // Emoji count as one text element each.
        Assert.Equal(80, new System.Globalization.StringInfo(MetadataRules.Normalize(string.Concat(Enumerable.Repeat("🦊", 80)), "c", []).Name).LengthInTextElements);
    }

    [Fact]
    public void Split_tags_accepts_commas_and_repeats()
    {
        Assert.Equal(["a", "b c", "d"], MetadataRules.SplitTags(["a, b c", ",d,"]));
    }

    [Theory]
    [InlineData("Café Crème!", "cafe-creme")]
    [InlineData("  --Hello,   World--  ", "hello-world")]
    [InlineData("!!!", "puzzle")]
    [InlineData("日本", "puzzle")]
    [InlineData("CON", "con-puzzle")]
    [InlineData("lpt1", "lpt1-puzzle")]
    [InlineData("../../etc/passwd", "etc-passwd")]
    public void Slug_is_safe_ascii(string input, string expected)
    {
        Assert.Equal(expected, Names.Slug(input));
    }

    [Fact]
    public void Slug_is_truncated_without_trailing_hyphen_and_file_name_is_canonical()
    {
        var slug = Names.Slug(string.Concat(Enumerable.Repeat("abcd ", 30)));
        Assert.True(slug.Length <= 60);
        Assert.False(slug.EndsWith('-'));

        var id = Guid.Parse("12345678-1234-4234-8234-123456789abc");
        Assert.Equal("red-fox--12345678-1234-4234-8234-123456789abc.goodpixel", Names.PackageFileName("Red Fox", id));
        Assert.Equal("puzzles/night-sky/red-fox--12345678-1234-4234-8234-123456789abc.goodpixel", Content.ContentRepository.DestinationFor("Night  Sky!", "Red Fox", id));
    }

    [Fact]
    public void Option_names_parse_strictly()
    {
        Assert.True(Names.TryParseDifficulty(" HARD ", out var d));
        Assert.Equal(Difficulty.Hard, d);
        Assert.False(Names.TryParseDifficulty("impossible", out _));
        Assert.True(Names.TryParseCrop("1, 2, 3, 4", out var rect));
        Assert.Equal(new SourceRect(1, 2, 3, 4), rect);
        Assert.False(Names.TryParseCrop("-1,0,3,4", out _));
        Assert.False(Names.TryParseCrop("0,0,0,4", out _));
        Assert.False(Names.TryParseCrop("0,0,4", out _));
        Assert.False(Names.TryParseMode("smooth", out _));
        Assert.False(Names.TryParseFit("cover", out _));
        Assert.False(Names.TryParseDither("random", out _));
    }
}

public class AtomicFileTests
{
    private sealed class FailingStream(Stream inner, Action? onWrite = null, bool fail = true) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => inner.Length;

        public override long Position { get => inner.Position; set => inner.Position = value; }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            // Write part of the data first so a partial temp file really exists on disk.
            await inner.WriteAsync(buffer[..(buffer.Length / 2)], CancellationToken.None);
            await inner.FlushAsync(CancellationToken.None);
            onWrite?.Invoke();
            if (fail)
            {
                throw new IOException("There is not enough space on the disk.");
            }

            await inner.WriteAsync(buffer[(buffer.Length / 2)..], cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync();
            await base.DisposeAsync();
        }
    }

    [Fact]
    public async Task Same_bytes_are_unchanged_and_different_bytes_conflict()
    {
        using var tmp = new TempDir();
        var path = tmp.File("sub", "p.goodpixel");
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(WriteOutcome.Created, await AtomicFile.WriteNewAsync(path, new byte[] { 1, 2, 3 }, ct));
        var stamp = File.GetLastWriteTimeUtc(path);
        Assert.Equal(WriteOutcome.Unchanged, await AtomicFile.WriteNewAsync(path, new byte[] { 1, 2, 3 }, ct));

        var ex = await Assert.ThrowsAsync<GeneratorException>(() => AtomicFile.WriteNewAsync(path, new byte[] { 9, 9 }, ct));
        Assert.Equal("output.conflict", ex.Code);
        Assert.Equal(ErrorKind.Conflict, ex.Kind);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        Assert.Single(Art.FilesIn(tmp.Path));
    }

    [Fact]
    public async Task Disk_full_leaves_no_temp_or_partial_file()
    {
        using var tmp = new TempDir();
        var path = tmp.File("p.goodpixel");
        var sawPartial = false;
        AtomicFile.StreamWrapper = s => new FailingStream(s, () => sawPartial = Directory.GetFiles(tmp.Path).Length == 1);
        try
        {
            var ex = await Assert.ThrowsAsync<GeneratorException>(() => AtomicFile.WriteNewAsync(path, new byte[4096], TestContext.Current.CancellationToken));
            Assert.Equal("io.write_failed", ex.Code);
            Assert.Equal(ErrorKind.Io, ex.Kind);
        }
        finally
        {
            AtomicFile.StreamWrapper = null;
        }

        Assert.True(sawPartial);
        Assert.Empty(Art.FilesIn(tmp.Path));
    }

    [Fact]
    public async Task Disk_full_during_generate_leaves_nothing()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("src", "p.png"), Art.Photo(32, 32));
        AtomicFile.StreamWrapper = s => new FailingStream(s);
        try
        {
            var ex = await Assert.ThrowsAsync<GeneratorException>(() => new PuzzleGenerator().GenerateAsync(Art.Request(src, tmp.File("out"), Art.Preset(Difficulty.Beginner)), TestContext.Current.CancellationToken));
            Assert.Equal(ErrorKind.Io, ex.Kind);
        }
        finally
        {
            AtomicFile.StreamWrapper = null;
        }

        Assert.Empty(Art.FilesIn(tmp.File("out")));
    }

    [Fact]
    public async Task Cancellation_while_writing_leaves_nothing()
    {
        using var tmp = new TempDir();
        using var cts = new CancellationTokenSource();
        AtomicFile.StreamWrapper = s => new FailingStream(s, cts.Cancel, fail: false);
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AtomicFile.WriteNewAsync(tmp.File("p.goodpixel"), new byte[4096], cts.Token));
        }
        finally
        {
            AtomicFile.StreamWrapper = null;
        }

        Assert.Empty(Art.FilesIn(tmp.Path));
    }

    [Fact]
    public async Task Replaceable_write_replaces_atomically()
    {
        using var tmp = new TempDir();
        var path = tmp.File("r", "report.csv");
        await PuzzleGenerator.WriteReplaceableAsync(path, [1], TestContext.Current.CancellationToken);
        await PuzzleGenerator.WriteReplaceableAsync(path, [2, 3], TestContext.Current.CancellationToken);
        Assert.Equal(new byte[] { 2, 3 }, File.ReadAllBytes(path));
        Assert.Single(Art.FilesIn(tmp.Path));
    }
}

public class PreviewAndHintTests
{
    [Fact]
    public async Task Generate_writes_four_previews_with_expected_dimensions()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("sprite.png"), Art.Sprite(2));
        var previews = tmp.File("previews");
        var sourceBytes = File.ReadAllBytes(src);

        var r = await new PuzzleGenerator().GenerateAsync(Art.Request(src, tmp.Dir("out"), Art.Custom(16, 16, 8)) with { PreviewDirectory = previews }, TestContext.Current.CancellationToken);

        Assert.Equal(["solution", "uncolored", "numbered", "legend"], r.Previews.Select(p => p.Variant));
        var solution = r.Previews[0];
        Assert.Equal((256, 256), (solution.Width, solution.Height));
        var decoded = PngDecoder.Decode(File.ReadAllBytes(solution.Path));
        Assert.Equal((256, 256), (decoded.Width, decoded.Height));
        Assert.Equal((512, 512), (r.Previews[2].Width, r.Previews[2].Height));
        foreach (var p in r.Previews)
        {
            var png = PngDecoder.Decode(File.ReadAllBytes(p.Path));
            Assert.Equal((p.Width, p.Height), (png.Width, png.Height));
        }

        Assert.Empty(Directory.GetFiles(tmp.File("out"), "*.png"));
        Assert.Equal(sourceBytes, File.ReadAllBytes(src));
    }

    private static PuzzleImage TwoByTwo() => new(2, 2, [new Rgb(255, 0, 0), new Rgb(0, 0, 255)], [0, 1, PuzzleImage.Transparent, 1]);

    [Fact]
    public void Solution_and_numbered_previews_match_cells()
    {
        var puzzle = TwoByTwo();

        var solution = PreviewRenderer.Render(puzzle, PreviewVariant.Solution, 4);
        Assert.Equal((8, 8), (solution.Width, solution.Height));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, solution.Pixels.AsSpan(0, 4).ToArray());
        var bottomLeft = ((5 * 8) + 1) * 4;
        Assert.Equal(0, solution.Pixels[bottomLeft + 3]);

        var warnings = new List<Diagnostic>();
        var numbered = PreviewRenderer.Render(puzzle, PreviewVariant.Numbered, 1, warnings);
        var tile = PreviewRenderer.MinNumberedTile(2);
        Assert.Contains(warnings, w => w.Code == "preview.scale_raised");
        Assert.Equal((2 * tile, 2 * tile), (numbered.Width, numbered.Height));
        // Transparent cell stays fully transparent; playable cells get a grey border and white fill.
        var transparentCell = ((tile + 2) * numbered.Width) + 2;
        Assert.Equal(0, numbered.Pixels[(transparentCell * 4) + 3]);
        Assert.Equal(0xC8, numbered.Pixels[0]);
        Assert.Equal(255, numbered.Pixels[((1 * numbered.Width) + 1) * 4]);

        Assert.Equal("preview.scale_out_of_range", Assert.Throws<GeneratorException>(() => PreviewRenderer.Render(puzzle, PreviewVariant.Solution, 0)).Code);
    }

    [Fact]
    public void Numbered_preview_draws_the_one_based_palette_number()
    {
        // A one-cell puzzle using palette index 1 must show the glyph "2", not "1".
        var p1 = new PuzzleImage(1, 1, [new Rgb(1, 1, 1), new Rgb(2, 2, 2)], [1]);
        var p0 = new PuzzleImage(1, 1, [new Rgb(1, 1, 1), new Rgb(2, 2, 2)], [0]);
        var two = PreviewRenderer.Render(p1, PreviewVariant.Numbered, 12);
        var one = PreviewRenderer.Render(p0, PreviewVariant.Numbered, 12);
        Assert.NotEqual(one.Pixels, two.Pixels);

        static int Ink(RgbaImage img) => Enumerable.Range(0, img.Width * img.Height).Count(i => img.Pixels[i * 4] == 0x30);
        // Glyph '1' has 8 lit cells, '2' has 11 in the 3x5 font.
        Assert.Equal(Ink(one) * 11, Ink(two) * 8);
    }

    [Fact]
    public void Hints_report_isolation_dominance_transparency_and_near_colours()
    {
        var checker = new int[16 * 16];
        for (var i = 0; i < checker.Length; i++)
        {
            checker[i] = ((i % 16) + (i / 16)) % 2;
        }

        var warnings = new List<Diagnostic>();
        var hints = PuzzleHintAnalyzer.Analyze(new PuzzleImage(16, 16, [new Rgb(100, 100, 100), new Rgb(104, 100, 100)], checker), warnings);
        Assert.Equal(1.0, hints.IsolatedCellShare);
        Assert.Equal(0.5, hints.DominantColorShare);
        Assert.Equal(0.0, hints.TransparentShare);
        Assert.Equal(1.0, hints.EffectiveAreaShare);
        Assert.Equal([1, 2], Assert.Single(hints.NearIdenticalColors));
        Assert.Contains(warnings, w => w.Code == "hint.isolated_cells");
        Assert.Contains(warnings, w => w.Code == "hint.near_identical_colors");

        var sparse = Enumerable.Repeat(PuzzleImage.Transparent, 100).ToArray();
        sparse[0] = 0;
        sparse[1] = 0;
        sparse[2] = 1;
        warnings.Clear();
        var h2 = PuzzleHintAnalyzer.Analyze(new PuzzleImage(10, 10, [new Rgb(0, 0, 0), new Rgb(255, 255, 255)], sparse), warnings);
        Assert.Equal(0.97, h2.TransparentShare);
        Assert.Equal(0.03, h2.EffectiveAreaShare);
        Assert.Contains(warnings, w => w.Code == "hint.mostly_transparent");
        Assert.DoesNotContain(warnings, w => w.Code == "hint.near_identical_colors");
    }
}
