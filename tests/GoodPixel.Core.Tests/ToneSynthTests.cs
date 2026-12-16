using System.Buffers.Binary;
using GoodPixel.Core.Feedback;

namespace GoodPixel.Core.Tests;

public class ToneSynthTests
{
    [Theory]
    [InlineData(FeedbackKind.Correct)]
    [InlineData(FeedbackKind.Mistake)]
    [InlineData(FeedbackKind.PaintActivated)]
    [InlineData(FeedbackKind.Completed)]
    public void Produces_deterministic_gentle_valid_wav(FeedbackKind kind)
    {
        var wav = ToneSynth.Create(kind);
        Assert.Equal(wav, ToneSynth.Create(kind));
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.Equal(wav.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)));
        Assert.Equal(ToneSynth.SampleRate, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)));
        Assert.Equal(wav.Length - 44, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40)));

        var samples = Samples(wav);
        var peak = samples.Max(s => Math.Abs((int)s));
        Assert.InRange(peak, 1000, short.MaxValue / 2);
        Assert.InRange(Math.Abs((int)samples[^1]), 0, 200);
    }

    [Fact]
    public void Mistake_is_lower_pitched_and_longer_than_correct()
    {
        var correct = Samples(ToneSynth.Create(FeedbackKind.Correct));
        var mistake = Samples(ToneSynth.Create(FeedbackKind.Mistake));
        Assert.True(mistake.Length > correct.Length);
        Assert.True(CrossingsPerSecond(mistake[..2000]) < CrossingsPerSecond(correct[..2000]) / 3);
    }

    [Fact]
    public void Mistake_has_energy_small_speakers_can_reproduce()
    {
        var mistake = Samples(ToneSynth.Create(FeedbackKind.Mistake))[..4000];
        var fundamental = Power(mistake, 196);
        var harmonics = Power(mistake, 392) + Power(mistake, 588);
        Assert.True(harmonics > fundamental * 0.3, $"harmonics {harmonics:E2} vs fundamental {fundamental:E2}");
    }

    private static double Power(short[] s, double freq)
    {
        // Goertzel single-bin power.
        var w = 2 * Math.PI * freq / ToneSynth.SampleRate;
        var coeff = 2 * Math.Cos(w);
        double q1 = 0, q2 = 0;
        foreach (var x in s)
        {
            var q0 = (coeff * q1) - q2 + x;
            q2 = q1;
            q1 = q0;
        }

        return (q1 * q1) + (q2 * q2) - (coeff * q1 * q2);
    }

    private static short[] Samples(byte[] wav)
    {
        var s = new short[(wav.Length - 44) / 2];
        for (var i = 0; i < s.Length; i++)
        {
            s[i] = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + (i * 2)));
        }

        return s;
    }

    private static double CrossingsPerSecond(short[] s)
    {
        var n = 0;
        for (var i = 1; i < s.Length; i++)
        {
            if ((s[i - 1] < 0) != (s[i] < 0))
            {
                n++;
            }
        }

        return n * (double)ToneSynth.SampleRate / s.Length;
    }
}
