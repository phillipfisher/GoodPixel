using GoodPixel.App.Controls;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.Core;
using GoodPixel.Formats.Packages;
using GoodPixel.Imaging;
using Microsoft.Maui.Controls.Shapes;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace GoodPixel.App.Pages;

/// <summary>
/// Finished artwork. With <c>celebrate</c> it plays the one-time reveal (rainbow pixel confetti, static when
/// reduce motion is on); revisits show the same art without the celebration. Save to Photos / Share / Done.
/// </summary>
public sealed class CompletionPage : AppPage
{
    private readonly PuzzlePackage _package;
    private readonly SKBitmap _art;
    private readonly ConfettiView? _confetti;
    private bool _busy;

    public CompletionPage(PuzzlePackage package, bool celebrate)
    {
        _package = package;
        _art = Render(package.Image);
        var artView = new SKCanvasView { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill };
        artView.PaintSurface += (_, e) => DrawArt(e);
        SemanticProperties.SetDescription(artView, Labels.Format(AppResources.A11yFinishedArt, package.Metadata.Name));
        var frame = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 22 },
            Content = artView,
            HorizontalOptions = LayoutOptions.Center,
            Shadow = new Shadow { Radius = 18, Opacity = 0.2f, Offset = new Point(0, 4), Brush = new SolidColorBrush(Color.FromArgb("#5A3FB0")) },
        };
        var title = Ui.Title(celebrate ? AppResources.CompletionTitle : package.Metadata.Name, celebrate ? 34 : 26);
        var save = Ui.Primary(AppResources.SaveToPhotos, SaveAsync);
        var share = Ui.Secondary(AppResources.Share, ShareAsync);
        var done = Ui.Secondary(AppResources.Done, () => Nav.PopAsync());
        var buttons = new VerticalStackLayout { Spacing = 12, Children = { save, share, done }, MaximumWidthRequest = 460 };
        var column = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            RowSpacing = 16,
            Padding = new Thickness(Theme.PagePadding, 8, Theme.PagePadding, 20),
            MaximumWidthRequest = Theme.MaxContentWidth,
        };
        View top = celebrate ? new PixelMark(30) { HorizontalOptions = LayoutOptions.Center } : Ui.Header(string.Empty, () => Nav.PopAsync());
        column.Add(top, 0, 0);
        column.Add(title, 0, 1);
        column.Add(frame, 0, 2);
        column.Add(buttons, 0, 3);
        column.SizeChanged += (_, _) => SizeArt(frame, column);
        var root = new Grid { Children = { column } };
        if (celebrate)
        {
            _confetti = new ConfettiView(animate: !Motion.Reduced) { InputTransparent = true };
            root.Add(_confetti);
            AppServices.Current.Feedback.Emit(Core.Feedback.FeedbackKind.Completed);
            Dispatcher.Dispatch(() => SemanticScreenReader.Default.Announce(AppResources.CompletionTitle));
        }

        Body = root;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _confetti?.Start();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _confetti?.Stop();
    }

    private static void SizeArt(Border frame, Grid column)
    {
        var avail = column.Height - 16 * 3 - 280;
        var w = column.Width - (Theme.PagePadding * 2);
        var size = Math.Max(120, Math.Min(w, avail));
        frame.WidthRequest = size;
        frame.HeightRequest = size;
    }

    private void DrawArt(SKPaintSurfaceEventArgs e)
    {
        var c = e.Surface.Canvas;
        c.Clear(Theme.Resolve(Theme.SurfaceAlt).ToSKColor());
        var scale = Math.Min((float)e.Info.Width / _art.Width, (float)e.Info.Height / _art.Height);
        var w = _art.Width * scale;
        var h = _art.Height * scale;
        var dest = SKRect.Create((e.Info.Width - w) / 2, (e.Info.Height - h) / 2, w, h);
        using var img = SKImage.FromBitmap(_art);
        c.DrawImage(img, dest, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
    }

    private static SKBitmap Render(PuzzleImage p)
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

    private async Task<byte[]> ExportAsync() => await Task.Run(() => ArtworkExporter.ExportPng(_package.Image));

    private async Task SaveAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            var png = await ExportAsync();
            var result = await PlatformFilesFactory.Create().SaveToPhotosAsync(png, FileHelpers.FileTitle(_package.Metadata.Name, ".png"));
            switch (result)
            {
                case FileOpResult.Done:
                    Toast(AppResources.SavedToPhotos);
                    break;
                case FileOpResult.PermissionDenied:
                    await AlertAsync(Icons.Warning, AppResources.PhotosDeniedTitle, AppResources.PhotosDeniedMessage);
                    break;
                case FileOpResult.Failed:
                    await AlertAsync(Icons.Warning, AppResources.SaveFailedTitle, AppResources.SaveFailed);
                    break;
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ShareAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            var png = await ExportAsync();
            var path = System.IO.Path.Combine(FileHelpers.ShareDir, FileHelpers.FileTitle(_package.Metadata.Name, ".png"));
            await File.WriteAllBytesAsync(path, png);
            await Share.Default.RequestAsync(new ShareFileRequest(_package.Metadata.Name, new ShareFile(path, "image/png")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await AlertAsync(Icons.Warning, AppResources.SaveFailedTitle, AppResources.ShareFailed);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Rainbow square "pixel" confetti. Falls for ~3 s, then settles; with reduced motion it is drawn once, static.</summary>
    private sealed class ConfettiView : SKCanvasView
    {
        private static readonly SKColor[] Colors =
        [
            new(0xF2, 0x3B, 0x5B), new(0xF2, 0x8A, 0x0C), new(0xF2, 0xBE, 0x0C), new(0x22, 0xB8, 0x4A),
            new(0x1E, 0x8C, 0xF0), new(0x7B, 0x4D, 0xF0), new(0xE8, 0x4E, 0xC8), new(0x2E, 0xD3, 0xC6),
        ];

        private readonly (float X, float Y, float Vy, float Size, float Sway, int Color)[] _p;
        private readonly bool _animate;
        private IDispatcherTimer? _timer;
        private double _t;

        public ConfettiView(bool animate)
        {
            _animate = animate;
            var rnd = new Random(7);
            _p = new (float, float, float, float, float, int)[70];
            for (var i = 0; i < _p.Length; i++)
            {
                _p[i] = ((float)rnd.NextDouble(), animate ? (float)(-rnd.NextDouble() * 0.6) : (float)rnd.NextDouble(), 0.18f + (float)rnd.NextDouble() * 0.25f, 5 + rnd.Next(7), (float)rnd.NextDouble() * 6.28f, rnd.Next(Colors.Length));
            }

            PaintSurface += OnPaint;
        }

        public void Start()
        {
            if (!_animate || _timer is not null)
            {
                return;
            }

            _timer = Dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(33);
            _timer.Tick += (_, _) =>
            {
                _t += 0.033;
                InvalidateSurface();
                if (_t > 3.2)
                {
                    Stop();
                }
            };
            _timer.Start();
        }

        public void Stop() => _timer?.Stop();

        private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
        {
            var c = e.Surface.Canvas;
            c.Clear(SKColors.Transparent);
            var density = Width > 0 ? (float)(e.Info.Width / Width) : 1;
            using var paint = new SKPaint { IsAntialias = false };
            var fade = _animate ? (float)Math.Clamp(1.4 - (_t / 3.2), 0, 1) : 0.85f;
            foreach (var p in _p)
            {
                var y = _animate ? p.Y + (p.Vy * (float)_t) : p.Y;
                if (y < -0.05f || y > 1.05f)
                {
                    continue;
                }

                // Static layout keeps the center (the artwork) clear.
                if (!_animate && p.X is > 0.12f and < 0.88f && y is > 0.12f and < 0.8f)
                {
                    continue;
                }

                var x = p.X + (_animate ? 0.015f * MathF.Sin(p.Sway + (float)_t * 3) : 0);
                paint.Color = Colors[p.Color].WithAlpha((byte)(230 * fade));
                var s = p.Size * density;
                c.DrawRect(x * e.Info.Width, y * e.Info.Height, s, s, paint);
            }
        }
    }
}
