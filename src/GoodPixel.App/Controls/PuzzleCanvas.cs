using System.Diagnostics;
using GoodPixel.App.Infrastructure;
using GoodPixel.Core;
using GoodPixel.Core.Geometry;
using GoodPixel.Core.Input;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace GoodPixel.App.Controls;

/// <summary>
/// Borderless gameplay canvas. True square pixels drawn nearest-neighbor; grid and numbers appear only when
/// legible. Raw touches go through <see cref="Core.Input.GestureRecognizer"/> (tap / hold-to-paint / pan / pinch) and paint
/// events are raised in image cell coordinates. Never mutates the board itself.
/// </summary>
public sealed class PuzzleCanvas : SKCanvasView
{
    private const double GridMinCell = 9;
    private const double NumberMinCell = 17;
    private const double FocusCellSize = 44;
    private const string FocusAnimation = "GoodPixelFocus";
    private static readonly TimeSpan FocusRingDuration = TimeSpan.FromSeconds(1.8);
    private readonly PaintBoard _board;
    private readonly Core.Input.GestureRecognizer _gestures = new();
    private readonly DesktopPointerRouter _mouse = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly SKBitmap _base;
    private readonly SKBitmap _highlight;
    private readonly List<int> _dirty = [];
    private readonly List<GridCell> _cells = [];
    private readonly SKFont _font = new(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), 12);
    private IDispatcherTimer? _holdTimer;
    private int _selected;
    private bool _sized;
    private (double Zoom, Vec2 Center)? _pendingRestore;
    private GridCell? _focusCell;
    private TimeSpan _focusStart;

    public PuzzleCanvas(PaintBoard board, int selectedIndex)
    {
        _board = board;
        var p = board.Puzzle;
        Viewport = new Viewport(p.Width, p.Height) { Padding = 6 };
        _base = new SKBitmap(new SKImageInfo(p.Width, p.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        _highlight = new SKBitmap(new SKImageInfo(p.Width, p.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        _selected = selectedIndex;
        RebuildBase();
        RebuildHighlight();
        EnableTouchEvents = true;
        IgnorePixelScaling = false;
        Touch += OnTouch;
        SizeChanged += (_, _) => OnResized();
        SemanticProperties.SetDescription(this, GoodPixel.App.Resources.Strings.AppResources.A11yCanvas);
        SemanticProperties.SetHint(this, GoodPixel.App.Resources.Strings.AppResources.A11yCanvasHint);
    }

    /// <summary>Paint a single cell (tap or hold start). Args: x, y, isHoldStart.</summary>
    public event Action<int, int, bool>? PaintCell;

    /// <summary>Paint every crossed cell of a stroke segment in order.</summary>
    public event Action<IReadOnlyList<GridCell>>? PaintCells;

    public event Action? ViewChanged;

    public Viewport Viewport { get; }

    public bool HighContrastGrid { get; set; }

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            if (_selected != value)
            {
                _selected = value;
                RebuildHighlight();
                InvalidateSurface();
            }
        }
    }

    public void RestoreView(double zoom, Vec2 center)
    {
        if (_sized)
        {
            Viewport.Restore(zoom, center);
            InvalidateSurface();
        }
        else
        {
            _pendingRestore = (zoom, center);
        }
    }

    /// <summary>
    /// Zooms and centres on cell <paramref name="x"/>,<paramref name="y"/> so its number is legible, then pulses a
    /// ring around it. Animated unless <paramref name="animate"/> is false (reduced motion).
    /// </summary>
    public void FocusCell(int x, int y, bool animate)
    {
        if (!_sized || !_board.Puzzle.InBounds(x, y))
        {
            return;
        }

        CancelGestures();
        this.AbortAnimation(FocusAnimation);
        var fromZoom = Viewport.Zoom;
        var fromCenter = Viewport.Center;
        Viewport.FocusOn(new Vec2(x + 0.5, y + 0.5), FocusCellSize);
        var toZoom = Viewport.Zoom;
        var toCenter = Viewport.Center;
        _focusCell = new GridCell(x, y);
        _focusStart = _clock.Elapsed;
        if (animate)
        {
            Viewport.Restore(fromZoom, fromCenter);
            new Animation(t =>
            {
                // Interpolate zoom geometrically so the motion feels even at every scale.
                var zoom = fromZoom * Math.Pow(toZoom / fromZoom, t);
                Viewport.Restore(zoom, new Vec2(fromCenter.X + ((toCenter.X - fromCenter.X) * t), fromCenter.Y + ((toCenter.Y - fromCenter.Y) * t)));
                InvalidateSurface();
            }, 0, 1, Easing.CubicInOut).Commit(this, FocusAnimation, length: 420, finished: (_, _) =>
            {
                Viewport.Restore(toZoom, toCenter);
                ViewChanged?.Invoke();
            });
        }
        else
        {
            ViewChanged?.Invoke();
        }

        Dispatcher.StartTimer(TimeSpan.FromMilliseconds(33), () =>
        {
            InvalidateSurface();
            return _focusCell is not null && _clock.Elapsed - _focusStart < FocusRingDuration;
        });
        InvalidateSurface();
    }

    /// <summary>Applies board changes since the last call to the cached bitmaps and redraws.</summary>
    public void Refresh()
    {
        _dirty.Clear();
        _board.DrainDirty(_dirty);
        if (_dirty.Count == 0)
        {
            return;
        }

        var w = _board.Puzzle.Width;
        foreach (var i in _dirty)
        {
            WriteBase(i % w, i / w);
            WriteHighlight(i % w, i / w);
        }

        InvalidateSurface();
    }

    public void Reload()
    {
        _dirty.Clear();
        _board.DrainDirty(_dirty);
        RebuildBase();
        RebuildHighlight();
        InvalidateSurface();
    }

    private bool _cancelled;

    /// <summary>Keyboard zoom about the view centre.</summary>
    public void ZoomBy(double factor)
    {
        Viewport.ZoomAbout(new Vec2(Width / 2, Height / 2), factor);
        InvalidateSurface();
        ViewChanged?.Invoke();
    }

    /// <summary>Keyboard pan; positive values move the content right/down.</summary>
    public void PanViewBy(double dx, double dy)
    {
        Viewport.PanBy(new Vec2(dx, dy));
        InvalidateSurface();
        ViewChanged?.Invoke();
    }

    public void CancelGestures()
    {
        _cancelled = true;
        _gestures.Cancel();
        _holdTimer?.Stop();
    }

    private void OnResized()
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        // SetViewSize keeps the relative zoom/focal point across rotation.
        Viewport.SetViewSize(Width, Height);
        _sized = true;
        if (_pendingRestore is { } r)
        {
            _pendingRestore = null;
            Viewport.Restore(r.Zoom, r.Center);
        }

        InvalidateSurface();
    }

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        if (Width <= 0 || CanvasSize.Width <= 0)
        {
            return;
        }

        var density = CanvasSize.Width / Width;
        var point = new Vec2(e.Location.X / density, e.Location.Y / density);
        var now = _clock.Elapsed;
        IReadOnlyList<GestureEvent> events = e.ActionType switch
        {
            SKTouchAction.Pressed => _gestures.Down(e.Id, point, now),
            SKTouchAction.Moved when e.InContact => _gestures.Move(e.Id, point, now),
            SKTouchAction.Released => _gestures.Up(e.Id, point, now),
            SKTouchAction.Cancelled => _gestures.Cancel(),
            _ => [],
        };
        Handle(events);
        if (_gestures.State == Core.Input.GestureState.Pending)
        {
            EnsureHoldTimer();
        }
    }

    private IReadOnlyList<GestureEvent> RouteMouse(SKTouchEventArgs e, Vec2 point) => e.ActionType switch
    {
        SKTouchAction.Pressed => _mouse.Down(ToButton(e.MouseButton), point),
        SKTouchAction.Moved when _mouse.State != DesktopPointerState.Idle && !e.InContact => _mouse.Cancel(),
        SKTouchAction.Moved => _mouse.Move(point),
        SKTouchAction.Released => _mouse.Up(ToButton(e.MouseButton), point),
        SKTouchAction.Cancelled => _mouse.Cancel(),
        SKTouchAction.WheelChanged => _mouse.Wheel(point, e.WheelDelta),
        _ => [],
    };

    private static PointerButton ToButton(SKMouseButton button) => button switch
    {
        SKMouseButton.Left => PointerButton.Left,
        SKMouseButton.Middle => PointerButton.Middle,
        SKMouseButton.Right => PointerButton.Right,
        _ => PointerButton.None,
    };

    private void EnsureHoldTimer()
    {
        if (_holdTimer is null)
        {
            _holdTimer = Dispatcher.CreateTimer();
            _holdTimer.Interval = TimeSpan.FromMilliseconds(15);
            _holdTimer.Tick += (_, _) =>
            {
                Handle(_gestures.Tick(_clock.Elapsed));
                if (_gestures.State != Core.Input.GestureState.Pending)
                {
                    _holdTimer!.Stop();
                }
            };
        }

        if (!_holdTimer.IsRunning)
        {
            _holdTimer.Start();
        }
    }

    private void Handle(IReadOnlyList<GestureEvent> events)
    {
        var viewChanged = false;
        _cancelled = false;

        // Snapshot: a paint can complete the puzzle and navigate, which cancels gestures and reuses the list.
        foreach (var ev in events.ToArray())
        {
            if (_cancelled)
            {
                break;
            }

            switch (ev.Kind)
            {
                case GestureEventKind.Tap:
                case GestureEventKind.PaintStart:
                    if (Viewport.CellAt(ev.Point) is { } cell)
                    {
                        PaintCell?.Invoke(cell.X, cell.Y, ev.Kind == GestureEventKind.PaintStart);
                    }

                    break;
                case GestureEventKind.PaintMove:
                    _cells.Clear();
                    GridTraversal.Collect(Viewport.ViewToImage(ev.From), Viewport.ViewToImage(ev.Point), _cells);
                    if (_cells.Count > 0)
                    {
                        PaintCells?.Invoke(_cells);
                    }

                    break;
                case GestureEventKind.Pan:
                    Viewport.PanBy(ev.Delta);
                    viewChanged = true;
                    break;
                case GestureEventKind.Pinch:
                    Viewport.ZoomAbout(ev.Point, ev.Scale);
                    Viewport.PanBy(ev.Delta);
                    viewChanged = true;
                    break;
            }
        }

        if (viewChanged)
        {
            InvalidateSurface();
            ViewChanged?.Invoke();
        }
    }

    private void RebuildBase()
    {
        var p = _board.Puzzle;
        for (var y = 0; y < p.Height; y++)
        {
            for (var x = 0; x < p.Width; x++)
            {
                WriteBase(x, y);
            }
        }
    }

    private void RebuildHighlight()
    {
        var p = _board.Puzzle;
        for (var y = 0; y < p.Height; y++)
        {
            for (var x = 0; x < p.Width; x++)
            {
                WriteHighlight(x, y);
            }
        }
    }

    private void WriteBase(int x, int y)
    {
        var p = _board.Puzzle;
        var t = p.TargetAt(x, y);
        if (t == PuzzleImage.Transparent)
        {
            _base.SetPixel(x, y, SKColors.Transparent);
            return;
        }

        var target = p.Palette[t];
        var painted = _board.PaintedAt(x, y);
        SKColor c;
        if (painted == t)
        {
            c = new SKColor(target.R, target.G, target.B);
        }
        else
        {
            var grey = BoardGrey(target);
            if ((uint)painted < (uint)p.Palette.Count)
            {
                var w = p.Palette[painted];
                c = new SKColor((byte)((w.R + grey + 1) / 2), (byte)((w.G + grey + 1) / 2), (byte)((w.B + grey + 1) / 2));
            }
            else
            {
                c = new SKColor(grey, grey, grey);
            }
        }

        _base.SetPixel(x, y, c);
    }

    /// <summary>
    /// Unsolved board grey: the thumbnail neutral grey moved 25% of the way toward white (owner decision 2026-12-18),
    /// so numbers and the selected-number highlight are easier to spot while playing.
    /// </summary>
    private static byte BoardGrey(Core.Rgb target)
    {
        var g = Imaging.ThumbnailRenderer.Neutral(target);
        return (byte)(g + ((255 - g + 2) / 4));
    }

    // Selected-but-unsolved cells: 25% darker than the original (70, 72, 84, 72) overlay (owner decision 2026-12-18).
    // Equivalent to that overlay followed by 25% black, folded into one overlay.
    private static readonly SKColor HighlightColor = new(32, 33, 39, 118);

    private void WriteHighlight(int x, int y)
    {
        var p = _board.Puzzle;
        var on = p.TargetAt(x, y) == _selected && _board.PaintedAt(x, y) != _selected;
        _highlight.SetPixel(x, y, on ? HighlightColor : SKColors.Transparent);
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(Theme.Resolve(Theme.Background).ToSKColor());
        if (!_sized || Width <= 0)
        {
            return;
        }

        var density = (float)(e.Info.Width / Width);
        var p = _board.Puzzle;
        var origin = Viewport.ImageToView(new Vec2(0, 0));
        var scale = (float)Viewport.Scale * density;
        var dest = SKRect.Create((float)origin.X * density, (float)origin.Y * density, p.Width * scale, p.Height * scale);
        var sampling = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
        using (var img = SKImage.FromBitmap(_base))
        {
            canvas.DrawImage(img, dest, sampling);
        }

        using (var hl = SKImage.FromBitmap(_highlight))
        {
            canvas.DrawImage(hl, dest, sampling);
        }

        var cellDp = Viewport.Scale;
        var (x0, y0, x1, y1) = Viewport.VisibleCells();
        if (cellDp >= GridMinCell)
        {
            DrawGrid(canvas, dest, scale, x0, y0, x1, y1, cellDp);
        }

        if (cellDp >= NumberMinCell)
        {
            DrawNumbers(canvas, dest, scale, x0, y0, x1, y1);
        }

        DrawFocusRing(canvas, dest, scale, density);
    }

    private void DrawFocusRing(SKCanvas canvas, SKRect dest, float scale, float density)
    {
        if (_focusCell is not { } c)
        {
            return;
        }

        var t = (_clock.Elapsed - _focusStart).TotalSeconds / FocusRingDuration.TotalSeconds;
        if (t >= 1)
        {
            _focusCell = null;
            return;
        }

        // Three soft pulses fading out; the ring stays at least a few points outside the cell.
        var pulse = 0.5 + (0.5 * Math.Cos(t * Math.PI * 6));
        var alpha = (byte)(255 * (1 - (t * t)));
        var pad = (float)((4 + (6 * pulse)) * density);
        var rect = SKRect.Create(dest.Left + (c.X * scale) - pad, dest.Top + (c.Y * scale) - pad, scale + (2 * pad), scale + (2 * pad));
        var radius = Math.Max(6 * density, rect.Width * 0.22f);
        using var halo = new SKPaint { Color = new SKColor(255, 255, 255, alpha), Style = SKPaintStyle.Stroke, StrokeWidth = 7 * density, IsAntialias = true };
        using var ring = new SKPaint { Color = Theme.Resolve(Theme.Accent).ToSKColor().WithAlpha(alpha), Style = SKPaintStyle.Stroke, StrokeWidth = 3.5f * density, IsAntialias = true };
        canvas.DrawRoundRect(rect, radius, radius, halo);
        canvas.DrawRoundRect(rect, radius, radius, ring);
    }

    private void DrawGrid(SKCanvas canvas, SKRect dest, float scale, int x0, int y0, int x1, int y1, double cellDp)
    {
        var alpha = HighContrastGrid ? (byte)150 : (byte)Math.Clamp((cellDp - GridMinCell) * 6 + 20, 20, 60);
        using var paint = new SKPaint { Color = new SKColor(20, 26, 70, alpha), StrokeWidth = HighContrastGrid ? 1.5f : 1f, IsAntialias = false };
        var top = dest.Top + (y0 * scale);
        var bottom = dest.Top + (y1 * scale);
        var left = dest.Left + (x0 * scale);
        var right = dest.Left + (x1 * scale);
        for (var x = x0; x <= x1; x++)
        {
            var px = dest.Left + (x * scale);
            canvas.DrawLine(px, top, px, bottom, paint);
        }

        for (var y = y0; y <= y1; y++)
        {
            var py = dest.Top + (y * scale);
            canvas.DrawLine(left, py, right, py, paint);
        }
    }

    private void DrawNumbers(SKCanvas canvas, SKRect dest, float scale, int x0, int y0, int x1, int y1)
    {
        var p = _board.Puzzle;
        using var dark = new SKPaint { Color = new SKColor(20, 26, 70, 230), IsAntialias = true };
        using var light = new SKPaint { Color = new SKColor(255, 255, 255, 240), IsAntialias = true };
        var digits2 = p.Palette.Count < 100;
        _font.Size = scale * (digits2 ? 0.46f : 0.36f);
        var baseline = _font.Size * 0.36f;
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                var t = p.TargetAt(x, y);
                if (t == PuzzleImage.Transparent)
                {
                    continue;
                }

                var painted = _board.PaintedAt(x, y);
                if (painted == t)
                {
                    continue;
                }

                var shown = _base.GetPixel(x, y);
                var lum = (0.2126 * shown.Red) + (0.7152 * shown.Green) + (0.0722 * shown.Blue);
                var cx = dest.Left + ((x + 0.5f) * scale);
                var cy = dest.Top + ((y + 0.5f) * scale) + baseline;
                canvas.DrawText((t + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), cx, cy, SKTextAlign.Center, _font, lum < 110 ? light : dark);
            }
        }
    }
}
