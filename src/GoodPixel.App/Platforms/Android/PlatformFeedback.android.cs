using Android.Content;
using Android.Media;
using Android.OS;
using GoodPixel.Core.Feedback;

namespace GoodPixel.App.Services;

public static partial class PlatformFeedback
{
    public static IAudioOutput CreateAudio() => new AndroidAudio();

    public static IHapticOutput CreateHaptics() => new AndroidHaptics();
}

/// <summary>SoundPool with game usage: never requests audio focus, so podcasts/music keep playing unducked.</summary>
internal sealed class AndroidAudio : IAudioOutput
{
    private readonly Dictionary<FeedbackKind, int> _ids = [];
    private SoundPool? _pool;

    public void Prepare(IReadOnlyDictionary<FeedbackKind, string> wavFiles)
    {
        var attrs = new AudioAttributes.Builder()!
            .SetUsage(AudioUsageKind.Game)!
            .SetContentType(AudioContentType.Sonification)!
            .Build();
        _pool = new SoundPool.Builder()!.SetMaxStreams(4)!.SetAudioAttributes(attrs)!.Build()!;
        foreach (var (kind, path) in wavFiles)
        {
            _ids[kind] = _pool.Load(path, 1);
        }
    }

    public void Play(FeedbackKind kind)
    {
        if (_pool is null || !_ids.TryGetValue(kind, out var id))
        {
            return;
        }

        var am = (AudioManager?)Platform.AppContext.GetSystemService(Context.AudioService);
        if (am is not null && am.RingerMode != RingerMode.Normal)
        {
            return;
        }

        _pool.Play(id, 1f, 1f, 1, 0, 1f);
    }
}

internal sealed class AndroidHaptics : IHapticOutput
{
    private readonly Vibrator? _vibrator;

    public AndroidHaptics()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            var vm = (VibratorManager?)Platform.AppContext.GetSystemService(Context.VibratorManagerService);
            _vibrator = vm?.DefaultVibrator;
        }
        else
        {
#pragma warning disable CA1422
            _vibrator = (Vibrator?)Platform.AppContext.GetSystemService(Context.VibratorService);
#pragma warning restore CA1422
        }
    }

    public void Play(FeedbackKind kind)
    {
        if (_vibrator is null || !_vibrator.HasVibrator)
        {
            return;
        }

        var effect = kind switch
        {
            FeedbackKind.Correct => (OperatingSystem.IsAndroidVersionAtLeast(29) ? VibrationEffect.CreatePredefined(VibrationEffect.EffectTick) : VibrationEffect.CreateOneShot(12, 60)),
            FeedbackKind.PaintActivated => (OperatingSystem.IsAndroidVersionAtLeast(29) ? VibrationEffect.CreatePredefined(VibrationEffect.EffectClick) : VibrationEffect.CreateOneShot(18, 90)),
            FeedbackKind.Mistake => VibrationEffect.CreateWaveform([0, 28, 70, 28], [0, 70, 0, 70], -1),
            FeedbackKind.Completed => VibrationEffect.CreateWaveform([0, 30, 60, 30, 60, 40, 80, 90], [0, 80, 0, 120, 0, 170, 0, 220], -1),
            _ => null,
        };
        if (effect is null)
        {
            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            _vibrator.Vibrate(effect, VibrationAttributes.CreateForUsage((int)VibrationAttributesUsageType.Touch));
        }
        else
        {
            _vibrator.Vibrate(effect);
        }
    }
}
