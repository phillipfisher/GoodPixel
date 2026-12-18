using System.Buffers.Binary;
using GoodPixel.Formats.Png;
using SkiaSharp;

namespace GoodPixel.Generator.Imaging;

/// <summary>Bounds applied to source artwork before any pixel memory is allocated.</summary>
public sealed record SourceLimits
{
    public static SourceLimits Default { get; } = new();

    public long MaxFileBytes { get; init; } = 64L * 1024 * 1024;

    public int MaxDimension { get; init; } = 16384;

    /// <summary>40 megapixels = 160 MB of RGBA.</summary>
    public long MaxPixels { get; init; } = 40L * 1000 * 1000;
}

/// <summary>Decoded source artwork with metadata already discarded.</summary>
public sealed record SourceImage(RgbaImage Pixels, string Format, int Orientation, string Sha256);

/// <summary>
/// Decodes PNG, JPEG, WebP, BMP and single-frame GIF with SkiaSharp into exact unpremultiplied sRGB RGBA.
/// EXIF orientation is applied; all metadata (EXIF, GPS, ICC, text) is dropped. Animated files are rejected.
/// HEIC/AVIF/TIFF are not supported (convert to PNG first).
/// </summary>
public static class SourceImageLoader
{
    public static SourceImage LoadFile(string path, SourceLimits? limits = null)
    {
        limits ??= SourceLimits.Default;
        FileInfo info;
        try
        {
            info = new FileInfo(path);
            if (!info.Exists)
            {
                throw new GeneratorException(ErrorKind.InvalidOptions, "source.not_found", $"Source image '{path}' does not exist.", path, "source");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new GeneratorException(ErrorKind.InvalidOptions, "source.invalid_path", $"Source path '{path}' is invalid.", path, "source", innerException: ex);
        }

        if (info.Length > limits.MaxFileBytes)
        {
            throw new GeneratorException(ErrorKind.Validation, "source.too_large", $"Source file is {info.Length} bytes; the limit is {limits.MaxFileBytes}.", path, "source");
        }

        byte[] data;
        try
        {
            data = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new GeneratorException(ErrorKind.Io, "source.unreadable", $"Cannot read source image: {ex.Message}", path, "source", innerException: ex);
        }

        return Load(data, limits, path);
    }

    public static SourceImage Load(byte[] data, SourceLimits? limits = null, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        limits ??= SourceLimits.Default;
        if (data.LongLength > limits.MaxFileBytes)
        {
            throw new GeneratorException(ErrorKind.Validation, "source.too_large", "Source image exceeds the size limit.", path, "source");
        }

        if (IsApng(data))
        {
            throw Fail("source.animated", "Animated PNG sources are not supported; export a single frame.", path);
        }

        using var stream = new SKMemoryStream(data);
        using var codec = SKCodec.Create(stream)
            ?? throw Fail("source.unsupported", "Unrecognised or corrupt image. Supported: PNG, JPEG, WebP, BMP, single-frame GIF.", path);
        var format = codec.EncodedFormat switch
        {
            SKEncodedImageFormat.Png => "png",
            SKEncodedImageFormat.Jpeg => "jpeg",
            SKEncodedImageFormat.Webp => "webp",
            SKEncodedImageFormat.Bmp => "bmp",
            SKEncodedImageFormat.Gif => "gif",
            _ => throw Fail("source.unsupported", $"Source format {codec.EncodedFormat} is not supported. Convert it to PNG.", path),
        };

        if (codec.FrameCount > 1)
        {
            throw Fail("source.animated", "Animated sources are not supported; export a single frame.", path);
        }

        var width = codec.Info.Width;
        var height = codec.Info.Height;
        if (width < 1 || height < 1)
        {
            throw Fail("source.unsupported", "Source image has no pixels.", path);
        }

        if (width > limits.MaxDimension || height > limits.MaxDimension || (long)width * height > limits.MaxPixels)
        {
            throw Fail("source.too_large", $"Source is {width}x{height}; limits are {limits.MaxDimension} per side and {limits.MaxPixels} pixels.", path);
        }

        var dstInfo = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul, SKColorSpace.CreateSrgb());
        using var bitmap = new SKBitmap(dstInfo);
        var result = codec.GetPixels(dstInfo, bitmap.GetPixels());
        if (result != SKCodecResult.Success)
        {
            throw Fail("source.corrupt", $"Source image could not be fully decoded ({result}).", path);
        }

        var pixels = bitmap.GetPixelSpan().ToArray();
        var orientation = (int)codec.EncodedOrigin;
        var image = Orient(new RgbaImage(width, height, pixels), orientation);
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data));
        return new SourceImage(image, format, orientation, sha);
    }

    /// <summary>Applies an EXIF orientation (1-8) so the result is upright.</summary>
    public static RgbaImage Orient(RgbaImage src, int orientation)
    {
        ArgumentNullException.ThrowIfNull(src);
        if (orientation is < 2 or > 8)
        {
            return src;
        }

        int w = src.Width, h = src.Height;
        var swap = orientation >= 5;
        var ow = swap ? h : w;
        var oh = swap ? w : h;
        var dst = RgbaImage.Create(ow, oh);
        var s = src.Pixels;
        var d = dst.Pixels;
        for (var y = 0; y < oh; y++)
        {
            for (var x = 0; x < ow; x++)
            {
                var (sx, sy) = orientation switch
                {
                    2 => (w - 1 - x, y),
                    3 => (w - 1 - x, h - 1 - y),
                    4 => (x, h - 1 - y),
                    5 => (y, x),
                    6 => (y, h - 1 - x),
                    7 => (w - 1 - y, h - 1 - x),
                    _ => (w - 1 - y, x),
                };
                Buffer.BlockCopy(s, ((sy * w) + sx) * 4, d, ((y * ow) + x) * 4, 4);
            }
        }

        return dst;
    }

    /// <summary>True when a PNG declares an animation control chunk before its image data.</summary>
    internal static bool IsApng(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (data.Length < 8 || !data[..8].SequenceEqual(signature))
        {
            return false;
        }

        var pos = 8;
        while (pos + 8 <= data.Length)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(data[pos..]);
            var type = data.Slice(pos + 4, 4);
            if (type.SequenceEqual("acTL"u8))
            {
                return true;
            }

            if (type.SequenceEqual("IDAT"u8) || length > int.MaxValue - 12)
            {
                return false;
            }

            pos += 12 + (int)length;
        }

        return false;
    }

    private static GeneratorException Fail(string code, string message, string? path) =>
        new(ErrorKind.Validation, code, message, path, "source");
}
