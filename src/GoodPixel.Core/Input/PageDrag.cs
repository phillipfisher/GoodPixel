namespace GoodPixel.Core.Input;

/// <summary>
/// Mouse drag-to-swipe for a horizontally paged view (touch already pages natively). A press becomes a drag once
/// the pointer travels <see cref="StartDistance"/> mostly horizontally; a mostly vertical move abandons it. While
/// dragging, the content follows the pointer. On release the view moves one page in the drag direction if the
/// drag passed <see cref="FlipFraction"/> of a page (capped at <see cref="MaxFlipDistance"/>); otherwise it springs back.
/// </summary>
public sealed class PageDrag
{
    public const double StartDistance = 8;
    public const double FlipFraction = 0.2;
    public const double MaxFlipDistance = 80;

    private double _startX;
    private double _startY;
    private double _startOffset;
    private bool _pressed;

    public bool IsDragging { get; private set; }

    /// <summary>Starts tracking a primary-button press. <paramref name="offset"/> is the current scroll offset.</summary>
    public void Press(double x, double y, double offset)
    {
        _startX = x;
        _startY = y;
        _startOffset = offset;
        _pressed = true;
        IsDragging = false;
    }

    /// <summary>
    /// Returns the scroll offset to show, clamped to [0, <paramref name="maxOffset"/>], or null when not dragging.
    /// </summary>
    public double? Move(double x, double y, double maxOffset)
    {
        if (!_pressed)
        {
            return null;
        }

        var dx = x - _startX;
        var dy = y - _startY;
        if (!IsDragging)
        {
            if (Math.Abs(dx) >= StartDistance && Math.Abs(dx) > Math.Abs(dy))
            {
                IsDragging = true;
            }
            else
            {
                if (Math.Abs(dy) >= StartDistance)
                {
                    _pressed = false;
                }

                return null;
            }
        }

        return Math.Clamp(_startOffset - dx, 0, Math.Max(0, maxOffset));
    }

    /// <summary>
    /// Ends the press. Returns the page to settle on after a drag, or null if the press never became a drag.
    /// </summary>
    public int? Release(double x, double pageWidth, int pageCount)
    {
        var dragging = IsDragging;
        _pressed = false;
        IsDragging = false;
        if (!dragging || pageCount <= 0 || pageWidth <= 0)
        {
            return null;
        }

        var start = Math.Clamp((int)Math.Round(_startOffset / pageWidth), 0, pageCount - 1);
        var dx = x - _startX;
        var threshold = Math.Min(pageWidth * FlipFraction, MaxFlipDistance);
        var target = dx <= -threshold ? start + 1 : dx >= threshold ? start - 1 : start;
        return Math.Clamp(target, 0, pageCount - 1);
    }

    /// <summary>Abandons the press (e.g. capture lost). Returns true if a drag was in progress.</summary>
    public bool Cancel()
    {
        var dragging = IsDragging;
        _pressed = false;
        IsDragging = false;
        return dragging;
    }
}
