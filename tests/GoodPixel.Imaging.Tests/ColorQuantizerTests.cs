using System.Diagnostics;
using GoodPixel.Core;
using GoodPixel.Formats.Png;

namespace GoodPixel.Imaging.Tests;

public class ColorQuantizerTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(24)]
    [InlineData(100)]
    public void PaletteIsUniqueFullyUsedAndBounded(int maxColors)
    {
        var q = ColorQuantizer.Quantize(TestImages.Photo(64, 64), maxColors, TestContext.Current.CancellationToken);

        Assert.InRange(q.Palette.Count, 1, maxColors);
        Assert.Equal(q.Palette.Count, q.Palette.Distinct().Count());
        var used = new bool[q.Palette.Count];
        foreach (var i in q.Indices)
        {
            used[i] = true;
        }

        Assert.All(used, Assert.True);
        Assert.Equal(64 * 64, q.Indices.Length);
    }

    [Fact]
    public void RichImageReachesRequestedCount()
    {
        var q = ColorQuantizer.Quantize(TestImages.Photo(64, 64), 24, TestContext.Current.CancellationToken);
        Assert.Equal(24, q.Palette.Count);
    }

    [Fact]
    public void EveryPixelMapsToExactNearestPaletteColour()
    {
        var img = TestImages.Photo(48, 48);
        var q = ColorQuantizer.Quantize(img, 12, TestContext.Current.CancellationToken);
        for (var i = 0; i < q.Indices.Length; i++)
        {
            int r = img.Pixels[i * 4], g = img.Pixels[(i * 4) + 1], b = img.Pixels[(i * 4) + 2];
            var best = q.Palette.Min(c => Dist(c, r, g, b));
            Assert.Equal(best, Dist(q.Palette[q.Indices[i]], r, g, b));
        }
    }

    [Fact]
    public void PaletteSortedLightToDarkThenHueThenPacked()
    {
        var q = ColorQuantizer.Quantize(TestImages.Photo(64, 64), 40, TestContext.Current.CancellationToken);
        for (var i = 1; i < q.Palette.Count; i++)
        {
            Assert.True(ColorQuantizer.ComparePaletteOrder(q.Palette[i - 1], q.Palette[i]) < 0);
            Assert.True(Luma(q.Palette[i - 1]) >= Luma(q.Palette[i]));
        }
    }

    [Fact]
    public void IsDeterministic()
    {
        var a = ColorQuantizer.Quantize(TestImages.Photo(80, 80), 30, TestContext.Current.CancellationToken);
        var b = ColorQuantizer.Quantize(TestImages.Photo(80, 80), 30, TestContext.Current.CancellationToken);
        Assert.Equal(a.Palette, b.Palette);
        Assert.Equal(a.Indices, b.Indices);
    }

    [Fact]
    public void FewerDistinctColoursReturnsExactlyThose()
    {
        var img = RgbaImage.Create(4, 4);
        Rgb[] colours = [new(10, 20, 30), new(200, 100, 50), new(255, 255, 255)];
        for (var i = 0; i < 16; i++)
        {
            var c = colours[i % 3];
            img.SetPixel(i % 4, i / 4, c.R, c.G, c.B, 255);
        }

        var q = ColorQuantizer.Quantize(img, 10, TestContext.Current.CancellationToken);
        Assert.Equal([new Rgb(255, 255, 255), new Rgb(200, 100, 50), new Rgb(10, 20, 30)], q.Palette);
        for (var i = 0; i < 16; i++)
        {
            Assert.Equal(colours[i % 3], q.Palette[q.Indices[i]]);
        }
    }

    [Fact]
    public void SingleColourImageAndMaxOne()
    {
        var q = ColorQuantizer.Quantize(TestImages.Solid(8, 8, 1, 2, 3), 5, TestContext.Current.CancellationToken);
        Assert.Equal([new Rgb(1, 2, 3)], q.Palette);
        Assert.All(q.Indices, i => Assert.Equal(0, i));

        var one = ColorQuantizer.Quantize(TestImages.Photo(32, 32), 1, TestContext.Current.CancellationToken);
        Assert.Single(one.Palette);
        Assert.All(one.Indices, i => Assert.Equal(0, i));
    }

    [Fact]
    public void TranslucentPixelsCompositeOverWhite()
    {
        var img = RgbaImage.Create(2, 1);
        img.SetPixel(0, 0, 0, 0, 0, 0);
        img.SetPixel(1, 0, 0, 0, 0, 255);
        var q = ColorQuantizer.Quantize(img, 4, TestContext.Current.CancellationToken);
        Assert.Equal([new Rgb(255, 255, 255), new Rgb(0, 0, 0)], q.Palette);
    }

    [Fact]
    public void ObservesCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => ColorQuantizer.Quantize(TestImages.Photo(64, 64), 20, cts.Token));
    }

    [Fact]
    public void LargePhotoHundredColoursIsFast()
    {
        var img = TestImages.Photo(256, 256);
        var sw = Stopwatch.StartNew();
        var q = ColorQuantizer.Quantize(img, 100, TestContext.Current.CancellationToken);
        sw.Stop();
        Assert.Equal(100, q.Palette.Count);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Took {sw.Elapsed}");
    }

    private static long Dist(Rgb c, int r, int g, int b)
    {
        long dr = c.R - r, dg = c.G - g, db = c.B - b;
        return (2 * dr * dr) + (4 * dg * dg) + (3 * db * db);
    }

    private static int Luma(Rgb c) => (299 * c.R) + (587 * c.G) + (114 * c.B);
}
