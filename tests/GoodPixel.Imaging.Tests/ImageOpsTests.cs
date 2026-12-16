using GoodPixel.Formats.Png;

namespace GoodPixel.Imaging.Tests;

public class ImageOpsTests
{
    [Fact]
    public void CropCopiesRegionAndValidatesBounds()
    {
        var img = TestImages.Photo(10, 8);
        var c = ImageOps.Crop(img, new CropRect(3, 2, 5));
        Assert.Equal(5, c.Width);
        Assert.Equal(img.GetPixel(3, 2), c.GetPixel(0, 0));
        Assert.Equal(img.GetPixel(7, 6), c.GetPixel(4, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageOps.Crop(img, new CropRect(4, 0, 7)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageOps.Crop(img, new CropRect(-1, 0, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageOps.Crop(img, new CropRect(0, 0, 0)));
    }

    [Fact]
    public void ResizeAreaAveragesExactFractionalCoverage()
    {
        // 3 -> 2 columns: output 0 = s0 + 0.5*s1, output 1 = 0.5*s1 + s2 (each weight sum 1.5).
        var img = RgbaImage.Create(3, 1);
        img.SetPixel(0, 0, 0, 0, 0, 255);
        img.SetPixel(1, 0, 90, 90, 90, 255);
        img.SetPixel(2, 0, 240, 240, 240, 255);
        var r = ImageOps.ResizeArea(img, 2, 1, TestContext.Current.CancellationToken);
        Assert.Equal(30, r.Pixels[0]);
        Assert.Equal(190, r.Pixels[4]);
        Assert.Equal(255, r.Pixels[3]);
    }

    [Fact]
    public void ResizeAreaPremultipliesAlpha()
    {
        var img = RgbaImage.Create(2, 1);
        img.SetPixel(0, 0, 255, 0, 0, 0);
        img.SetPixel(1, 0, 0, 0, 200, 255);
        var r = ImageOps.ResizeArea(img, 1, 1, TestContext.Current.CancellationToken);
        Assert.Equal([0, 0, 200, 128], r.Pixels);
    }

    [Fact]
    public void ResizeAreaIsDeterministicAndUpscaleUsesNearest()
    {
        var img = TestImages.Photo(97, 61);
        Assert.Equal(ImageOps.ResizeArea(img, 32, 20, TestContext.Current.CancellationToken).Pixels, ImageOps.ResizeArea(img, 32, 20, TestContext.Current.CancellationToken).Pixels);

        var small = TestImages.Photo(2, 2);
        var up = ImageOps.ResizeArea(small, 4, 4, TestContext.Current.CancellationToken);
        Assert.Equal(small.GetPixel(1, 1), up.GetPixel(3, 2));
        Assert.Equal(small.GetPixel(0, 1), up.GetPixel(1, 3));
    }

    [Fact]
    public void ScaleNearestReplicatesBlocks()
    {
        var img = TestImages.Photo(3, 2);
        var s = ImageOps.ScaleNearest(img, 4);
        Assert.Equal(12, s.Width);
        Assert.Equal(8, s.Height);
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 12; x++)
            {
                Assert.Equal(img.GetPixel(x / 4, y / 4), s.GetPixel(x, y));
            }
        }
    }

    [Fact]
    public void DownsamplePreservesAspectAndNoOpsWhenSmall()
    {
        var img = TestImages.Photo(400, 300);
        var d = ImageOps.Downsample(img, 100);
        Assert.Equal(100, d.Width);
        Assert.Equal(75, d.Height);
        Assert.Same(img, ImageOps.Downsample(img, 400));
    }
}
