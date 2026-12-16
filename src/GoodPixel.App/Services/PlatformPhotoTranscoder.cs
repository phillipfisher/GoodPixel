namespace GoodPixel.App.Services;

/// <summary>
/// Fallback for photo formats SkiaSharp cannot decode (notably HEIC/HEIF): the native platform codec decodes the
/// photo upright and downscaled to at most the requested edge, and re-encodes it losslessly as PNG in memory.
/// Nothing is written to disk and no metadata is carried over.
/// </summary>
public static class PlatformPhotoTranscoder
{
    public static byte[]? TryTranscodeToPng(byte[] bytes, int maxEdge)
    {
        try
        {
            return Transcode(bytes, maxEdge);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return null;
        }
    }

#if ANDROID
    private static byte[]? Transcode(byte[] bytes, int maxEdge)
    {
        Android.Graphics.Bitmap? bitmap;
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            using var src = Android.Graphics.ImageDecoder.CreateSource(Java.Nio.ByteBuffer.Wrap(bytes));
            using var listener = new SizeListener(maxEdge);
            bitmap = Android.Graphics.ImageDecoder.DecodeBitmap(src, listener);
        }
        else
        {
            var bounds = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
            Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, bounds);
            var sample = 1;
            while (Math.Max(bounds.OutWidth, bounds.OutHeight) / (sample * 2) >= maxEdge)
            {
                sample *= 2;
            }

            bitmap = Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, new Android.Graphics.BitmapFactory.Options { InSampleSize = sample });
        }

        if (bitmap is null)
        {
            return null;
        }

        using (bitmap)
        {
            using var output = new MemoryStream();
            return bitmap.Compress(Android.Graphics.Bitmap.CompressFormat.Png!, 100, output) ? output.ToArray() : null;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android28.0")]
    private sealed class SizeListener(int maxEdge) : Java.Lang.Object, Android.Graphics.ImageDecoder.IOnHeaderDecodedListener
    {
        public void OnHeaderDecoded(Android.Graphics.ImageDecoder decoder, Android.Graphics.ImageDecoder.ImageInfo info, Android.Graphics.ImageDecoder.Source source)
        {
            var w = info.Size.Width;
            var h = info.Size.Height;
            var longest = Math.Max(w, h);
            if (longest > maxEdge)
            {
                var scale = (double)maxEdge / longest;
                decoder.SetTargetSize(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
            }

            decoder.Allocator = Android.Graphics.ImageDecoderAllocator.Software;
        }
    }
#elif IOS || MACCATALYST
    private static byte[]? Transcode(byte[] bytes, int maxEdge)
    {
        using var data = Foundation.NSData.FromArray(bytes);
        using var image = UIKit.UIImage.LoadFromData(data);
        if (image is null || image.Size.Width <= 0 || image.Size.Height <= 0)
        {
            return null;
        }

        // image.Size is already in display orientation; drawing applies the EXIF orientation.
        var longest = Math.Max(image.Size.Width, image.Size.Height) * image.CurrentScale;
        var scale = longest > maxEdge ? maxEdge / longest : 1;
        var size = new CoreGraphics.CGSize(
            Math.Max(1, Math.Round(image.Size.Width * image.CurrentScale * scale)),
            Math.Max(1, Math.Round(image.Size.Height * image.CurrentScale * scale)));
        var format = new UIKit.UIGraphicsImageRendererFormat { Scale = 1, Opaque = true };
        using var renderer = new UIKit.UIGraphicsImageRenderer(size, format);
        using var upright = renderer.CreateImage(_ => image.Draw(new CoreGraphics.CGRect(CoreGraphics.CGPoint.Empty, size)));
        using var png = upright.AsPNG();
        return png?.ToArray();
    }
#else
    private static byte[]? Transcode(byte[] bytes, int maxEdge) => null;
#endif
}
