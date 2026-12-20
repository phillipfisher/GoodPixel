using GoodPixel.Core.Feedback;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace GoodPixel.App.Services;

public static partial class PlatformFeedback
{
    public static IAudioOutput CreateAudio() => new WindowsAudio();

    /// <summary>Desktops have no haptic motor; haptics are a silent no-op.</summary>
    public static IHapticOutput CreateHaptics() => new NoHaptics();
}

internal sealed class NoHaptics : IHapticOutput
{
    public void Play(FeedbackKind kind)
    {
    }
}

/// <summary>Short effect clips through MediaPlayer (shared audio, never interrupts other apps).</summary>
internal sealed class WindowsAudio : IAudioOutput, IDisposable
{
    private readonly Dictionary<FeedbackKind, MediaPlayer[]> _players = [];
    private readonly Dictionary<FeedbackKind, int> _next = [];

    public void Prepare(IReadOnlyDictionary<FeedbackKind, string> wavFiles)
    {
        foreach (var (kind, path) in wavFiles)
        {
            var voices = new MediaPlayer[kind == FeedbackKind.Correct ? 3 : 1];
            for (var i = 0; i < voices.Length; i++)
            {
                voices[i] = new MediaPlayer
                {
                    AudioCategory = MediaPlayerAudioCategory.GameEffects,
                    AutoPlay = false,
                    Source = MediaSource.CreateFromUri(new Uri(path)),
                };
            }

            _players[kind] = voices;
            _next[kind] = 0;
        }
    }

    public void Play(FeedbackKind kind)
    {
        if (!_players.TryGetValue(kind, out var voices))
        {
            return;
        }

        var i = _next[kind];
        _next[kind] = (i + 1) % voices.Length;
        var player = voices[i];
        player.PlaybackSession.Position = TimeSpan.Zero;
        player.Play();
    }

    public void Dispose()
    {
        foreach (var voices in _players.Values)
        {
            foreach (var p in voices)
            {
                p.Dispose();
            }
        }

        _players.Clear();
    }
}
