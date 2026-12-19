namespace GoodPixel.Core.Input;

/// <summary>
/// Counts consecutive taps on one target. A tap more than <see cref="Window"/> after the previous one, or on a
/// different target, starts a new run. <see cref="Register"/> returns true when the run reaches
/// <see cref="Required"/> taps, then resets.
/// </summary>
public sealed class TapCounter
{
    private int _target = int.MinValue;
    private int _count;
    private TimeSpan _last;

    public TapCounter(int required = 3, TimeSpan? window = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(required, 1);
        Required = required;
        Window = window ?? TimeSpan.FromMilliseconds(450);
    }

    public int Required { get; }

    /// <summary>Maximum gap between consecutive taps of one run.</summary>
    public TimeSpan Window { get; }

    public bool Register(int target, TimeSpan now)
    {
        if (target != _target || _count == 0 || now - _last > Window || now < _last)
        {
            _target = target;
            _count = 0;
        }

        _last = now;
        _count++;
        if (_count < Required)
        {
            return false;
        }

        _count = 0;
        return true;
    }
}
