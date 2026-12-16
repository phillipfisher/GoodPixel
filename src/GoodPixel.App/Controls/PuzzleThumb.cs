using GoodPixel.App.Infrastructure;
using GoodPixel.App.Services;
using GoodPixel.Core.Library;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace GoodPixel.App.Controls;

/// <summary>
/// Square puzzle thumbnail drawn nearest-neighbor from the cached render. Unstarted puzzles show the neutral
/// silhouette, in-progress a partial painting with a percent pill, completed the full art with a check badge.
/// </summary>
public sealed class PuzzleThumb : SKCanvasView
{
    public static readonly BindableProperty ItemProperty =
        BindableProperty.Create(nameof(Item), typeof(LibraryItem), typeof(PuzzleThumb), propertyChanged: (b, _, _) => ((PuzzleThumb)b).Load());

    private SKBitmap? _bitmap;
    private string? _key;
    private int _loadVersion;

    public PuzzleThumb()
    {
        IgnorePixelScaling = false;
        EnableTouchEvents = false;
        InputTransparent = true;
    }

    public LibraryItem? Item
    {
        get => (LibraryItem?)GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    public double CornerRadius { get; init; } = 14;

    public bool ShowBadges { get; init; } = true;

    public bool ShowPercent { get; set; } = true;

    private async void Load()
    {
        var item = Item;
        var version = ++_loadVersion;
        if (item is null)
        {
            _bitmap = null;
            _key = null;
            InvalidateSurface();
            return;
        }

        var key = ThumbnailCache.KeyFor(item);
        if (key == _key && _bitmap is not null)
        {
            InvalidateSurface();
            return;
        }

        _key = key;
        _bitmap = AppServices.Current.Thumbnails.TryGet(key);
        InvalidateSurface();
        if (_bitmap is not null)
        {
            return;
        }

        var bmp = await AppServices.Current.Thumbnails.GetAsync(item);
        if (version == _loadVersion)
        {
            _bitmap = bmp;
            InvalidateSurface();
        }
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var info = e.Info;
        var scale = info.Width / Math.Max(1, (float)Width);
        var radius = (float)CornerRadius * scale;
        var rect = new SKRect(0, 0, info.Width, info.Height);
        using var clip = new SKRoundRect(rect, radius, radius);
        canvas.Save();
        canvas.ClipRoundRect(clip, antialias: true);
        var bg = Theme.Resolve(Theme.SurfaceAlt).ToSKColor();
        canvas.Clear(bg);
        if (_bitmap is { } bmp)
        {
            var fit = Math.Min(rect.Width / bmp.Width, rect.Height / bmp.Height);
            var w = bmp.Width * fit;
            var h = bmp.Height * fit;
            var dest = SKRect.Create(rect.MidX - (w / 2), rect.MidY - (h / 2), w, h);
            using var image = SKImage.FromBitmap(bmp);
            canvas.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        }

        canvas.Restore();
        if (!ShowBadges || Item is not { } item)
        {
            return;
        }

        if (item.Status == ProgressStatus.InProgress && ShowPercent)
        {
            DrawPercent(canvas, info, scale, item.Percent);
        }
        else if (item.Status == ProgressStatus.Completed)
        {
            DrawCheck(canvas, info, scale);
        }
    }

    private static void DrawPercent(SKCanvas canvas, SKImageInfo info, float scale, int percent)
    {
        var text = string.Format(System.Globalization.CultureInfo.CurrentCulture, GoodPixel.App.Resources.Strings.AppResources.PercentFormat, percent);
        using var font = new SKFont(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), 13 * scale);
        var tw = font.MeasureText(text);
        var pad = 8 * scale;
        var h = 24 * scale;
        var r = SKRect.Create(pad, info.Height - pad - h, tw + (pad * 2), h);
        using var bg = new SKPaint { Color = new SKColor(20, 26, 70, 220), IsAntialias = true };
        canvas.DrawRoundRect(r, h / 2, h / 2, bg);
        using var fg = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawText(text, r.Left + pad, r.MidY + (font.Size * 0.36f), SKTextAlign.Left, font, fg);
    }

    private static void DrawCheck(SKCanvas canvas, SKImageInfo info, float scale)
    {
        var d = 28 * scale;
        var pad = 8 * scale;
        var c = new SKPoint(info.Width - pad - (d / 2), info.Height - pad - (d / 2));
        using var bg = new SKPaint { Color = Theme.Resolve(Theme.Success).ToSKColor(), IsAntialias = true };
        canvas.DrawCircle(c, d / 2, bg);
        using var stroke = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.6f * scale, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        using var path = new SKPath();
        path.MoveTo(c.X - (d * 0.22f), c.Y + (d * 0.02f));
        path.LineTo(c.X - (d * 0.05f), c.Y + (d * 0.19f));
        path.LineTo(c.X + (d * 0.24f), c.Y - (d * 0.16f));
        canvas.DrawPath(path, stroke);
    }
}

/// <summary>Five dots, filled up to the difficulty level, in that level's color. Decorative; callers give text.</summary>
public sealed class DifficultyDots : SKCanvasView
{
    private Core.Difficulty _level;

    public DifficultyDots(Core.Difficulty level)
    {
        _level = level;
        WidthRequest = 54;
        HeightRequest = 12;
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);
    }

    public Core.Difficulty Level
    {
        get => _level;
        set
        {
            _level = value;
            InvalidateSurface();
        }
    }

    public static Color ColorFor(Core.Difficulty d) => d switch
    {
        Core.Difficulty.Beginner => Color.FromArgb("#22B84A"),
        Core.Difficulty.Easy => Color.FromArgb("#1E8CF0"),
        Core.Difficulty.Medium => Color.FromArgb("#F2BE0C"),
        Core.Difficulty.Hard => Color.FromArgb("#F28A0C"),
        _ => Color.FromArgb("#E8214E"),
    };

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var scale = e.Info.Width / Math.Max(1, (float)Width);
        var r = 4.5f * scale;
        var gap = 11 * scale;
        using var on = new SKPaint { Color = ColorFor(_level).ToSKColor(), IsAntialias = true };
        using var off = new SKPaint { Color = Theme.Resolve(Theme.Divider).ToSKColor(), IsAntialias = true };
        for (var i = 0; i < 5; i++)
        {
            canvas.DrawCircle(r + (i * gap), e.Info.Height / 2f, r, i <= (int)_level ? on : off);
        }
    }
}
