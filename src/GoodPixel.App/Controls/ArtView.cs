using GoodPixel.Core;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace GoodPixel.App.Controls;

/// <summary>Draws a puzzle's finished target art with crisp nearest-neighbor scaling, centered and letterboxed.</summary>
public sealed class ArtView : SKCanvasView
{
    private SKBitmap? _bitmap;

    public ArtView(PuzzleImage? image = null)
    {
        InputTransparent = true;
        if (image is not null)
        {
            Image = image;
        }
    }

    public PuzzleImage? Image
    {
        set
        {
            _bitmap?.Dispose();
            _bitmap = value is null ? null : Render(value);
            InvalidateSurface();
        }
    }

    public static SKBitmap Render(PuzzleImage p)
    {
        var bmp = new SKBitmap(new SKImageInfo(p.Width, p.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        for (var y = 0; y < p.Height; y++)
        {
            for (var x = 0; x < p.Width; x++)
            {
                var t = p.TargetAt(x, y);
                bmp.SetPixel(x, y, t == PuzzleImage.Transparent ? SKColors.Transparent : new SKColor(p.Palette[t].R, p.Palette[t].G, p.Palette[t].B));
            }
        }

        return bmp;
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var c = e.Surface.Canvas;
        c.Clear(SKColors.Transparent);
        if (_bitmap is null)
        {
            return;
        }

        var scale = Math.Min((float)e.Info.Width / _bitmap.Width, (float)e.Info.Height / _bitmap.Height);
        var w = _bitmap.Width * scale;
        var h = _bitmap.Height * scale;
        using var img = SKImage.FromBitmap(_bitmap);
        c.DrawImage(img, SKRect.Create((e.Info.Width - w) / 2, (e.Info.Height - h) / 2, w, h), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
    }
}
