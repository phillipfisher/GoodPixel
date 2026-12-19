namespace GoodPixel.App.Controls;

/// <summary>
/// Thin per-colour progress bar inside a palette tile. Drawn rather than laid out: the fill is computed from the
/// current bounds at draw time, so it stays correct however the native carousel cell (UICollectionView /
/// RecyclerView) sizes, recycles or re-lays out the tile, e.g. on resume or rotation.
/// </summary>
public sealed class ColorProgressBar : GraphicsView
{
    private static readonly Color TrackColor = Color.FromRgba(255, 255, 255, 0.75);
    private static readonly Color FillColor = Color.FromArgb("#2BC84A");
    private readonly BarDrawable _drawable = new();

    public ColorProgressBar()
    {
        Drawable = _drawable;
        BackgroundColor = Colors.Transparent;
        InputTransparent = true;
        SizeChanged += (_, _) => Invalidate();
    }

    /// <summary>Hidden before the first correct pixel; otherwise shows done/total with a small visible minimum.</summary>
    public void SetProgress(int done, int total)
    {
        var fraction = total <= 0 ? 1 : Math.Clamp((double)done / total, 0, 1);
        var visible = done > 0;
        if (visible == _drawable.Visible && Math.Abs(fraction - _drawable.Fraction) < 1e-9)
        {
            return;
        }

        _drawable.Visible = visible;
        _drawable.Fraction = fraction;
        Invalidate();
    }

    private sealed class BarDrawable : IDrawable
    {
        public bool Visible { get; set; }

        public double Fraction { get; set; }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            if (!Visible || dirtyRect.Width <= 0 || dirtyRect.Height <= 0)
            {
                return;
            }

            var radius = dirtyRect.Height / 2;
            canvas.FillColor = TrackColor;
            canvas.FillRoundedRectangle(dirtyRect, radius);
            var width = Math.Min(dirtyRect.Width, Math.Max(6f, (float)(dirtyRect.Width * Fraction)));
            canvas.FillColor = FillColor;
            canvas.FillRoundedRectangle(new RectF(dirtyRect.X, dirtyRect.Y, width, dirtyRect.Height), radius);
        }
    }
}
