using GoodPixel.App.Services;

namespace GoodPixel.App.Infrastructure;

/// <summary>
/// Adds a platform long press (UILongPressGestureRecognizer / Android long-click detection) to a view alongside its
/// normal tap. The action runs as soon as the press is recognized; the tap that may follow the release is suppressed.
/// The platform recognizer cancels on movement, so scrolling a list never becomes a press.
/// </summary>
public static class LongPress
{
    private const long SuppressTapMilliseconds = 800;

    public static void Attach(View view, Func<Task> onLongPress, out Func<bool> consumeSuppressedTap)
    {
        // iOS reports Started while the finger is still down, then LongPressed on release; Android may report only
        // LongPressed. Fire on whichever comes first, once per press.
        var firedThisPress = false;
        var lastActivity = long.MinValue / 2;
        var gesture = new LongPressGestureRecognizer();

        async Task FireAsync()
        {
            firedThisPress = true;
            lastActivity = Environment.TickCount64;
            AppServices.Current.Feedback.Emit(Core.Feedback.FeedbackKind.PaintActivated);
            await onLongPress();
        }

        gesture.LongPressing += async (_, e) =>
        {
            lastActivity = Environment.TickCount64;
            if (e.Status == GestureStatus.Started && !firedThisPress)
            {
                await FireAsync();
            }
            else if (e.Status == GestureStatus.Canceled)
            {
                firedThisPress = false;
            }
        };
        gesture.LongPressed += async (_, _) =>
        {
            lastActivity = Environment.TickCount64;
            if (firedThisPress)
            {
                firedThisPress = false;
                return;
            }

            await FireAsync();
            firedThisPress = false;
        };
        view.GestureRecognizers.Add(gesture);
        consumeSuppressedTap = () => Environment.TickCount64 - lastActivity < SuppressTapMilliseconds;
    }
}
