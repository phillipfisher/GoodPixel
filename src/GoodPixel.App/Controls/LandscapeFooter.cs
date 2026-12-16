using GoodPixel.App.Infrastructure;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace GoodPixel.App.Controls;

/// <summary>Soft decorative landscape (hills, sun, pines) used at the foot of calm screens. Purely decorative.</summary>
public sealed class LandscapeFooter : SKCanvasView
{
    public LandscapeFooter(double height = 110)
    {
        HeightRequest = height;
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);
        VerticalOptions = LayoutOptions.End;
        RequestedThemeChanged();
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged += (_, _) => RequestedThemeChanged();
        }
    }

    private void RequestedThemeChanged() => InvalidateSurface();

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var c = e.Surface.Canvas;
        var w = e.Info.Width;
        var h = e.Info.Height;
        c.Clear(SKColors.Transparent);
        var dark = Theme.IsDark;
        using var p = new SKPaint { IsAntialias = true };

        using (var sky = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, h), [SKColors.Transparent, dark ? new SKColor(0x3A, 0x2A, 0x6A, 0x80) : new SKColor(0xFF, 0xE3, 0xEE, 0xC0)], SKShaderTileMode.Clamp))
        {
            p.Shader = sky;
            c.DrawRect(0, 0, w, h, p);
            p.Shader = null;
        }

        p.Color = dark ? new SKColor(0xF5, 0xC8, 0x5A, 0x90) : new SKColor(0xFF, 0xD8, 0x5A, 0xD0);
        c.DrawCircle(w * 0.5f, h * 0.72f, h * 0.32f, p);

        DrawHills(c, p, w, h, 0.55f, dark ? new SKColor(0x4B, 0x3B, 0x8C) : new SKColor(0xB9, 0xA5, 0xEE), 1.3f, 0.2f);
        DrawHills(c, p, w, h, 0.7f, dark ? new SKColor(0x37, 0x2B, 0x6E) : new SKColor(0x92, 0x7A, 0xDC), 1.9f, 1.1f);
        DrawHills(c, p, w, h, 0.84f, dark ? new SKColor(0x26, 0x1E, 0x52) : new SKColor(0x6E, 0x55, 0xC2), 2.6f, 2.3f);

        p.Color = dark ? new SKColor(0x1A, 0x14, 0x3C) : new SKColor(0x4A, 0x37, 0x96);
        foreach (var (fx, fs) in new[] { (0.05f, 1f), (0.1f, 0.7f), (0.9f, 0.85f), (0.95f, 1.1f), (0.15f, 0.55f), (0.84f, 0.6f) })
        {
            DrawPine(c, p, fx * w, h, h * 0.42f * fs);
        }
    }

    private static void DrawHills(SKCanvas c, SKPaint p, int w, int h, float baseline, SKColor color, float freq, float phase)
    {
        using var path = new SKPath();
        path.MoveTo(0, h);
        for (var x = 0; x <= w; x += Math.Max(1, w / 60))
        {
            var t = x / (float)w;
            var y = (h * baseline) - (float)(Math.Sin((t * freq * Math.PI * 2) + phase) * h * 0.09) - (float)(Math.Sin((t * freq * 5.3) + (phase * 2)) * h * 0.04);
            path.LineTo(x, y);
        }

        path.LineTo(w, h);
        path.Close();
        p.Color = color;
        c.DrawPath(path, p);
    }

    private static void DrawPine(SKCanvas c, SKPaint p, float x, float bottom, float height)
    {
        using var path = new SKPath();
        var tiers = 4;
        for (var i = 0; i < tiers; i++)
        {
            var top = bottom - height + (i * height * 0.18f);
            var half = height * (0.12f + (i * 0.06f));
            path.MoveTo(x, top);
            path.LineTo(x + half, top + (height * 0.32f));
            path.LineTo(x - half, top + (height * 0.32f));
            path.Close();
        }

        path.AddRect(new SKRect(x - (height * 0.03f), bottom - (height * 0.2f), x + (height * 0.03f), bottom));
        c.DrawPath(path, p);
    }
}
