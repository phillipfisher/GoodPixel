using GoodPixel.Formats.Png;

namespace GoodPixel.Imaging.Tests;

internal static class TestImages
{
    /// <summary>Photo-like opaque image: smooth multi-hue gradients, a few shapes and fixed-seed noise.</summary>
    public static RgbaImage Photo(int width, int height, int seed = 1234)
    {
        var rng = new Random(seed);
        var img = RgbaImage.Create(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var fx = (double)x / width;
                var fy = (double)y / height;
                var r = (255 * fx) + rng.Next(-20, 21);
                var g = (255 * fy) + rng.Next(-20, 21);
                var b = (255 * (1 - (fx * fy))) + rng.Next(-20, 21);
                var dx = fx - 0.5;
                var dy = fy - 0.5;
                if ((dx * dx) + (dy * dy) < 0.04)
                {
                    r = 250 - (r / 3);
                    g = 220 - (g / 4);
                    b = b / 4;
                }

                img.SetPixel(x, y, Clamp(r), Clamp(g), Clamp(b), 255);
            }
        }

        return img;
    }

    public static RgbaImage Solid(int width, int height, byte r, byte g, byte b)
    {
        var img = RgbaImage.Create(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                img.SetPixel(x, y, r, g, b, 255);
            }
        }

        return img;
    }

    private static byte Clamp(double v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);
}
