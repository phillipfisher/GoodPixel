namespace GoodPixel.Core;

/// <summary>
/// Autosave timing: save 60 s after the first unsaved change (not reset by further touches), and never when clean.
/// Revisions guarantee an older save cannot clear the dirty flag of a newer change.
/// </summary>
public sealed class AutosavePolicy
{
    private readonly IMonotonicClock _clock;
    private TimeSpan? _dirtySince;
    private long _latestRevision;
    private long _committedRevision;

    public AutosavePolicy(IMonotonicClock clock, TimeSpan? interval = null)
    {
        _clock = clock;
        Interval = interval ?? TimeSpan.FromSeconds(60);
    }

    public TimeSpan Interval { get; }

    public bool IsDirty => _latestRevision != _committedRevision;

    public long LatestRevision => _latestRevision;

    public void MarkChanged(long revision)
    {
        if (revision <= _latestRevision)
        {
            return;
        }

        _latestRevision = revision;
        _dirtySince ??= _clock.Now;
    }

    public bool IsDue => IsDirty && _dirtySince is { } since && _clock.Now - since >= Interval;

    public TimeSpan? DueAt => IsDirty ? _dirtySince + Interval : null;

    /// <summary>Records a durable commit of <paramref name="revision"/>.</summary>
    public void MarkCommitted(long revision)
    {
        if (revision > _committedRevision)
        {
            _committedRevision = Math.Min(revision, _latestRevision);
        }

        _dirtySince = IsDirty ? _clock.Now : null;
    }

    /// <summary>Resets tracking (for example after Restart) to a new baseline revision.</summary>
    public void Reset(long revision)
    {
        _latestRevision = revision;
        _committedRevision = revision;
        _dirtySince = null;
    }
}
