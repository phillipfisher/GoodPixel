using System.Diagnostics;

namespace GoodPixel.Generator.Tests;

public class PerformanceTests
{
    [Fact]
    public async Task Photo_256_at_100_colours_generates_within_bound()
    {
        using var tmp = new TempDir();
        var src = Art.WritePng(tmp.File("photo.png"), Art.Photo(256, 256, 3));
        var request = Art.Request(src, tmp.File("out"), Art.Custom(256, 256, 100, ProcessingMode.Photo));

        var sw = Stopwatch.StartNew();
        var result = await new PuzzleGenerator().GenerateAsync(request, TestContext.Current.CancellationToken);
        sw.Stop();

        Assert.Equal(100, result.Colors);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), $"Generation took {sw.Elapsed}.");
    }
}
