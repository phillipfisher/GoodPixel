using GoodPixel.Core;
using GoodPixel.Formats;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Png;

namespace GoodPixel.Imaging.Tests;

public class ThumbnailAndExportTests
{
    private static PuzzleImage Fixture(string name) =>
        PuzzlePackageReader.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".goodpixel"))).Image;

    private static PuzzleImage WithTransparency()
    {
        Rgb[] palette = [new(255, 0, 0), new(0, 0, 255), new(20, 200, 20)];
        int[] target = [0, 1, PuzzleImage.Transparent, 2, 0, 1];
        return new PuzzleImage(3, 2, palette, target);
    }

    [Theory]
    [InlineData("beginner")]
    [InlineData("expert")]
    public void NotStartedRevealsNoChroma(string fixture)
    {
        var puzzle = Fixture(fixture);
        var thumb = ThumbnailRenderer.Render(puzzle, [], 128);
        Assert.True(Math.Max(thumb.Width, thumb.Height) <= 128);
        for (var i = 0; i < thumb.Pixels.Length; i += 4)
        {
            var p = thumb.Pixels.AsSpan(i, 4);
            if (p[3] == 0)
            {
                continue;
            }

            Assert.Equal(p[0], p[1]);
            Assert.Equal(p[1], p[2]);
            Assert.InRange(p[0], ThumbnailRenderer.NeutralMin, ThumbnailRenderer.NeutralMax);
        }
    }

    [Fact]
    public void TransparentStaysTransparentAndUnpaintedBoardIsNotStarted()
    {
        var puzzle = WithTransparency();
        var thumb = ThumbnailRenderer.Render(puzzle, [-1, -1, -1, -1, -1, -1], 3);
        Assert.Equal(3, thumb.Width);
        Assert.Equal(0u, thumb.GetPixel(2, 0) & 0xFF);
        var red = ThumbnailRenderer.Neutral(new Rgb(255, 0, 0));
        Assert.Equal(((uint)red << 24) | ((uint)red << 16) | ((uint)red << 8) | 0xFF, thumb.GetPixel(0, 0));
        Assert.Equal(ThumbnailMode.NotStarted, ThumbnailRenderer.Classify(puzzle, [-1, -1, -1, -1, -1, -1]));
    }

    [Fact]
    public void InProgressShowsCorrectExactlyAndWrongBlendedOverNeutral()
    {
        var puzzle = WithTransparency();
        int[] painted = [0, 0, -1, -1, 0, 1];
        Assert.Equal(ThumbnailMode.Progress, ThumbnailRenderer.Classify(puzzle, painted));
        var thumb = ThumbnailRenderer.Render(puzzle, painted, 3);

        Assert.Equal(0xFF0000FFu, thumb.GetPixel(0, 0));
        Assert.Equal(0x0000FFFFu, thumb.GetPixel(2, 1));
        Assert.Equal(0xFF0000FFu, thumb.GetPixel(1, 1));

        var grey = ThumbnailRenderer.Neutral(new Rgb(0, 0, 255));
        var expectedWrong = new Rgb((byte)((255 + grey + 1) / 2), (byte)((grey + 1) / 2), (byte)((grey + 1) / 2));
        Assert.Equal(((uint)expectedWrong.Packed << 8) | 0xFF, thumb.GetPixel(1, 0));

        var g = ThumbnailRenderer.Neutral(new Rgb(20, 200, 20));
        Assert.Equal(((uint)g << 24) | ((uint)g << 16) | ((uint)g << 8) | 0xFF, thumb.GetPixel(0, 1));
        Assert.Equal(0u, thumb.GetPixel(2, 0) & 0xFF);
    }

    [Fact]
    public void CompletedEqualsTargetArtScaledNearest()
    {
        var puzzle = Fixture("medium");
        var painted = puzzle.Target.ToArray();
        Assert.Equal(ThumbnailMode.Completed, ThumbnailRenderer.Classify(puzzle, painted));
        var thumb = ThumbnailRenderer.Render(puzzle, painted, 200);
        var scale = 200 / Math.Max(puzzle.Width, puzzle.Height);
        Assert.Equal(ImageOps.ScaleNearest(PuzzlePackageWriter.ToRgba(puzzle), scale).Pixels, thumb.Pixels);
    }

    [Fact]
    public void LargePuzzleDownscalesByNearestSampling()
    {
        var puzzle = Fixture("expert");
        var thumb = ThumbnailRenderer.Render(puzzle, puzzle.Target, 50, ThumbnailMode.Completed);
        Assert.True(Math.Max(thumb.Width, thumb.Height) <= 50);
        var allowed = puzzle.Palette.Select(c => ((uint)c.Packed << 8) | 0xFF).Append(0u).ToHashSet();
        for (var y = 0; y < thumb.Height; y++)
        {
            for (var x = 0; x < thumb.Width; x++)
            {
                var p = thumb.GetPixel(x, y);
                Assert.Contains((p & 0xFF) == 0 ? 0u : p, allowed);
            }
        }
    }

    [Theory]
    [InlineData(16, 16, 256)]
    [InlineData(160, 160, 25)]
    [InlineData(256, 256, 16)]
    [InlineData(256, 100, 16)]
    [InlineData(5000, 4000, 1)]
    [InlineData(4097, 1, 1)]
    public void ExportScaleIsLargestIntegerWithin4096(int w, int h, int expected) =>
        Assert.Equal(expected, ArtworkExporter.ExportScale(w, h));

    [Fact]
    public void ExportedPngDecodesToNearestUpscaledArtWithAlpha()
    {
        var puzzle = WithTransparency();
        // Export targets external photo apps, so decode with limits large enough for a 4096-edge image.
        var limits = FormatLimits.Default with { MaxPixels = 4096L * 4096, MaxDecodedBytes = 128L * 1024 * 1024 };
        var decoded = PngDecoder.Decode(ArtworkExporter.ExportPng(puzzle), limits);
        var scale = ArtworkExporter.ExportScale(3, 2);
        Assert.Equal(3 * scale, decoded.Width);
        Assert.Equal(2 * scale, decoded.Height);
        Assert.Equal(ImageOps.ScaleNearest(PuzzlePackageWriter.ToRgba(puzzle), scale).Pixels, decoded.Pixels);
        Assert.Equal(0u, decoded.GetPixel((2 * scale) + 5, 3));
    }
}
