using GoodPixel.Core.Geometry;

namespace GoodPixel.Core.Input;

public enum GestureEventKind
{
    /// <summary>Quick single-finger touch-up before slop/hold: colour the cell at <see cref="GestureEvent.Point"/>.</summary>
    Tap,

    /// <summary>Hold activated paint mode: haptic tick and paint the cell at <see cref="GestureEvent.Point"/>.</summary>
    PaintStart,

    /// <summary>Paint every cell crossed from <see cref="GestureEvent.From"/> to <see cref="GestureEvent.Point"/>.</summary>
    PaintMove,

    PaintEnd,

    /// <summary>Move content by <see cref="GestureEvent.Delta"/>.</summary>
    Pan,

    /// <summary>Zoom by <see cref="GestureEvent.Scale"/> about <see cref="GestureEvent.Point"/>, then pan by <see cref="GestureEvent.Delta"/>.</summary>
    Pinch,
}

public readonly record struct GestureEvent(GestureEventKind Kind, Vec2 Point, Vec2 From = default, Vec2 Delta = default, double Scale = 1.0);

public sealed record GestureOptions
{
    /// <summary>Movement (device-independent units) that turns a press into a pan.</summary>
    public double TouchSlop { get; init; } = 8.0;

    /// <summary>Hold duration that activates paint mode.</summary>
    public TimeSpan HoldDuration { get; init; } = TimeSpan.FromMilliseconds(250);
}

public enum GestureState
{
    Idle,
    Pending,
    Panning,
    Painting,
    Pinching,

    /// <summary>After a pinch or cancel, ignore input until every finger is lifted.</summary>
    WaitingForRelease,
}

/// <summary>
/// Deterministic touch arbitration for the canvas. Feed raw pointer events with a monotonic timestamp and call
/// <see cref="Tick"/> from a timer so a stationary hold activates painting. Never touches puzzle state itself.
/// </summary>
public sealed class GestureRecognizer
{
    private readonly GestureOptions _options;
    private readonly Dictionary<long, Vec2> _pointers = [];
    private readonly List<GestureEvent> _events = [];
    private long _primary;
    private Vec2 _start;
    private Vec2 _last;
    private TimeSpan _startTime;
    private long _pinchA;
    private long _pinchB;
    private Vec2 _pinchFocal;
    private double _pinchDistance;

    public GestureRecognizer(GestureOptions? options = null)
    {
        _options = options ?? new GestureOptions();
    }

    public GestureState State { get; private set; } = GestureState.Idle;

    /// <summary>Time at which <see cref="Tick"/> should next be called while pending, if any.</summary>
    public TimeSpan? HoldDeadline => State == GestureState.Pending ? _startTime + _options.HoldDuration : null;

    public IReadOnlyList<GestureEvent> Down(long pointerId, Vec2 point, TimeSpan time)
    {
        _events.Clear();
        if (!point.IsFinite)
        {
            return _events;
        }

        _pointers[pointerId] = point;
        switch (State)
        {
            case GestureState.Idle:
                if (_pointers.Count == 1)
                {
                    State = GestureState.Pending;
                    _primary = pointerId;
                    _start = point;
                    _last = point;
                    _startTime = time;
                }
                else
                {
                    State = GestureState.WaitingForRelease;
                }

                break;
            case GestureState.Pending:
                CheckHold(time);
                if (State == GestureState.Painting)
                {
                    _events.Add(new GestureEvent(GestureEventKind.PaintEnd, _last));
                }

                BeginPinch(pointerId);
                break;
            case GestureState.Panning:
                BeginPinch(pointerId);
                break;
            case GestureState.Painting:
                _events.Add(new GestureEvent(GestureEventKind.PaintEnd, _last));
                BeginPinch(pointerId);
                break;
            case GestureState.Pinching:
            case GestureState.WaitingForRelease:
                // Extra fingers are ignored.
                break;
        }

        return _events;
    }

