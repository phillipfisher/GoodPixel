namespace GoodPixel.Core.Geometry;

/// <summary>
/// Canvas camera. Zoom is relative to "fit" (1.0 = whole image visible); <see cref="Center"/> is the normalized image
/// point (0..1) under the viewport centre — the same convention persisted in progress state.json.
/// All view-space values are device-independent units.
/// </summary>
public sealed class Viewport
{
    public const double MinZoom = 1.0;

    /// <summary>Largest on-screen size of one cell, in device-independent units.</summary>
    public const double MaxCellSize = 96.0;

    /// <summary>Minimum maximum zoom so even small puzzles can be enlarged a bit.</summary>
    public const double MinMaxZoom = 4.0;

    private double _viewWidth = 1;
    private double _viewHeight = 1;

    public Viewport(int imageWidth, int imageHeight)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(imageWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(imageHeight, 1);
        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
    }

    public int ImageWidth { get; }

    public int ImageHeight { get; }

    public double ViewWidth => _viewWidth;

    public double ViewHeight => _viewHeight;

    /// <summary>Inner padding around the fitted artwork, in view units.</summary>
    public double Padding { get; set; } = 8;

    public double Zoom { get; private set; } = 1.0;

    public Vec2 Center { get; private set; } = new(0.5, 0.5);

    public double FitScale =>
        Math.Max(1e-6, Math.Min((_viewWidth - (2 * Padding)) / ImageWidth, (_viewHeight - (2 * Padding)) / ImageHeight));

    /// <summary>View units per image pixel.</summary>
    public double Scale => FitScale * Zoom;

    public double MaxZoom => Math.Max(MinMaxZoom, MaxCellSize / FitScale);

    public void SetViewSize(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
        {
            return;
        }

        _viewWidth = width;
        _viewHeight = height;
        Zoom = Math.Clamp(Zoom, MinZoom, MaxZoom);
        Clamp();
    }

    /// <summary>Applies persisted values, validating and clamping them.</summary>
    public void Restore(double zoom, Vec2 center)
    {
        Zoom = double.IsFinite(zoom) ? Math.Clamp(zoom, MinZoom, MaxZoom) : 1.0;
        Center = center.IsFinite ? new Vec2(Math.Clamp(center.X, 0, 1), Math.Clamp(center.Y, 0, 1)) : new Vec2(0.5, 0.5);
        Clamp();
    }

    /// <summary>
    /// Centres image point <paramref name="image"/> and zooms in until a cell is at least
    /// <paramref name="cellSize"/> view units (never zooms out; clamped to <see cref="MaxZoom"/>).
    /// </summary>
    public void FocusOn(Vec2 image, double cellSize)
    {
        if (!image.IsFinite || !double.IsFinite(cellSize))
        {
            return;
        }

        Zoom = Math.Clamp(Math.Max(Zoom, cellSize / FitScale), MinZoom, MaxZoom);
        Center = new Vec2(Math.Clamp(image.X / ImageWidth, 0, 1), Math.Clamp(image.Y / ImageHeight, 0, 1));
        Clamp();
    }

    public Vec2 ImageToView(Vec2 image) => new(
        (_viewWidth / 2) + ((image.X - (Center.X * ImageWidth)) * Scale),
        (_viewHeight / 2) + ((image.Y - (Center.Y * ImageHeight)) * Scale));

    public Vec2 ViewToImage(Vec2 view) => new(
        (Center.X * ImageWidth) + ((view.X - (_viewWidth / 2)) / Scale),
        (Center.Y * ImageHeight) + ((view.Y - (_viewHeight / 2)) / Scale));

    public GridCell? CellAt(Vec2 view)
    {
        var p = ViewToImage(view);
        var x = (int)Math.Floor(p.X);
        var y = (int)Math.Floor(p.Y);
        return (uint)x < (uint)ImageWidth && (uint)y < (uint)ImageHeight ? new GridCell(x, y) : null;
    }

    /// <summary>Moves content with the finger by <paramref name="delta"/> view units.</summary>
    public void PanBy(Vec2 delta)
    {
        if (!delta.IsFinite)
        {
            return;
        }

        Center = new Vec2(Center.X - (delta.X / (Scale * ImageWidth)), Center.Y - (delta.Y / (Scale * ImageHeight)));
        Clamp();
    }

    /// <summary>Zooms by <paramref name="factor"/> keeping the image point under <paramref name="focal"/> fixed.</summary>
    public void ZoomAbout(Vec2 focal, double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0 || !focal.IsFinite)
        {
            return;
        }

        var anchor = ViewToImage(focal);
        Zoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        var scale = Scale;
        Center = new Vec2(
            (anchor.X - ((focal.X - (_viewWidth / 2)) / scale)) / ImageWidth,
            (anchor.Y - ((focal.Y - (_viewHeight / 2)) / scale)) / ImageHeight);
        Clamp();
    }

    /// <summary>Range of image cells intersecting the view (inclusive start, exclusive end), clipped to the image.</summary>
    public (int X0, int Y0, int X1, int Y1) VisibleCells()
    {
        var tl = ViewToImage(new Vec2(0, 0));
        var br = ViewToImage(new Vec2(_viewWidth, _viewHeight));
        var x0 = Math.Clamp((int)Math.Floor(tl.X), 0, ImageWidth);
        var y0 = Math.Clamp((int)Math.Floor(tl.Y), 0, ImageHeight);
        var x1 = Math.Clamp((int)Math.Ceiling(br.X), 0, ImageWidth);
        var y1 = Math.Clamp((int)Math.Ceiling(br.Y), 0, ImageHeight);
        return (x0, y0, x1, y1);
    }

    private void Clamp()
    {
        Center = new Vec2(ClampAxis(Center.X, ImageWidth, _viewWidth), ClampAxis(Center.Y, ImageHeight, _viewHeight));
    }

    private double ClampAxis(double center, int imageSize, double viewSize)
    {
        var content = imageSize * Scale;
        var available = viewSize - (2 * Padding);
        if (content <= available)
        {
            return 0.5;
        }

        // Allow the edge of the artwork to reach the padded edge of the view, but no further.
        var half = ((viewSize / 2) - Padding) / content;
        return Math.Clamp(center, half, 1 - half);
    }
}
