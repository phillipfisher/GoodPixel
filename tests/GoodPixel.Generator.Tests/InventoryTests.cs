using GoodPixel.Core;
using GoodPixel.Generator.Packages;

namespace GoodPixel.Generator.Tests;

public class InventoryAndDuplicateTests
{
    private static async Task<GenerateResult> Make(TempDir tmp, string dir, string name, string category, Formats.Png.RgbaImage art, Guid id, IReadOnlyList<string>? tags = null)
    {
        var src = Art.WritePng(tmp.File("src", Guid.NewGuid().ToString("N") + ".png"), art);
        var request = Art.Request(src, tmp.Dir(dir), Art.Custom(16, 16, 8, ProcessingMode.Photo), name, category, id) with { Tags = tags ?? ["test"] };
        return await new PuzzleGenerator().GenerateAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Inventory_counts_real_packages_and_csv_is_formula_safe()
    {
        using var tmp = new TempDir();
        await Make(tmp, "lib", "Fox", "Animals", Art.Photo(32, 32, 1), Guid.NewGuid(), ["forest", "Night"]);
        await Make(tmp, "lib", "Owl", "Animals", Art.Photo(32, 32, 2), Guid.NewGuid(), ["night"]);
        await Make(tmp, "lib", "=SUM(1,2)", "Food", Art.Photo(32, 32, 3), Guid.NewGuid(), ["@cmd"]);
        File.WriteAllBytes(tmp.File("lib", "broken.goodpixel"), "PK not really"u8.ToArray());

        var report = Inventory.Build(tmp.File("lib"), recursive: false, TestContext.Current.CancellationToken);

        Assert.Equal((4, 3, 1), (report.Summary.Total, report.Summary.Valid, report.Summary.Invalid));
        Assert.Equal(new CountEntry("Animals", 2), report.Summary.ByCategory[0]);
        Assert.Equal(new CountEntry("Food", 1), report.Summary.ByCategory[1]);
        Assert.Equal(new CountEntry("night", 2), report.Summary.ByTag[0]);
        Assert.Equal(5, report.Summary.ByDifficulty.Count);
        Assert.Equal(3, report.Summary.ByDifficulty.Sum(e => e.Count));

        var csv = Inventory.ToCsv(report);
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, lines.Length);
        Assert.StartsWith("path,valid,puzzleId,", lines[0], StringComparison.Ordinal);
        Assert.Contains(",\"'=SUM(1,2)\",", csv, StringComparison.Ordinal);
        Assert.Contains(",'@cmd,", csv, StringComparison.Ordinal);
        Assert.DoesNotContain(",=SUM", csv, StringComparison.Ordinal);
        Assert.Contains(lines, l => l.StartsWith("broken.goodpixel,false,", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Identical_archives_are_info_and_uuid_reuse_is_an_error()
    {
        using var tmp = new TempDir();
        var a = await Make(tmp, "lib", "Fox", "Animals", Art.Photo(32, 32, 1), Art.FixedId);
        File.Copy(a.Output!, tmp.File("lib", "copy.goodpixel"));

        var copies = DuplicateFinder.Find(tmp.File("lib"), null, ct: TestContext.Current.CancellationToken);
        Assert.False(copies.HasConflicts);
        Assert.Contains(copies.Groups, g => g.Kind == "identical-archive" && g.Severity == "info" && g.Paths.Count == 2);

        await Make(tmp, "other", "Owl", "Animals", Art.Photo(32, 32, 9), Art.FixedId);
        var conflict = DuplicateFinder.Find(tmp.File("other"), [tmp.File("lib")], ct: TestContext.Current.CancellationToken);
        Assert.True(conflict.HasConflicts);
        Assert.Contains(conflict.Groups, g => g.Kind == "uuid" && g.Severity == "error");

        var validation = PackageValidator.Validate(tmp.File("other"), false, [tmp.File("lib")], ct: TestContext.Current.CancellationToken);
        Assert.False(validation.Success);
        Assert.Contains(validation.CollectionErrors, e => e.Code == "collection.uuid_conflict");
    }

    [Fact]
    public async Task Perceptual_hash_flags_similar_but_not_unrelated_art()
    {
        using var tmp = new TempDir();
        var baseArt = Art.Gradient(32, 32);
        var similar = Art.Gradient(32, 32);
        for (var y = 4; y < 8; y++)
        {
            for (var x = 4; x < 8; x++)
            {
                similar.SetPixel(x, y, 0, 0, 0, 255);
            }
        }
        await Make(tmp, "lib", "Original", "Animals", baseArt, Guid.NewGuid());
        await Make(tmp, "lib", "Variant", "Animals", similar, Guid.NewGuid());
        await Make(tmp, "lib", "Mirror", "Animals", Art.Gradient(32, 32, reverse: true), Guid.NewGuid());

        var report = DuplicateFinder.Find(tmp.File("lib"), null, ct: TestContext.Current.CancellationToken);

        var perceptual = report.Groups.Where(g => g.Kind == "perceptual").ToList();
        Assert.DoesNotContain(report.Groups, g => g.Kind == "identical-artwork");
        var pair = Assert.Single(perceptual);
        Assert.All(pair.Paths, p => Assert.DoesNotContain("mirror", p, StringComparison.Ordinal));
        Assert.False(report.HasConflicts);
    }

    [Fact]
    public async Task Identical_artwork_and_title_collisions_are_warnings()
    {
        using var tmp = new TempDir();
        var art = Art.Photo(32, 32, 4);
        await Make(tmp, "lib", "Fox", "Animals", art, Guid.NewGuid());
        await Make(tmp, "lib", "fox!", "animals", art, Guid.NewGuid());

        var report = DuplicateFinder.Find(tmp.File("lib"), null, ct: TestContext.Current.CancellationToken);

        Assert.Contains(report.Groups, g => g.Kind == "identical-artwork" && g.Severity == "warning");
        Assert.Contains(report.Groups, g => g.Kind == "title-category" && g.Severity == "warning");
        Assert.False(report.HasConflicts);
    }

    [Fact]
    public void Inspector_reports_invalid_and_missing_files()
    {
        using var tmp = new TempDir();
        File.WriteAllBytes(tmp.File("x.goodpixel"), [1, 2, 3]);
        var bad = PackageInspector.InspectFile(tmp.File("x.goodpixel"));
        Assert.False(bad.Valid);
        Assert.NotEmpty(bad.Errors);
        Assert.Equal("io.not_found", PackageInspector.InspectFile(tmp.File("none.goodpixel")).Errors[0].Code);
        Assert.Equal("io.not_found", Assert.Throws<GeneratorException>(() => PackageValidator.Enumerate(tmp.File("nodir"), false)).Code);
    }
}
