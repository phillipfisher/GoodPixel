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

    public TimeSpan Now => TimeSpan.FromTicks(System.Diagnostics.Stopwatch.GetTimestamp() * TimeSpan.TicksPerSecond / System.Diagnostics.Stopwatch.Frequency);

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