    public IReadOnlyList<GestureEvent> Move(long pointerId, Vec2 point, TimeSpan time)
    {
        _events.Clear();
        if (!point.IsFinite || !_pointers.ContainsKey(pointerId))
        {
            return _events;
        }

        _pointers[pointerId] = point;
        switch (State)
        {
            case GestureState.Pending when pointerId == _primary:
                CheckHold(time);
                if (State == GestureState.Painting)
                {
                    EmitPaintMove(point);
                }
                else if (Vec2.Distance(point, _start) > _options.TouchSlop)
                {
                    State = GestureState.Panning;
                    _events.Add(new GestureEvent(GestureEventKind.Pan, point, _start, point - _start));
                    _last = point;
                }

                break;
            case GestureState.Panning when pointerId == _primary:
                _events.Add(new GestureEvent(GestureEventKind.Pan, point, _last, point - _last));
                _last = point;
                break;
            case GestureState.Painting when pointerId == _primary:
                EmitPaintMove(point);
                break;
            case GestureState.Pinching when pointerId == _pinchA || pointerId == _pinchB:
                var a = _pointers[_pinchA];
                var b = _pointers[_pinchB];
                var focal = Vec2.Midpoint(a, b);
                var distance = Vec2.Distance(a, b);
                var scale = _pinchDistance > 0.5 && distance > 0.5 ? distance / _pinchDistance : 1.0;
                _events.Add(new GestureEvent(GestureEventKind.Pinch, focal, _pinchFocal, focal - _pinchFocal, scale));
                _pinchFocal = focal;
                if (distance > 0.5)
                {
                    _pinchDistance = distance;
                }

                break;
        }

        return _events;
    }

    public IReadOnlyList<GestureEvent> Up(long pointerId, Vec2 point, TimeSpan time)
    {
        _events.Clear();
        if (!_pointers.Remove(pointerId))
        {
            return _events;
        }

        switch (State)
        {
            case GestureState.Pending when pointerId == _primary:
                CheckHold(time);
                if (State == GestureState.Painting)
                {
                    _events.Add(new GestureEvent(GestureEventKind.PaintEnd, _last));
                }
                else if (point.IsFinite && Vec2.Distance(point, _start) <= _options.TouchSlop)
                {
                    _events.Add(new GestureEvent(GestureEventKind.Tap, point));
                }

                State = GestureState.Idle;
                break;
            case GestureState.Panning when pointerId == _primary:
                State = GestureState.Idle;
                break;
            case GestureState.Painting when pointerId == _primary:
                if (point.IsFinite && point != _last)
                {
                    EmitPaintMove(point);
                }

                _events.Add(new GestureEvent(GestureEventKind.PaintEnd, _last));
                State = GestureState.Idle;
                break;
            case GestureState.Pinching:
            case GestureState.WaitingForRelease:
                State = _pointers.Count == 0 ? GestureState.Idle : GestureState.WaitingForRelease;
                break;
        }

        if (_pointers.Count == 0)
        {
            State = GestureState.Idle;
        }

        return _events;
    }

    /// <summary>Platform cancellation, rotation, backgrounding or navigation: abandon without new marks.</summary>
    public IReadOnlyList<GestureEvent> Cancel()
    {
        _events.Clear();
        if (State == GestureState.Painting)
        {
            _events.Add(new GestureEvent(GestureEventKind.PaintEnd, _last));
        }

        _pointers.Clear();
        State = GestureState.Idle;
        return _events;
    }

    public IReadOnlyList<GestureEvent> Tick(TimeSpan time)
    {
        _events.Clear();
        CheckHold(time);
        return _events;
    }

    private void CheckHold(TimeSpan time)
    {
        if (State == GestureState.Pending && time - _startTime >= _options.HoldDuration)
        {
            State = GestureState.Painting;
            _last = _start;
            _events.Add(new GestureEvent(GestureEventKind.PaintStart, _start));
        }
    }

    private void EmitPaintMove(Vec2 point)
    {
        if (point == _last)
        {
            return;
        }

        _events.Add(new GestureEvent(GestureEventKind.PaintMove, point, _last));
        _last = point;
    }

    private void BeginPinch(long secondPointer)
    {
        if (!_pointers.ContainsKey(_primary))
        {
            State = GestureState.WaitingForRelease;
            return;
        }

        State = GestureState.Pinching;
        _pinchA = _primary;
        _pinchB = secondPointer;
        var a = _pointers[_pinchA];
        var b = _pointers[_pinchB];
        _pinchFocal = Vec2.Midpoint(a, b);
        _pinchDistance = Vec2.Distance(a, b);
    }
}
