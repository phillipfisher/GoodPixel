using System.Buffers.Binary;
using GoodPixel.Core;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Png;
using GoodPixel.Generator.Imaging;
using SkiaSharp;

namespace GoodPixel.Generator.Tests;

public class GenerationTests
{
    private static readonly PuzzleGenerator Generator = new();

    internal static PuzzlePackage ReadOutput(GenerateResult r) => PuzzlePackageReader.Read(File.ReadAllBytes(r.Output!));

    [Fact]
    public async Task Pixel_art_upscaled_source_preserves_exact_cells()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("sprite.png"), Art.Sprite(4));
        Assert.Equal(4, PuzzleBuilder.DetectBlockSize(Art.Sprite(4)));
        Assert.Equal(1, PuzzleBuilder.DetectBlockSize(Art.Gradient(32, 32)));

        var r = await Generator.GenerateAsync(Art.Request(src, tmp.Dir("out"), Art.Custom(8, 8, 16)), TestContext.Current.CancellationToken);

        Assert.Equal("pixel-art", r.Mode);
        Assert.Equal(4, r.Colors);
        Assert.Equal(63, r.PlayablePixels);
        Assert.DoesNotContain(r.Warnings, w => w.Code == "pixelart.non_integer_scale");
        var image = ReadOutput(r).Image;
        var cells = Art.SpriteCells();
        for (var i = 0; i < cells.Length; i++)
        {
            if (cells[i] < 0)
            {
                Assert.Equal(PuzzleImage.Transparent, image.TargetAt(i));
            }
            else
            {
                Assert.Equal(Art.SpritePalette[cells[i]], image.Palette[image.TargetAt(i)]);
            }
        }
    }

    [Fact]
    public async Task Photo_mode_quantizes_to_at_most_requested_colours()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("photo.png"), Art.Photo(64, 48));

        var r = await Generator.GenerateAsync(Art.Request(src, tmp.Dir("out"), Art.Custom(32, 24, 10)), TestContext.Current.CancellationToken);

        Assert.Equal("photo", r.Mode);
        Assert.Equal((32, 24), (r.Width, r.Height));
        Assert.InRange(r.Colors, 2, 10);
        var image = ReadOutput(r).Image;
        Assert.Equal(image.Palette.Count, image.Palette.Distinct().Count());
        Assert.Equal(image.Palette.Count, image.UsedColorCount);
        Assert.Equal(32 * 24, image.PlayableCount);
    }

    [Theory]
    [InlineData(FitMode.Crop, 1, 0)]
    [InlineData(FitMode.Contain, 2, 50)]
    [InlineData(FitMode.Stretch, 2, 0)]
    public async Task Fit_modes_produce_exact_dimensions(FitMode fit, int colours, int transparent)
    {
        using var tmp = new TempDir();
        // 40x20: left quarter red, rest blue. A centred square crop sees only blue.
        var img = Art.Solid(40, 20, 0, 0, 255);
        for (var y = 0; y < 20; y++)
        {
            for (var x = 0; x < 10; x++)
            {
                img.SetPixel(x, y, 255, 0, 0, 255);
            }
        }

        var src = Art.WritePng(tmp.File("wide.png"), img);
        var r = await Generator.GenerateAsync(Art.Request(src, tmp.Dir("out"), Art.Custom(10, 10, 8, fit: fit)), TestContext.Current.CancellationToken);

        Assert.Equal((10, 10), (r.Width, r.Height));
        Assert.Equal(colours, r.Colors);
        Assert.Equal(transparent, r.TransparentPixels);
        if (fit == FitMode.Contain)
        {
            var image = ReadOutput(r).Image;
            Assert.Equal(PuzzleImage.Transparent, image.TargetAt(0, 0));
            Assert.Equal(PuzzleImage.Transparent, image.TargetAt(9, 9));
            Assert.NotEqual(PuzzleImage.Transparent, image.TargetAt(5, 5));
        }
    }

    [Fact]
    public async Task Explicit_crop_selects_source_rectangle_and_rejects_out_of_bounds()
    {
        using var tmp = new TempDir();
        var img = Art.Solid(40, 20, 0, 0, 255);
        for (var y = 0; y < 20; y++)
        {
            for (var x = 0; x < 10; x++)
            {
                img.SetPixel(x, y, 255, 0, 0, 255);
            }
        }

        var src = Art.WritePng(tmp.File("wide.png"), img);
        var options = Art.Custom(5, 5, 4) with { Crop = new SourceRect(0, 0, 10, 10) };
        var r = await Generator.GenerateAsync(Art.Request(src, tmp.Dir("out"), options), TestContext.Current.CancellationToken);
        Assert.Equal(new Rgb(255, 0, 0), Assert.Single(ReadOutput(r).Image.Palette));

        var bad = options with { Crop = new SourceRect(35, 0, 10, 10) };
        var ex = await Assert.ThrowsAsync<GeneratorException>(() => Generator.GenerateAsync(Art.Request(src, tmp.Dir("out2"), bad), TestContext.Current.CancellationToken));
        Assert.Equal("options.crop_out_of_bounds", ex.Code);
        Assert.Equal(ErrorKind.InvalidOptions, ex.Kind);
        Assert.Empty(Art.FilesIn(tmp.File("out2")));
    }

    private static RgbaImage HalfAlpha()
    {
        var img = RgbaImage.Create(8, 8);
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                img.SetPixel(x, y, 200, 0, 0, x < 4 ? (byte)200 : (byte)50);
            }
        }

        return img;
    }

    [Fact]
    public async Task Alpha_threshold_controls_transparency()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("alpha.png"), HalfAlpha());

        var r = await Generator.GenerateAsync(Art.Request(src, tmp.Dir("a"), Art.Custom(8, 8, 4)), TestContext.Current.CancellationToken);
        Assert.Equal(32, r.TransparentPixels);
        var image = ReadOutput(r).Image;
        Assert.Equal(PuzzleImage.Transparent, image.TargetAt(7, 0));
        Assert.Equal(new Rgb(200, 0, 0), Assert.Single(image.Palette));

        var low = await Generator.GenerateAsync(Art.Request(src, tmp.Dir("b"), Art.Custom(8, 8, 4) with { AlphaThreshold = 40 }), TestContext.Current.CancellationToken);
        Assert.Equal(0, low.TransparentPixels);
    }

    [Fact]
    public async Task Background_composites_and_makes_puzzle_opaque()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("alpha.png"), HalfAlpha());

        var r = await Generator.GenerateAsync(Art.Request(src, tmp.Dir("a"), Art.Custom(8, 8, 4) with { Background = new Rgb(255, 255, 255) }), TestContext.Current.CancellationToken);

        Assert.Equal(0, r.TransparentPixels);
        var palette = ReadOutput(r).Image.Palette;
        Assert.Contains(new Rgb(212, 55, 55), palette);
        Assert.Contains(new Rgb(244, 205, 205), palette);
    }

    [Fact]
    public async Task Fully_transparent_result_fails_without_output()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("clear.png"), Art.Solid(16, 16, 10, 20, 30, 0));

        var ex = await Assert.ThrowsAsync<GeneratorException>(() => Generator.GenerateAsync(Art.Request(src, tmp.Dir("out"), Art.Custom(8, 8, 4)), TestContext.Current.CancellationToken));

        Assert.Equal("generate.no_playable_pixels", ex.Code);
        Assert.Equal(ErrorKind.Validation, ex.Kind);
        Assert.Empty(Art.FilesIn(tmp.File("out")));
    }

    [Theory]
    [InlineData(Difficulty.Easy, 16, null, null, "options.preset_and_custom")]
    [InlineData(Difficulty.Easy, null, null, 12, "options.preset_and_custom")]
    [InlineData(null, 16, 16, null, "options.target_missing")]
    [InlineData(null, null, null, null, "options.target_missing")]
    [InlineData(null, 0, 16, 4, "options.size_out_of_range")]
    [InlineData(null, 16, 16, 257, "options.colors_out_of_range")]
    public void Preset_and_custom_targets_are_exclusive_and_validated(Difficulty? d, int? w, int? h, int? c, string code)
    {
        var ex = Assert.Throws<GeneratorException>(() => PuzzleBuilder.ResolveTarget(new ImageOptions { Difficulty = d, Width = w, Height = h, Colors = c }));
        Assert.Equal(code, ex.Code);
        Assert.Equal(ErrorKind.InvalidOptions, ex.Kind);
    }

    [Fact]
    public void Presets_resolve_to_documented_sizes()
    {
        Assert.Equal(new TargetSpec(16, 16, 5, Difficulty.Beginner), PuzzleBuilder.ResolveTarget(Art.Preset(Difficulty.Beginner)));
        Assert.Equal(new TargetSpec(256, 256, 75, Difficulty.Expert), PuzzleBuilder.ResolveTarget(Art.Preset(Difficulty.Expert)));
        var warnings = new List<Diagnostic>();
        PuzzleBuilder.ResolveTarget(Art.Custom(300, 10, 120), warnings);
        Assert.Contains(warnings, w => w.Code == "compat.size_review");
        Assert.Contains(warnings, w => w.Code == "compat.colors_review");
    }

    private static RgbaImage SmallIsland()
    {
        // 32x32 with only a 4x4 four-colour opaque block: 16 playable cells and 4 colours is Beginner.
        var img = RgbaImage.Create(32, 32);
        for (var y = 14; y < 18; y++)
        {
            for (var x = 14; x < 18; x++)
            {
                img.SetPixel(x, y, (byte)(x % 2 * 200), (byte)(y % 2 * 200), 90, 255);
            }
        }

        return img;
    }

    [Fact]
    public async Task Strict_difficulty_mismatch_fails_and_writes_nothing()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("island.png"), SmallIsland());
        var request = Art.Request(src, tmp.Dir("out"), Art.Preset(Difficulty.Easy)) with { StrictDifficulty = true };

        var ex = await Assert.ThrowsAsync<GeneratorException>(() => Generator.GenerateAsync(request, TestContext.Current.CancellationToken));
        Assert.Equal("difficulty.strict_mismatch", ex.Code);
        Assert.Equal(ErrorKind.Validation, ex.Kind);
        Assert.Empty(Art.FilesIn(tmp.File("out")));

        var lenient = await Generator.GenerateAsync(request with { StrictDifficulty = false }, TestContext.Current.CancellationToken);
        Assert.Equal("beginner", lenient.ActualDifficulty);
        Assert.Equal("easy", lenient.RequestedDifficulty);
        Assert.Contains(lenient.Warnings, w => w.Code == "difficulty.mismatch");
        Assert.True(File.Exists(lenient.Output));
    }

    internal static byte[] JpegWithOrientation(int w, int h, ushort orientation)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                bitmap.SetPixel(x, y, x < w / 2 ? new SKColor(220, 30, 30) : new SKColor(30, 30, 220));
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        var jpeg = data.ToArray();

        // APP1 Exif segment: big-endian TIFF with one IFD0 entry, Orientation (0x0112, SHORT).
        var tiff = new byte[8 + 2 + 12 + 4];
        "MM"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(10), 0x0112);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(12), 3);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(18), orientation);
        byte[] payload = [.. "Exif\0\0"u8, .. tiff];
        var segment = new byte[4 + payload.Length];
        segment[0] = 0xFF;
        segment[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(payload.Length + 2));
        payload.CopyTo(segment, 4);
        return [.. jpeg.AsSpan(0, 2), .. segment, .. jpeg.AsSpan(2)];
    }

    [Fact]
    public async Task Exif_orientation_is_applied_and_metadata_not_copied()
    {
        using var tmp = new TempDir();
        var path = tmp.File("rotated.jpg");
        File.WriteAllBytes(path, JpegWithOrientation(40, 20, 6));

        var loaded = SourceImageLoader.LoadFile(path);
        Assert.Equal("jpeg", loaded.Format);
        Assert.Equal(6, loaded.Orientation);
        Assert.Equal((20, 40), (loaded.Pixels.Width, loaded.Pixels.Height));

        var r = await Generator.GenerateAsync(Art.Request(path, tmp.Dir("out"), Art.Custom(10, 20, 4, ProcessingMode.Photo, FitMode.Stretch)), TestContext.Current.CancellationToken);
        Assert.Contains(r.Warnings, w => w.Code == "source.orientation_applied");
        var bytes = File.ReadAllBytes(r.Output!);
        Assert.Equal(-1, bytes.AsSpan().IndexOf("Exif"u8));
    }

    [Fact]
    public void Orient_rotates_pixels_correctly()
    {
        var src = RgbaImage.Create(2, 1);
        src.SetPixel(0, 0, 1, 0, 0, 255);
        src.SetPixel(1, 0, 2, 0, 0, 255);

        var rotated = SourceImageLoader.Orient(src, 6);

        Assert.Equal((1, 2), (rotated.Width, rotated.Height));
        Assert.Equal(1, rotated.Pixels[0]);
        Assert.Equal(2, rotated.Pixels[4]);
    }

    [Fact]
    public async Task Animated_png_is_rejected()
    {
        using var tmp = new TempDir();
        var png = PngEncoder.Encode(Art.Solid(4, 4, 1, 2, 3), allowIndexed: false);
        var actl = new byte[20];
        BinaryPrimitives.WriteUInt32BigEndian(actl, 8);
        "acTL"u8.CopyTo(actl.AsSpan(4));
        BinaryPrimitives.WriteUInt32BigEndian(actl.AsSpan(8), 2);
        BinaryPrimitives.WriteUInt32BigEndian(actl.AsSpan(16), Crc32.Compute(actl.AsSpan(4, 12)));
        const int afterIhdr = 8 + 12 + 13;
        var path = tmp.File("anim.png");
        File.WriteAllBytes(path, [.. png.AsSpan(0, afterIhdr), .. actl, .. png.AsSpan(afterIhdr)]);

        var ex = await Assert.ThrowsAsync<GeneratorException>(() => Generator.GenerateAsync(Art.Request(path, tmp.Dir("out"), Art.Custom(4, 4, 4)), TestContext.Current.CancellationToken));

        Assert.Equal("source.animated", ex.Code);
        Assert.Equal(ErrorKind.Validation, ex.Kind);
    }

    [Fact]
    public void Corrupt_unsupported_and_missing_sources_are_reported()
    {
        using var tmp = new TempDir();
        var garbage = tmp.File("garbage.png");
        File.WriteAllBytes(garbage, [.. Enumerable.Range(0, 200).Select(i => (byte)(i * 37))]);
        Assert.Equal("source.unsupported", Assert.Throws<GeneratorException>(() => SourceImageLoader.LoadFile(garbage)).Code);

        var png = PngEncoder.Encode(Art.Photo(64, 64), allowIndexed: false);
        var truncated = tmp.File("truncated.png");
        File.WriteAllBytes(truncated, png.AsSpan(0, png.Length / 2).ToArray());
        var t = Assert.Throws<GeneratorException>(() => SourceImageLoader.LoadFile(truncated));
        Assert.Contains(t.Code, new[] { "source.corrupt", "source.unsupported" });
        Assert.Equal(ErrorKind.Validation, t.Kind);

        var tiff = tmp.File("image.tif");
        File.WriteAllBytes(tiff, [0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0, 0, 0, 0]);
        Assert.Equal("source.unsupported", Assert.Throws<GeneratorException>(() => SourceImageLoader.LoadFile(tiff)).Code);

        var missing = Assert.Throws<GeneratorException>(() => SourceImageLoader.LoadFile(tmp.File("nope.png")));
        Assert.Equal("source.not_found", missing.Code);
        Assert.Equal(ErrorKind.InvalidOptions, missing.Kind);
    }

    [Fact]
    public void Oversized_sources_are_bounded_before_decoding()
    {
        var png = PngEncoder.Encode(Art.Solid(64, 64, 1, 2, 3), allowIndexed: false);
        Assert.Equal("source.too_large", Assert.Throws<GeneratorException>(() => SourceImageLoader.Load(png, new SourceLimits { MaxDimension = 32 })).Code);
        Assert.Equal("source.too_large", Assert.Throws<GeneratorException>(() => SourceImageLoader.Load(png, new SourceLimits { MaxPixels = 1000 })).Code);
        Assert.Equal("source.too_large", Assert.Throws<GeneratorException>(() => SourceImageLoader.Load(png, new SourceLimits { MaxFileBytes = 10 })).Code);
    }

    [Fact]
    public async Task Fixed_id_and_date_produce_identical_bytes()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("photo.png"), Art.Photo(48, 48, seed: 7));
        var options = Art.Custom(24, 24, 12);

        var a = await Generator.GenerateAsync(Art.Request(src, tmp.Dir("a"), options), TestContext.Current.CancellationToken);
        var b = await Generator.GenerateAsync(Art.Request(src, tmp.Dir("b"), options), TestContext.Current.CancellationToken);

        Assert.Equal(a.Sha256, b.Sha256);
        Assert.Equal(File.ReadAllBytes(a.Output!), File.ReadAllBytes(b.Output!));
        Assert.Equal($"test-puzzle--{Art.FixedId:D}.goodpixel", Path.GetFileName(a.Output));
        Assert.Equal("2026-12-01", a.DatePublished);
    }

    [Fact]
    public async Task Dry_run_validates_but_writes_nothing()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("photo.png"), Art.Photo(32, 32));
        var outDir = tmp.File("out");

        var r = await Generator.GenerateAsync(Art.Request(src, outDir, Art.Preset(Difficulty.Beginner)) with { DryRun = true, PreviewDirectory = tmp.File("previews") }, TestContext.Current.CancellationToken);

        Assert.Equal("dry-run", r.Status);
        Assert.False(Directory.Exists(outDir));
        Assert.False(Directory.Exists(tmp.File("previews")));
        Assert.Equal(64, r.Sha256.Length);
    }

    [Fact]
    public async Task Request_identity_and_output_options_are_validated()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("photo.png"), Art.Photo(16, 16));
        var baseRequest = Art.Request(src, null, Art.Preset(Difficulty.Beginner));

        var noOutput = await Assert.ThrowsAsync<GeneratorException>(() => Generator.GenerateAsync(baseRequest, TestContext.Current.CancellationToken));
        Assert.Equal("options.output_missing", noOutput.Code);

        var badExt = await Assert.ThrowsAsync<GeneratorException>(() => Generator.GenerateAsync(baseRequest with { OutputPath = tmp.File("x.zip") }, TestContext.Current.CancellationToken));
        Assert.Equal("options.output_extension", badExt.Code);

        var nil = await Assert.ThrowsAsync<GeneratorException>(() => Generator.GenerateAsync(baseRequest with { OutputPath = tmp.File("x.goodpixel"), PuzzleId = Guid.Empty }, TestContext.Current.CancellationToken));
        Assert.Equal("options.invalid_id", nil.Code);

        Assert.Equal("options.invalid_id", Assert.Throws<GeneratorException>(() => PuzzleGenerator.ParseId("not-a-uuid")).Code);
        Assert.Equal("options.invalid_date", Assert.Throws<GeneratorException>(() => PuzzleGenerator.ParseDate("2026-13-01")).Code);
        Assert.Equal((new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), false), PuzzleGenerator.ParseDate("2026-01-02T03:04:05Z"));
        Assert.True(PuzzleGenerator.ParseDate("2026-01-02").DateOnly);
    }

    [Fact]
    public async Task Check_against_rejects_reused_uuid_with_different_bytes()
    {
        using var tmp = new TempDir();
        var existing = tmp.Dir("existing");
        var a = Art.WritePng(tmp.File("a.png"), Art.Photo(16, 16, seed: 1));
        var b = Art.WritePng(tmp.File("b.png"), Art.Photo(16, 16, seed: 2));
        await Generator.GenerateAsync(Art.Request(a, existing, Art.Preset(Difficulty.Beginner)), TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<GeneratorException>(() => Generator.GenerateAsync(Art.Request(b, tmp.Dir("new"), Art.Preset(Difficulty.Beginner), name: "Other") with { CheckAgainst = [existing] }, TestContext.Current.CancellationToken));

        Assert.Equal("collection.uuid_conflict", ex.Code);
        Assert.Equal(ErrorKind.Conflict, ex.Kind);
        Assert.Empty(Art.FilesIn(tmp.File("new")));
    }

    [Fact]
    public async Task Cancelled_generation_writes_nothing()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("photo.png"), Art.Photo(32, 32));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Generator.GenerateAsync(Art.Request(src, tmp.File("out"), Art.Preset(Difficulty.Beginner)), cts.Token));

        Assert.Empty(Art.FilesIn(tmp.File("out")));
    }
}
