using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.Formats.Png;
using GoodPixel.Imaging;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace GoodPixel.App.Pages;

/// <summary>
/// Square crop: the photo is pinched/dragged under a fixed square frame and always covers it (no blank corners).
/// Starts with the largest centered square, so screen-reader users can simply continue.
/// </summary>
public sealed class CropPage : AppPage
{
    private readonly RgbaImage _photo;
    private readonly CropCanvas _canvas;

    public CropPage(RgbaImage photo)
    {
        _photo = photo;
        _canvas = new CropCanvas(photo);
        SemanticProperties.SetDescription(_canvas, AppResources.A11yCropArea);
        var frame = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 22 },
            Content = _canvas,
            BackgroundColor = Color.FromRgb(20, 22, 40),
        };
        var next = Ui.Primary(AppResources.Next, NextAsync);
        next.MaximumWidthRequest = 460;
        var grid = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            RowSpacing = 14,
            Padding = new Thickness(Theme.PagePadding, 8, Theme.PagePadding, 20),
            MaximumWidthRequest = Theme.MaxContentWidth,
        };
        grid.Add(Ui.Header(AppResources.Tagline, () => Nav.PopAsync()), 0, 0);
        grid.Add(Ui.ScreenTitle(AppResources.CropTitle, AppResources.CropSubtitle), 0, 1);
        grid.Add(frame, 0, 2);
        grid.Add(next, 0, 3);
        Body = grid;
    }

    private Task NextAsync() => Nav.PushAsync(new CreateDifficultyPage(new CreationSession(_photo, _canvas.Crop)));

    private sealed class CropCanvas : SKCanvasView
    {
        private const float MinCropPixels = 16;
        private readonly SKImage _image;
        private readonly int _w;
        private readonly int _h;
        private readonly Dictionary<long, SKPoint> _touches = [];

        // Crop square in source pixels (center + edge); this is the state, the view transform derives from it.
        private float _cx;
        private float _cy;
        private float _size;
        private SKRect _square;

        public CropCanvas(RgbaImage photo)
        {
            _w = photo.Width;
            _h = photo.Height;
            var info = new SKImageInfo(_w, _h, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var bmp = new SKBitmap(info);
            photo.Pixels.CopyTo(bmp.GetPixelSpan());
            _image = SKImage.FromBitmap(bmp);
            _size = Math.Min(_w, _h);
            _cx = _w / 2f;
            _cy = _h / 2f;
            EnableTouchEvents = true;
            IgnorePixelScaling = false;
            Touch += OnTouch;
            PaintSurface += OnPaint;
        }

        public CropRect Crop
        {
            get
            {
                var size = Math.Clamp((int)MathF.Round(_size), 1, Math.Min(_w, _h));
                var x = Math.Clamp((int)MathF.Round(_cx - (_size / 2)), 0, _w - size);
                var y = Math.Clamp((int)MathF.Round(_cy - (_size / 2)), 0, _h - size);
                return new CropRect(x, y, size);
            }
        }

        private float PixelScale => _square.Width / _size;

        private void OnTouch(object? sender, SKTouchEventArgs e)
        {
            e.Handled = true;
            switch (e.ActionType)
            {
                case SKTouchAction.Pressed:
                    _touches[e.Id] = e.Location;
                    break;
                case SKTouchAction.Moved when _touches.ContainsKey(e.Id):
                    var before = Snapshot();
                    _touches[e.Id] = e.Location;
                    var after = Snapshot();
                    Apply(before, after);
                    break;
                case SKTouchAction.Released or SKTouchAction.Cancelled or SKTouchAction.Exited:
                    _touches.Remove(e.Id);
                    break;
            }
        }

        private (SKPoint Center, float Spread) Snapshot()
        {
            var pts = _touches.Values.Take(2).ToArray();
            if (pts.Length == 0)
            {
                return (SKPoint.Empty, 0);
            }

            if (pts.Length == 1)
            {
                return (pts[0], 0);
            }

            var c = new SKPoint((pts[0].X + pts[1].X) / 2, (pts[0].Y + pts[1].Y) / 2);
            return (c, SKPoint.Distance(pts[0], pts[1]));
        }

        private void Apply((SKPoint Center, float Spread) before, (SKPoint Center, float Spread) after)
        {
            if (_square.Width <= 0)
            {
                return;
            }

            var scale = PixelScale;

            // Source point under the gesture center stays under it while zooming.
            var anchorX = _cx + ((before.Center.X - _square.MidX) / scale);
            var anchorY = _cy + ((before.Center.Y - _square.MidY) / scale);
            if (before.Spread > 0 && after.Spread > 0)
            {
                _size = Math.Clamp(_size * (before.Spread / after.Spread), MinCropPixels, Math.Min(_w, _h));
            }

            var newScale = _square.Width / _size;
            _cx = anchorX - ((after.Center.X - _square.MidX) / newScale);
            _cy = anchorY - ((after.Center.Y - _square.MidY) / newScale);
            var half = _size / 2;
            _cx = Math.Clamp(_cx, half, _w - half);
            _cy = Math.Clamp(_cy, half, _h - half);
            InvalidateSurface();
        }

        private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
        {
            var c = e.Surface.Canvas;
            var info = e.Info;
            c.Clear(new SKColor(20, 22, 40));
            var density = Width > 0 ? (float)(info.Width / Width) : 1;
            var margin = 22 * density;
            var edge = Math.Max(10, Math.Min(info.Width, info.Height) - (2 * margin));
            _square = SKRect.Create((info.Width - edge) / 2, (info.Height - edge) / 2, edge, edge);
            var scale = PixelScale;
            var dest = SKRect.Create(_square.MidX - (_cx * scale), _square.MidY - (_cy * scale), _w * scale, _h * scale);
            c.DrawImage(_image, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

            using var dim = new SKPaint { Color = new SKColor(10, 12, 30, 150) };
            using (var outside = new SKPath { FillType = SKPathFillType.EvenOdd })
            {
                outside.AddRect(SKRect.Create(info.Width, info.Height));
                outside.AddRect(_square);
                c.DrawPath(outside, dim);
            }

            using var line = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f * density, IsAntialias = true };
            c.DrawRect(_square, line);
            using var knob = new SKPaint { Color = SKColors.White, IsAntialias = true };
            var r = 9 * density;
            foreach (var p in new[] { new SKPoint(_square.Left, _square.Top), new SKPoint(_square.Right, _square.Top), new SKPoint(_square.Left, _square.Bottom), new SKPoint(_square.Right, _square.Bottom) })
            {
                c.DrawRoundRect(SKRect.Create(p.X - r, p.Y - r, 2 * r, 2 * r), r * 0.45f, r * 0.45f, knob);
            }
        }
    }
}
