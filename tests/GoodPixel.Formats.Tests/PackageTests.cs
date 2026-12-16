using System.Security.Cryptography;
using System.Text;
using GoodPixel.Core;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Png;
using GoodPixel.Formats.Zip;

namespace GoodPixel.Formats.Tests;

public class PackageTests
{
    internal static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".goodpixel"));

    public static TheoryData<string, string, int, int, string, Difficulty> Starters => new()
    {
        { "beginner", "a4dce833-501e-4349-afc9-278ad32200d0", 16, 8, "9837e0b9c74a7ceaa436bc88efc4bae88f6df173a524e672d54874a492c02d9e", Difficulty.Beginner },
        { "easy", "745e7de4-4267-40e8-b5d0-12e2b092103e", 32, 12, "b78405f3d96f87c850f2b98bf576c3305f3ed8fec1a8c28bfc60c1c94d1e4481", Difficulty.Easy },
        { "medium", "92b995b1-04c1-4c75-a248-2eacd3be8b2a", 64, 18, "3918710b333833b499d58019439dd9473e4f68276447b3640a0118947acd2499", Difficulty.Medium },
        { "hard", "69b40aae-8872-4a32-9ddb-59efd12f7654", 96, 24, "7f2931676212a8b980f3c5bef918d354931f00b3338e7fa0002c4ee50933142a", Difficulty.Hard },
        { "expert", "8e1ecf6b-361c-4004-ae53-823522d24d08", 160, 32, "91d7f03defd0856cfc2d458d511d1607e828f9c17c07bbd0c917109e33955e1d", Difficulty.Expert },
    };

    [Theory]
    [MemberData(nameof(Starters))]
    public void Starter_packages_validate_exactly(string name, string id, int size, int colors, string sha, Difficulty difficulty)
    {
        var pkg = PuzzlePackageReader.Read(Fixture(name));
        Assert.Equal(Guid.Parse(id), pkg.PuzzleId);
        Assert.Equal(size, pkg.Image.Width);
        Assert.Equal(size, pkg.Image.Height);
        Assert.Equal(colors, pkg.Image.Palette.Count);
        Assert.Equal(colors, pkg.Image.UsedColorCount);
        Assert.Equal(sha, pkg.Sha256);
        Assert.Equal(difficulty, pkg.Image.Difficulty);
        Assert.Equal("Animals", pkg.Metadata.Category);
        Assert.True(pkg.Metadata.DateIsDateOnly);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero), pkg.Metadata.DatePublished);
        Assert.Contains("Highland Cow", pkg.Metadata.Name, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Starters))]
    public void Starter_can_be_played_to_completion_and_restarted(string name, string id, int size, int colors, string sha, Difficulty difficulty)
    {
        _ = (id, size, colors, sha, difficulty);
        var image = PuzzlePackageReader.Read(Fixture(name)).Image;
        var board = new PaintBoard(image);
        var last = PaintOutcome.NoChange;
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                var t = image.TargetAt(x, y);
                if (t >= 0)
                {
                    last = board.Paint(x, y, t, smartFill: true);
                }
            }
        }

        Assert.Equal(PaintOutcome.Completed, last);
        Assert.True(board.IsComplete);
        board.Reset();
        Assert.Equal(0, board.CorrectCount);
    }

    [Fact]
    public void Writer_roundtrips_and_is_deterministic()
    {
        var src = PuzzlePackageReader.Read(Fixture("medium"));
        var id = Guid.Parse("11111111-2222-4333-8444-555555555555");
        var meta = src.Metadata with { Name = "Test \u2014 \u00FCn\u00EFcode", DateIsDateOnly = false, DatePublished = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero) };
        var a = PuzzlePackageWriter.Write(id, meta, src.Image);
        var b = PuzzlePackageWriter.Write(id, meta, src.Image);
        Assert.Equal(a, b);
        var back = PuzzlePackageReader.Read(a);
        Assert.Equal(id, back.PuzzleId);
        Assert.Equal("Test \u2014 \u00FCn\u00EFcode", back.Metadata.Name);
        Assert.Equal(meta.DatePublished, back.Metadata.DatePublished);
        Assert.Equal(src.Image.Target.ToArray(), back.Image.Target.ToArray());
        Assert.Equal(src.Image.Palette, back.Image.Palette);
    }

    private static byte[] Zip(params (string Name, byte[] Data)[] entries)
    {
        using var ms = new MemoryStream();
        using (var z = new DeterministicZipWriter(ms))
        {
            foreach (var (n, d) in entries)
            {
                z.Add(n, d);
            }
        }

        return ms.ToArray();
    }

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

    private const string Manifest = """{"formatVersion":"1.0","puzzleId":"11111111-2222-4333-8444-555555555555"}""";
    private const string PuzzleJson = """{"name":"A","category":"B","tags":[],"datePublished":"2026-12-15","palette":["#FF0000","#0000FF"]}""";

    private static byte[] TwoColorPng()
    {
        var img = RgbaImage.Create(2, 1);
        img.SetPixel(0, 0, 255, 0, 0, 255);
        img.SetPixel(1, 0, 0, 0, 255, 255);
        return PngEncoder.Encode(img);
    }

    private static FormatError ErrorOf(byte[] bytes) =>
        Assert.Throws<FormatValidationException>(() => PuzzlePackageReader.Read(bytes)).Error;

    [Fact]
    public void Minimal_valid_package_reads()
    {
        var pkg = PuzzlePackageReader.Read(Zip(("manifest.json", Utf8(Manifest)), ("puzzle.json", Utf8(PuzzleJson)), ("images/original.png", TwoColorPng())));
        Assert.Equal(2, pkg.Image.PlayableCount);
    }

    [Fact]
    public void Rejects_missing_and_extra_entries()
    {
        Assert.Equal(FormatError.ZipEntryMissing, ErrorOf(Zip(("manifest.json", Utf8(Manifest)), ("puzzle.json", Utf8(PuzzleJson)))));
        Assert.Equal(FormatError.ZipEntryUnexpected, ErrorOf(Zip(("manifest.json", Utf8(Manifest)), ("puzzle.json", Utf8(PuzzleJson)), ("images/original.png", TwoColorPng()), ("signature.sig", [1]))));
    }

    [Theory]
    [InlineData("""{"formatVersion":"2.0","puzzleId":"11111111-2222-4333-8444-555555555555"}""", FormatError.UnsupportedVersion)]
    [InlineData("""{"formatVersion":"1.0","puzzleId":"not-a-uuid"}""", FormatError.InvalidPuzzleId)]
    [InlineData("""{"formatVersion":"1.0","puzzleId":"00000000-0000-0000-0000-000000000000"}""", FormatError.InvalidPuzzleId)]
    [InlineData("""{"formatVersion":"1.0","formatVersion":"1.0","puzzleId":"11111111-2222-4333-8444-555555555555"}""", FormatError.JsonDuplicateKey)]
    [InlineData("""{"formatVersion":"1.0",""", FormatError.JsonMalformed)]
    [InlineData("""{"puzzleId":"11111111-2222-4333-8444-555555555555"}""", FormatError.JsonFieldMissing)]
    public void Rejects_bad_manifest(string manifest, FormatError expected) =>
        Assert.Equal(expected, ErrorOf(Zip(("manifest.json", Utf8(manifest)), ("puzzle.json", Utf8(PuzzleJson)), ("images/original.png", TwoColorPng()))));

    [Theory]
    [InlineData("""{"name":"A","category":"B","tags":[],"datePublished":"2026-12-15","palette":["#FF0000","#FF0000"]}""", FormatError.InvalidPalette)]
    [InlineData("""{"name":"A","category":"B","tags":[],"datePublished":"2026-12-15","palette":["#FF0000","#0000FF","#00FF00"]}""", FormatError.PaletteColorUnused)]
    [InlineData("""{"name":"A","category":"B","tags":[],"datePublished":"2026-12-15","palette":["#FF0000"]}""", FormatError.PngColorNotInPalette)]
    [InlineData("""{"name":"A","category":"B","tags":[],"datePublished":"2026-13-45","palette":["#FF0000","#0000FF"]}""", FormatError.InvalidDate)]
    [InlineData("""{"name":"","category":"B","tags":[],"datePublished":"2026-12-15","palette":["#FF0000","#0000FF"]}""", FormatError.JsonFieldInvalid)]
    [InlineData("""{"name":"A","category":"B","tags":[1],"datePublished":"2026-12-15","palette":["#FF0000","#0000FF"]}""", FormatError.JsonFieldInvalid)]
    public void Rejects_bad_puzzle_json(string json, FormatError expected) =>
        Assert.Equal(expected, ErrorOf(Zip(("manifest.json", Utf8(Manifest)), ("puzzle.json", Utf8(json)), ("images/original.png", TwoColorPng()))));

    [Fact]
    public void Rejects_partial_alpha_and_all_transparent()
    {
        var partial = RgbaImage.Create(2, 1);
        partial.SetPixel(0, 0, 255, 0, 0, 128);
        partial.SetPixel(1, 0, 0, 0, 255, 255);
        Assert.Equal(FormatError.PngPartialAlpha, ErrorOf(Zip(("manifest.json", Utf8(Manifest)), ("puzzle.json", Utf8(PuzzleJson)), ("images/original.png", PngEncoder.Encode(partial)))));
        var empty = PngEncoder.Encode(RgbaImage.Create(2, 1));
        var json = """{"name":"A","category":"B","tags":[],"datePublished":"2026-12-15","palette":[]}""";
        var error = ErrorOf(Zip(("manifest.json", Utf8(Manifest)), ("puzzle.json", Utf8(json)), ("images/original.png", empty)));
        Assert.True(error is FormatError.InvalidPalette or FormatError.NoPlayablePixels);
    }

    private static byte[] Patch(byte[] bytes, string from, string to)
    {
        Assert.Equal(from.Length, to.Length);
        var f = Encoding.ASCII.GetBytes(from);
        var t = Encoding.ASCII.GetBytes(to);
        var copy = (byte[])bytes.Clone();
        var count = 0;
        for (var i = 0; i <= copy.Length - f.Length; i++)
        {
            if (copy.AsSpan(i, f.Length).SequenceEqual(f))
            {
                t.CopyTo(copy, i);
                count++;
            }
        }

        Assert.True(count > 0);
        return copy;
    }

    [Theory]
    [InlineData("manifest.json", "/anifest.json", FormatError.ZipUnsafePath)]
    [InlineData("puzzle.json", "../zle.json", FormatError.ZipUnsafePath)]
    [InlineData("puzzle.json", "PUZZLE.json", FormatError.ZipEntryUnexpected)]
    [InlineData("puzzle.json", "a\\zzle.json", FormatError.ZipUnsafePath)]
    public void Rejects_unsafe_or_unexpected_paths(string from, string to, FormatError expected) =>
        Assert.Equal(expected, ErrorOf(Patch(Fixture("beginner"), from, to)));

    [Fact]
    public void Rejects_case_insensitive_duplicate_names()
    {
        var bytes = Zip(("manifest.json", Utf8(Manifest)), ("puzzle.json", Utf8(PuzzleJson)), ("images/original.png", TwoColorPng()), ("Puzzle.json", Utf8(PuzzleJson)));
        Assert.Equal(FormatError.ZipEntryDuplicate, ErrorOf(bytes));
    }

    [Fact]
    public void Rejects_truncated_and_corrupted_archives()
    {
        var good = Fixture("easy");
        Assert.Equal(FormatError.NotAZip, ErrorOf(good[..(good.Length / 2)]));
        Assert.Equal(FormatError.NotAZip, ErrorOf([1, 2, 3]));
        var corrupt = (byte[])good.Clone();
        corrupt[100] ^= 0xFF; // inside the first entry's data
        Assert.Throws<FormatValidationException>(() => PuzzlePackageReader.Read(corrupt));
    }

    [Fact]
    public void Rejects_oversized_package_and_dimensions()
    {
        var limits = FormatLimits.Default with { MaxPackageBytes = 100 };
        Assert.Equal(FormatError.ZipTooLarge, Assert.Throws<FormatValidationException>(() => PuzzlePackageReader.Read(Fixture("beginner"), limits)).Error);
        var dims = FormatLimits.Default with { MaxDimension = 8 };
        Assert.Equal(FormatError.PngTooLarge, Assert.Throws<FormatValidationException>(() => PuzzlePackageReader.Read(Fixture("beginner"), dims)).Error);
    }

    [Fact]
    public void Rejects_zip_bomb_by_ratio()
    {
        var big = new byte[4 * 1024 * 1024];
        var bytes = Zip(("manifest.json", Utf8(Manifest)), ("puzzle.json", Utf8(PuzzleJson)), ("images/original.png", big));
        var error = ErrorOf(bytes);
        Assert.True(error is FormatError.ZipCompressionRatio or FormatError.PngMalformed, error.ToString());
    }

    [Fact]
    public void Hash_is_of_exact_bytes()
    {
        var bytes = Fixture("hard");
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), PuzzlePackageReader.Read(bytes).Sha256);
    }
}
