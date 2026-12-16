using GoodPixel.Core;
using GoodPixel.Core.Feedback;
using GoodPixel.Storage.Settings;

namespace GoodPixel.App.Services;

public interface IAudioOutput
{
    /// <summary>Loads the WAV clips; called once off the UI thread.</summary>
    void Prepare(IReadOnlyDictionary<FeedbackKind, string> wavFiles);

    /// <summary>Plays without requesting audio focus or interrupting other media; silent when the device is muted.</summary>
    void Play(FeedbackKind kind);
}

public interface IHapticOutput
{
    void Play(FeedbackKind kind);
}

/// <summary>Routes gameplay outcomes to sound/haptics, honoring the independent user toggles and rate limits.</summary>
public sealed class FeedbackService
{
    private readonly SettingsStore _settings;
    private readonly IAudioOutput _audio;
    private readonly IHapticOutput _haptics;
    private readonly FeedbackLimiter _limiter = new(SystemClock.Instance);
    private readonly Lazy<bool> _prepared;

    public FeedbackService(SettingsStore settings, IAudioOutput audio, IHapticOutput haptics)
    {
        _settings = settings;
        _audio = audio;
        _haptics = haptics;
        _prepared = new Lazy<bool>(PrepareAudio);
    }

    /// <summary>Synthesizes clips into the cache folder and loads them. Safe to call repeatedly.</summary>
    public Task WarmUpAsync() => Task.Run(() => _ = _prepared.Value);

    public void Emit(FeedbackKind kind)
    {
        if (!_limiter.TryEmit(kind))
        {
            return;
        }

        var s = _settings.Current;
        if (s.SoundEnabled && _prepared.IsValueCreated && _prepared.Value)
        {
            Safe(() => _audio.Play(kind));
        }

        if (s.HapticsEnabled)
        {
            Safe(() => _haptics.Play(kind));
        }
    }

    public void Outcome(PaintOutcome outcome)
    {
        if (FeedbackLimiter.ForOutcome(outcome) is { } kind)
        {
            Emit(kind);
        }
    }

    private bool PrepareAudio()
    {
        try
        {
            var dir = Path.Combine(FileSystem.Current.CacheDirectory, "sounds-v2");
            Directory.CreateDirectory(dir);
            var files = new Dictionary<FeedbackKind, string>();
            foreach (var kind in Enum.GetValues<FeedbackKind>())
            {
                var path = Path.Combine(dir, kind + ".wav");
                var bytes = ToneSynth.Create(kind);
                if (!File.Exists(path) || new FileInfo(path).Length != bytes.Length)
                {
                    File.WriteAllBytes(path, bytes);
                }

                files[kind] = path;
            }

            _audio.Prepare(files);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    private static void Safe(Action a)
    {
        try
        {
            a();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Feedback is best-effort and must never interrupt painting.
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }
}
