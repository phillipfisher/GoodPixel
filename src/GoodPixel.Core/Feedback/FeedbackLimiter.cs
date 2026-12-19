namespace GoodPixel.Core.Feedback;

public enum FeedbackKind
{
    Correct,
    Mistake,
    PaintActivated,
    Completed,
}

/// <summary>
/// Maps paint outcomes to feedback and rate-limits each kind independently so fast strokes stay pleasant while
/// distinct events (a mistake among many correct cells) remain perceptible. No-ops never produce feedback.
/// </summary>
public sealed class FeedbackLimiter
{
    private readonly IMonotonicClock _clock;
    private readonly Dictionary<FeedbackKind, TimeSpan> _last = [];

    public FeedbackLimiter(IMonotonicClock clock)
    {
        _clock = clock;
    }

    public static TimeSpan MinInterval(FeedbackKind kind) => kind switch
    {
        FeedbackKind.Correct => TimeSpan.FromMilliseconds(60),
        FeedbackKind.Mistake => TimeSpan.FromMilliseconds(180),
        FeedbackKind.PaintActivated => TimeSpan.FromMilliseconds(100),
        _ => TimeSpan.Zero,
    };

    public static FeedbackKind? ForOutcome(PaintOutcome outcome) => outcome switch
    {
        PaintOutcome.Correct => FeedbackKind.Correct,
        PaintOutcome.Wrong => FeedbackKind.Mistake,
        PaintOutcome.Completed => FeedbackKind.Completed,
        _ => null,
    };

    /// <summary>Returns true if feedback of this kind should be emitted now (and records it).</summary>
    public bool TryEmit(FeedbackKind kind)
    {
        var now = _clock.Now;
        // A clock that moved backwards must never mute feedback until it catches up.
        if (_last.TryGetValue(kind, out var last) && now >= last && now - last < MinInterval(kind))
        {
            return false;
        }

        _last[kind] = now;
        return true;
    }
}
