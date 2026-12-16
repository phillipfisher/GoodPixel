using GoodPixel.App.Infrastructure;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace GoodPixel.App.Controls;

/// <summary>A themed stroked line icon.</summary>
public sealed class IconView : SKCanvasView
{
    public static readonly BindableProperty IconProperty = BindableProperty.Create(nameof(Icon), typeof(string), typeof(IconView), Icons.Info, propertyChanged: Redraw);
    public static readonly BindableProperty ColorProperty = BindableProperty.Create(nameof(Color), typeof(Color), typeof(IconView), Colors.Black, propertyChanged: Redraw);

    public IconView(string icon, double size = 24)
    {
        Icon = icon;
        WidthRequest = size;
        HeightRequest = size;
        InputTransparent = true;
        SemanticProperties.SetDescription(this, string.Empty);
        AutomationProperties.SetIsInAccessibleTree(this, false);
        this.Themed(ColorProperty, Theme.Accent);
    }

    public string Icon
    {
        get => (string)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public Color Color
    {
        get => (Color)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public bool Filled { get; init; }

    private static void Redraw(BindableObject b, object o, object n) => ((IconView)b).InvalidateSurface();

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var scale = Math.Min(e.Info.Width, e.Info.Height) / 24f;
        canvas.Save();
        canvas.Translate((e.Info.Width - (24 * scale)) / 2, (e.Info.Height - (24 * scale)) / 2);
        canvas.Scale(scale);
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Color = Color.ToSKColor(),
            Style = Filled ? SKPaintStyle.Fill : SKPaintStyle.Stroke,
            StrokeWidth = 1.8f,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
        };

        canvas.DrawPath(Icons.Path(Icon), paint);
        canvas.Restore();
    }
}
