using GoodPixel.Core.Geometry;

namespace GoodPixel.Core.Input;

public enum PointerButton
{
    None,
    Left,
    Middle,
    Right,
}

public enum DesktopPointerState
{
    Idle,

    /// <summary>Left button held: cells under the cursor are coloured.</summary>
    Painting,

    /// <summary>Right or middle button held: the view follows the cursor.</summary>
    Panning,
}

/// <summary>
/// Mouse arbitration for desktop play (touch and pen keep using <see cref="GestureRecognizer"/>). Emits the same
/// <see cref="GestureEvent"/> vocabulary so the canvas has a single consumer. The first button pressed owns the
/// interaction until every button is released, so painting, panning and zooming never fight each other:
/// left = colour (click or drag), right/middle = pan, wheel = zoom about the cursor (ignored mid-paint so the
/// cells under the stroke cannot shift).
/// </summary>
public sealed class DesktopPointerRouter
{
    /// <summary>Wheel units per notch on Windows (WHEEL_DELTA).</summary>
    public const double WheelNotch = 120.0;

    /// <summary>Zoom factor of one wheel notch.</summary>
    public const double ZoomPerNotch = 1.15;

    private const double MaxStepFactor = 2.0;

    private readonly List<GestureEvent> _events = [];
    private PointerButton _owner;
    private Vec2 _last;

    public DesktopPointerState State { get; private set; }

    public IReadOnlyList<GestureEvent> Down(PointerButton button, Vec2 point)
    {
        _events.Clear();
        if (!point.IsFinite || button == PointerButton.None)
        {
            return _events;
        }

        if (State != DesktopPointerState.Idle)
        {
            // A second button while one is held never starts a competing gesture.
            return _events;
        }

        _owner = button;
        _last = point;
        if (button == PointerButton.Left)
        {
            State = DesktopPointerState.Painting;
            _events.Add(new GestureEvent(GestureEventKind.Tap, point));
        }
        else
        {
            State = DesktopPointerState.Panning;
        }

        return _events;
    }

    public IReadOnlyList<GestureEvent> Move(Vec2 point)
    {
        _events.Clear();
        if (!point.IsFinite || State == DesktopPointerState.Idle)
        {
            return _events;
        }

        var from = _last;
        _last = point;
        if (from == point)
        {
            return _events;
        }

        _events.Add(State == DesktopPointerState.Painting
            ? new GestureEvent(GestureEventKind.PaintMove, point, from)
            : new GestureEvent(GestureEventKind.Pan, point, from, point - from));
        return _events;
    }

    /// <summary>Ends the interaction when the owning button is released (an unknown button counts as the owner).</summary>
    public IReadOnlyList<GestureEvent> Up(PointerButton button, Vec2 point)
    {
        _events.Clear();
        if (State == DesktopPointerState.Idle || (button != PointerButton.None && button != _owner))
        {
            return _events;
        }

        if (point.IsFinite && point != _last)
        {
            _events.AddRange(Move(point).ToArray());
        }

        if (State == DesktopPointerState.Painting)
        {
            _events.Add(new GestureEvent(GestureEventKind.PaintEnd, _last));
        }

        Reset();
        return _events;
    }

    /// <summary>Wheel (or trackpad pinch, which Windows reports as Ctrl+wheel) zooms about the cursor.</summary>
    public IReadOnlyList<GestureEvent> Wheel(Vec2 point, double delta)
    {
        _events.Clear();
        if (!point.IsFinite || !double.IsFinite(delta) || delta == 0 || State == DesktopPointerState.Painting)
        {
            return _events;
        }

        var factor = Math.Clamp(Math.Pow(ZoomPerNotch, delta / WheelNotch), 1 / MaxStepFactor, MaxStepFactor);
        if (State == DesktopPointerState.Panning)
        {
            // Keep the pan anchor under the cursor while zooming mid-drag.
            _last = point;
        }

        _events.Add(new GestureEvent(GestureEventKind.Pinch, point, Scale: factor));
        return _events;
    }

    /// <summary>Capture lost or window deactivated: abandon any drag without further events.</summary>
    public IReadOnlyList<GestureEvent> Cancel()
    {
        _events.Clear();
        if (State == DesktopPointerState.Painting)
        {
            _events.Add(new GestureEvent(GestureEventKind.PaintEnd, _last));
        }

        Reset();
        return _events;
    }

    private void Reset()
    {
        State = DesktopPointerState.Idle;
        _owner = PointerButton.None;
    }
}
