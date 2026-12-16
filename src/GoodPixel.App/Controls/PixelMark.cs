using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace GoodPixel.App.Controls;

/// <summary>The rainbow pixel cluster brand mark (vector re-creation of the approved logo mark).</summary>
public sealed class PixelMark : SKCanvasView
{
    // x, y, w, h, start color, end color in an 885-unit design space (shared with the app icon SVG).
    internal static readonly (float X, float Y, float W, float H, uint A, uint B)[] Tiles =
    [
        (165, 293, 148, 152, 0xFFFF5A4E, 0xFFFF2A1E),
        (327, 185, 138, 136, 0xFFFFA035, 0xFFFF6A00),
        (480, 222, 110, 100, 0xFFFFE81A, 0xFFFFC000),
        (515, 117, 72, 70, 0xFFFFE600, 0xFFFFBA00),
        (609, 169, 86, 84, 0xFFFF5AA5, 0xFFFF1F78),
        (701, 102, 60, 58, 0xFFFF4F9A, 0xFFFF1F70),
        (328, 335, 138, 120, 0xFFFFD21A, 0xFFFFB000),
        (480, 335, 177, 132, 0xFFC8F000, 0xFF26D10A),
        (125, 462, 148, 143, 0xFFFF3DC0, 0xFFC800C8),
        (287, 470, 153, 143, 0xFFFFF000, 0xFFFFBE00),
        (455, 482, 130, 123, 0xFF00F5B0, 0xFF00C8B8),
        (600, 488, 76, 134, 0xFF00EAD8, 0xFF00C8E0),
        (172, 618, 106, 108, 0xFFB624FF, 0xFF8410F0),
        (293, 628, 147, 148, 0xFF4A63FF, 0xFF1030FF),
        (455, 618, 135, 123, 0xFF00E8FF, 0xFF0090FF),
    ];

    public PixelMark(double size)
    {
        WidthRequest = size;
        HeightRequest = size;
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);
    }

    public static void Draw(SKCanvas canvas, SKRect bounds)
    {
        const float minX = 125, minY = 102, span = 689;
        var s = Math.Min(bounds.Width, bounds.Height) / span;
        var ox = bounds.MidX - (((761 - minX) / 2) * s);
        var oy = bounds.MidY - ((span / 2) * s);
        using var paint = new SKPaint { IsAntialias = true };
        foreach (var t in Tiles)
        {
            var r = new SKRect(ox + ((t.X - minX) * s), oy + ((t.Y - minY) * s), ox + ((t.X - minX + t.W) * s), oy + ((t.Y - minY + t.H) * s));
            using var shader = SKShader.CreateLinearGradient(new SKPoint(r.Left, r.Top), new SKPoint(r.Right, r.Bottom), [new SKColor(t.A), new SKColor(t.B)], SKShaderTileMode.Clamp);
            paint.Shader = shader;
            var radius = Math.Min(r.Width, r.Height) * 0.16f;
            canvas.DrawRoundRect(r, radius, radius, paint);
        }
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        e.Surface.Canvas.Clear(SKColors.Transparent);
        Draw(e.Surface.Canvas, new SKRect(0, 0, e.Info.Width, e.Info.Height));
    }
}
