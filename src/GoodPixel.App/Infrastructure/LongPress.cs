using GoodPixel.App.Services;

namespace GoodPixel.App.Infrastructure;

/// <summary>
/// Adds a long-press (~500 ms, little movement) to a view alongside its normal tap. A long press suppresses the
/// tap that would follow it. Lists call <see cref="CancelAll"/> when scrolling so a drag never becomes a press.
/// </summary>
public static class LongPress
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(500);
    private static readonly HashSet<State> Pending = [];

    public static void Attach(View view, Func<Task> onLongPress, out Func<bool> consumeSuppressedTap)
    {
        var state = new State();
        var pointer = new PointerGestureRecognizer();
        pointer.PointerPressed += (_, e) =>
        {
            state.Start = e.GetPosition(view);
            state.Version++;
            var version = state.Version;
            Pending.Add(state);
            view.Dispatcher.DispatchDelayed(Duration, async () =>
            {
                if (state.Version != version || !Pending.Contains(state))
                {
                    return;
                }

                Pending.Remove(state);
                state.Fired = true;
                AppServices.Current.Feedback.Emit(Core.Feedback.FeedbackKind.PaintActivated);
                await onLongPress();
            });
        };
        pointer.PointerMoved += (_, e) =>
        {
            if (state.Start is { } s && e.GetPosition(view) is { } p && (Math.Abs(p.X - s.X) > 10 || Math.Abs(p.Y - s.Y) > 10))
            {
                Cancel(state);
            }
        };
        pointer.PointerReleased += (_, _) => Cancel(state);
        pointer.PointerExited += (_, _) => Cancel(state);
        view.GestureRecognizers.Add(pointer);
        consumeSuppressedTap = () =>
        {
            if (state.Fired)
            {
                state.Fired = false;
                return true;
            }

            return false;
        };
    }

    public static void CancelAll()
    {
        foreach (var s in Pending)
        {
            s.Version++;
        }

        Pending.Clear();
    }

    private static void Cancel(State state)
    {
        state.Version++;
        Pending.Remove(state);
    }

    private sealed class State
    {
        public Point? Start;
        public int Version;
        public bool Fired;
    }
}
