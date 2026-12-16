using AVFoundation;
using Foundation;
using GoodPixel.Core.Feedback;
using UIKit;

namespace GoodPixel.App.Services;

public static partial class PlatformFeedback
{
    public static IAudioOutput CreateAudio() => new IosAudio();

    public static IHapticOutput CreateHaptics() => new IosHaptics();
}

/// <summary>Ambient session: mixes with other audio and honors the silent switch; never interrupts podcasts/music.</summary>
internal sealed class IosAudio : IAudioOutput
{
    private readonly Dictionary<FeedbackKind, AVAudioPlayer[]> _players = [];
    private readonly Dictionary<FeedbackKind, int> _next = [];

    public void Prepare(IReadOnlyDictionary<FeedbackKind, string> wavFiles)
    {
        var session = AVAudioSession.SharedInstance();
        session.SetCategory(AVAudioSessionCategory.Ambient, AVAudioSessionCategoryOptions.MixWithOthers, out _);
        foreach (var (kind, path) in wavFiles)
        {
            var url = NSUrl.FromFilename(path);
            var voices = new AVAudioPlayer[kind == FeedbackKind.Correct ? 3 : 1];
            for (var i = 0; i < voices.Length; i++)
            {
                var p = AVAudioPlayer.FromUrl(url, out _);
                if (p is null)
                {
                    return;
                }

                p.PrepareToPlay();
                voices[i] = p;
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
        var p = voices[i];
        p.CurrentTime = 0;
        p.Play();
    }
}

internal sealed class IosHaptics : IHapticOutput
{
    // The style-based constructor remains the only option on iOS 15-17.4 (our minimum is 15).
#pragma warning disable CA1422
    private readonly UIImpactFeedbackGenerator _light = new(UIImpactFeedbackStyle.Light);
    private readonly UIImpactFeedbackGenerator _soft = new(UIImpactFeedbackStyle.Soft);
#pragma warning restore CA1422
    private readonly UISelectionFeedbackGenerator _selection = new();
    private readonly UINotificationFeedbackGenerator _notify = new();

    public void Play(FeedbackKind kind) => MainThread.BeginInvokeOnMainThread(() =>
    {
        switch (kind)
        {
            case FeedbackKind.Correct:
                _light.ImpactOccurred(0.6f);
                break;
            case FeedbackKind.PaintActivated:
                _selection.SelectionChanged();
                break;
            case FeedbackKind.Mistake:
                _soft.ImpactOccurred(0.7f);
                NSTimer.CreateScheduledTimer(0.09, _ => _soft.ImpactOccurred(0.7f));
                break;
            case FeedbackKind.Completed:
                _notify.NotificationOccurred(UINotificationFeedbackType.Success);
                NSTimer.CreateScheduledTimer(0.25, _ => _light.ImpactOccurred(0.8f));
                NSTimer.CreateScheduledTimer(0.4, _ => _light.ImpactOccurred(1f));
                break;
        }
    });
}
