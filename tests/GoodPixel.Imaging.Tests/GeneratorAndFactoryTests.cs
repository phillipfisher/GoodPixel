using GoodPixel.Core;
using GoodPixel.Formats.Packages;

namespace GoodPixel.Imaging.Tests;

public class GeneratorAndFactoryTests
{
    [Fact]
    public void PresetsMatchProductDefaults()
    {
        Assert.Equal(
            [(Difficulty.Beginner, 16, 5), (Difficulty.Easy, 32, 12), (Difficulty.Medium, 64, 24), (Difficulty.Hard, 128, 40), (Difficulty.Expert, 256, 75)],
            CreationPresets.All.Select(p => (p.Difficulty, p.Size, p.Colors)));
        Assert.Equal(16, CreationPresets.ClampSize(3));
        Assert.Equal(256, CreationPresets.ClampSize(1000));
        Assert.Equal(2, CreationPresets.ClampColors(1));
        Assert.Equal(100, CreationPresets.ClampColors(500));
    }

    [Fact]
    public void EachPresetGeneratesItsSizeColoursAndDifficulty()
    {
        var photo = TestImages.Photo(400, 300, seed: 99);
        var crop = new CropRect(50, 0, 300);
        foreach (var preset in CreationPresets.All)
        {
            var g = PhotoPuzzleGenerator.Generate(photo, crop, preset.Size, preset.Colors, TestContext.Current.CancellationToken);
            Assert.Equal(preset.Size, g.Width);
            Assert.Equal(preset.Size, g.Height);
            Assert.Equal(preset.Colors, g.ActualColors);
            Assert.Equal(preset.Difficulty, g.Difficulty);
            Assert.Equal(preset.Size * preset.Size, g.Image.PlayableCount);
        }
    }

    [Fact]
    public void GenerationIsDeterministicAndClampsInputs()
    {
        var photo = TestImages.Photo(120, 120, seed: 5);
        var a = PhotoPuzzleGenerator.Generate(photo, new CropRect(10, 10, 100), 32, 12, TestContext.Current.CancellationToken);
        var b = PhotoPuzzleGenerator.Generate(TestImages.Photo(120, 120, seed: 5), new CropRect(10, 10, 100), 32, 12, TestContext.Current.CancellationToken);
        Assert.Equal(a.Image.Palette, b.Image.Palette);
        Assert.Equal(a.Image.Target.ToArray(), b.Image.Target.ToArray());

        var clamped = PhotoPuzzleGenerator.Generate(photo, new CropRect(0, 0, 120), 4, 1000, TestContext.Current.CancellationToken);
        Assert.Equal(CreationPresets.MinSize, clamped.Width);
        Assert.InRange(clamped.ActualColors, 1, CreationPresets.MaxColors);
    }

    [Fact]
    public void AutoTitleUsesIsoDateAndSmallestFreeSuffix()
    {
        var date = new DateOnly(2026, 12, 15);
        Assert.Equal("Photo Puzzle \u2014 2026-12-15", PersonalPuzzleFactory.AutoTitle(date, []));
        Assert.Equal(
            "Photo Puzzle \u2014 2026-12-15 (3)",
            PersonalPuzzleFactory.AutoTitle(date, ["photo puzzle \u2014 2026-12-15", "Photo Puzzle \u2014 2026-12-15 (2)", "Photo Puzzle \u2014 2026-12-15 (4)"]));
    }

    [Fact]
    public void ResolveTitleNormalizesTruncatesAndFallsBack()
    {
        var date = new DateOnly(2026, 1, 2);
        Assert.Equal("Photo Puzzle \u2014 2026-01-02", PersonalPuzzleFactory.ResolveTitle("  \t\r\n ", date, []));
        Assert.Equal("Photo Puzzle \u2014 2026-01-02", PersonalPuzzleFactory.ResolveTitle(null, date, []));
        Assert.Equal("My Cat", PersonalPuzzleFactory.ResolveTitle("  My\u0007\u0007Cat \n", date, []));

        var longTitle = new string('a', 80);
        Assert.Equal(new string('a', 60), PersonalPuzzleFactory.ResolveTitle(longTitle, date, []));

        // 59 letters followed by a surrogate-pair emoji must not be split.
        var emoji = new string('b', 59) + "\U0001F431" + "tail";
        var resolved = PersonalPuzzleFactory.ResolveTitle(emoji, date, []);
        Assert.Equal(new string('b', 59), resolved);
        Assert.True(resolved.Length <= PersonalPuzzleFactory.MaxTitleLength);
    }

    [Fact]
    public void PackageRoundTripsAsPersonal()
    {
        var g = PhotoPuzzleGenerator.Generate(TestImages.Photo(64, 64), new CropRect(0, 0, 64), 32, 12, TestContext.Current.CancellationToken);
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        var created = new DateTimeOffset(2026, 12, 15, 22, 30, 45, 123, TimeSpan.FromHours(-6));
        var bytes = PersonalPuzzleFactory.CreatePackage(g, "Photo Puzzle \u2014 2026-12-15", id, created);

        var pkg = PuzzlePackageReader.Read(bytes);
        Assert.Equal(id, pkg.PuzzleId);
        Assert.Equal("Photo Puzzle \u2014 2026-12-15", pkg.Metadata.Name);
        Assert.Equal(PersonalPuzzleFactory.Category, pkg.Metadata.Category);
        Assert.Empty(pkg.Metadata.Tags);
        Assert.False(pkg.Metadata.DateIsDateOnly);
        Assert.Equal(new DateTimeOffset(2026, 12, 16, 4, 30, 45, TimeSpan.Zero), pkg.Metadata.DatePublished);
        Assert.Equal(g.Image.Palette, pkg.Image.Palette);
        Assert.Equal(g.Image.Target.ToArray(), pkg.Image.Target.ToArray());
        Assert.Equal(bytes, PersonalPuzzleFactory.CreatePackage(g, "Photo Puzzle \u2014 2026-12-15", id, created));
    }
}
