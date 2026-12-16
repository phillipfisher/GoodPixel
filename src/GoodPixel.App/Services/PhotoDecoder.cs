using GoodPixel.Formats.Png;
using SkiaSharp;

namespace GoodPixel.App.Services;

public enum PhotoDecodeStatus
{
    Ok,
    TooLarge,
    Unsupported,
}

public sealed record DecodedPhoto(PhotoDecodeStatus Status, RgbaImage? Image = null);

/// <summary>
/// Decodes a user-picked photo (JPEG/PNG/HEIF/WebP… whatever the platform codec supports) into an upright, opaque
/// working image whose longest edge is at most <see cref="MaxEdge"/>. Input bytes and decoded size are bounded so a
/// hostile or enormous file cannot exhaust memory.
/// </summary>
public static class PhotoDecoder
{
    public const int MaxEdge = 2048;
    public const long MaxFileBytes = 64L * 1024 * 1024;

    // Full-resolution decode budget for codecs that cannot downscale while decoding (e.g. PNG): 64 MiB of RGBA.
    private const long MaxFullDecodePixels = 16L * 1024 * 1024;

    public static async Task<DecodedPhoto> DecodeAsync(Stream source, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int n;
        while ((n = await source.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + n > MaxFileBytes)
            {
                return new DecodedPhoto(PhotoDecodeStatus.TooLarge);
            }

            buffer.Write(chunk, 0, n);
        }

        var bytes = buffer.ToArray();
        return await Task.Run(() => Decode(bytes), ct).ConfigureAwait(false);
    }

    public static DecodedPhoto Decode(byte[] bytes) => Decode(bytes, allowPlatformFallback: true);

    private static DecodedPhoto Decode(byte[] bytes, bool allowPlatformFallback)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
        {
            var png = allowPlatformFallback ? PlatformPhotoTranscoder.TryTranscodeToPng(bytes, MaxEdge) : null;
            return png is null ? new DecodedPhoto(PhotoDecodeStatus.Unsupported) : Decode(png, allowPlatformFallback: false);
        }

        var info = codec.Info;
        var longest = Math.Max(info.Width, info.Height);
        var scaled = longest > MaxEdge ? codec.GetScaledDimensions((float)MaxEdge / longest) : new SKSizeI(info.Width, info.Height);
        if ((long)scaled.Width * scaled.Height > MaxFullDecodePixels)
        {
            return new DecodedPhoto(PhotoDecodeStatus.TooLarge);
        }

        using var decoded = new SKBitmap(new SKImageInfo(scaled.Width, scaled.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var result = codec.GetPixels(decoded.Info, decoded.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            return new DecodedPhoto(PhotoDecodeStatus.Unsupported);
        }

        return new DecodedPhoto(PhotoDecodeStatus.Ok, Upright(decoded, codec.EncodedOrigin));
    }

    /// <summary>Applies the EXIF orientation, fits within <see cref="MaxEdge"/> and flattens transparency onto white.</summary>
    private static RgbaImage Upright(SKBitmap bmp, SKEncodedOrigin origin)
    {
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var w = swap ? bmp.Height : bmp.Width;
        var h = swap ? bmp.Width : bmp.Height;
        var fit = Math.Min(1f, (float)MaxEdge / Math.Max(w, h));
        var outW = Math.Max(1, (int)MathF.Round(w * fit));
        var outH = Math.Max(1, (int)MathF.Round(h * fit));

        using var target = new SKBitmap(new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(target))
        {
            canvas.Clear(SKColors.White);
            canvas.Scale(fit);
            canvas.Concat(OrientationMatrix(origin, bmp.Width, bmp.Height));
            using var image = SKImage.FromBitmap(bmp);
            canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }

        var pixels = target.GetPixelSpan().ToArray();
        // Opaque (cleared to white) so premultiplied equals straight alpha; force alpha to 255 regardless.
        for (var i = 3; i < pixels.Length; i += 4)
        {
            pixels[i] = 255;
        }

        return new RgbaImage(outW, outH, pixels);
    }

    /// <summary>Maps source pixels (width × height as stored) into the upright display orientation.</summary>
    internal static SKMatrix OrientationMatrix(SKEncodedOrigin origin, int width, int height) => origin switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, width, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, width, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, height, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, height, -1, 0, width, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, width, 0, 0, 1),
        _ => SKMatrix.Identity,
    };
}
