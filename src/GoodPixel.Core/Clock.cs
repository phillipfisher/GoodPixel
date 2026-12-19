namespace GoodPixel.Core;

/// <summary>Monotonic time source; injectable for deterministic tests.</summary>
public interface IMonotonicClock
{
    TimeSpan Now { get; }
}

/// <summary>Wall-clock UTC time source; injectable for deterministic tests.</summary>
public interface IWallClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IMonotonicClock, IWallClock
{
    public static SystemClock Instance { get; } = new();

    public TimeSpan Now => FromTimestamp(System.Diagnostics.Stopwatch.GetTimestamp(), System.Diagnostics.Stopwatch.Frequency);

    /// <summary>
    /// Converts a Stopwatch timestamp without overflow. iOS/Android count nanoseconds since boot, so the naive
    /// <c>timestamp * TicksPerSecond</c> overflows after ~15 minutes of device uptime and time jumps backwards.
    /// </summary>
    public static TimeSpan FromTimestamp(long timestamp, long frequency)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(frequency, 1);
        var seconds = Math.DivRem(timestamp, frequency, out var remainder);
        return TimeSpan.FromTicks((seconds * TimeSpan.TicksPerSecond) + (remainder * TimeSpan.TicksPerSecond / frequency));
    }

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed class ManualClock : IMonotonicClock, IWallClock
{
    public ManualClock(DateTimeOffset? start = null)
    {
        UtcNow = start ?? new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
    }

    public TimeSpan Now { get; private set; }

    public DateTimeOffset UtcNow { get; private set; }

    public void Advance(TimeSpan by)
    {
        Now += by;
        UtcNow += by;
    }
}
