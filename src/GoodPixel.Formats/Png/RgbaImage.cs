namespace GoodPixel.Formats.Png;

/// <summary>Raw 8-bit RGBA pixels, row-major, no colour management applied.</summary>
public sealed class RgbaImage
{
    public RgbaImage(int width, int height, byte[] pixels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentNullException.ThrowIfNull(pixels);
        if (pixels.LongLength != (long)width * height * 4)
        {
            throw new ArgumentException("Pixel buffer size mismatch.", nameof(pixels));
        }

        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Pixels { get; }

    public static RgbaImage Create(int width, int height) => new(width, height, new byte[checked(width * height * 4)]);

    public uint GetPixel(int x, int y)
    {
        var i = ((y * Width) + x) * 4;
        return ((uint)Pixels[i] << 24) | ((uint)Pixels[i + 1] << 16) | ((uint)Pixels[i + 2] << 8) | Pixels[i + 3];
    }

    public void SetPixel(int x, int y, byte r, byte g, byte b, byte a)
    {
        var i = ((y * Width) + x) * 4;
        Pixels[i] = r;
        Pixels[i + 1] = g;
        Pixels[i + 2] = b;
        Pixels[i + 3] = a;
    }
}
