using System.Buffers.Binary;

namespace GoodPixel.Core.Feedback;

/// <summary>
/// Deterministically synthesizes the app's original, gentle feedback sounds as 16-bit mono PCM WAV files
/// (no third-party audio assets).
/// </summary>
public static class ToneSynth
{
    public const int SampleRate = 44100;

    public static byte[] Create(FeedbackKind kind) => kind switch
    {
        FeedbackKind.Correct => Wav(Render(0.05, t => Bell(t, 1320, 55) * 0.22 + Bell(t, 2640, 90) * 0.05)),
        FeedbackKind.Mistake => Wav(Render(0.26, t => (Soft(t, 196, 30) * Window(t, 0, 0.1)) + (Soft(t - 0.13, 165, 30) * Window(t, 0.13, 0.1)))),
        FeedbackKind.PaintActivated => Wav(Render(0.025, t => Bell(t, 1900, 160) * 0.14)),
        FeedbackKind.Completed => Wav(Render(1.1, Fanfare)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static double Fanfare(double t)
    {
        double[] notes = [523.25, 659.25, 783.99, 1046.5];
        var v = 0.0;
        for (var i = 0; i < notes.Length; i++)
        {
            var start = i * 0.11;
            if (t >= start)
            {
                v += Bell(t - start, notes[i], 4.5) * 0.16;
            }
        }

        return v + (t >= 0.44 ? Bell(t - 0.44, 1567.98, 6) * 0.06 : 0);
    }

    private static double Bell(double t, double freq, double decay) =>
        t < 0 ? 0 : Math.Sin(2 * Math.PI * freq * t) * Math.Exp(-decay * t) * Attack(t);

    // Harmonics carry the low "dull" pitch on small phone speakers that cannot reproduce the ~200 Hz fundamental.
    private static double Soft(double t, double freq, double decay) =>
        t < 0 ? 0 : ((Math.Sin(2 * Math.PI * freq * t) * 0.6) + (Math.Sin(4 * Math.PI * freq * t) * 0.32)
            + (Math.Sin(6 * Math.PI * freq * t) * 0.18) + (Math.Sin(8 * Math.PI * freq * t) * 0.07)) * Math.Exp(-decay * t) * Attack(t) * 0.3;

    private static double Attack(double t) => Math.Min(1, t / 0.004);

    private static double Window(double t, double start, double length) => t < start || t > start + length ? 0 : 1;

    private static short[] Render(double seconds, Func<double, double> f)
    {
        var n = (int)(seconds * SampleRate);
        var samples = new short[n];
        var fade = Math.Min(n / 4, SampleRate / 200);
        for (var i = 0; i < n; i++)
        {
            var v = f(i / (double)SampleRate);
            if (i >= n - fade)
            {
                v *= (n - i) / (double)fade;
            }

            samples[i] = (short)Math.Round(Math.Clamp(v, -1, 1) * short.MaxValue);
        }

        return samples;
    }

    private static byte[] Wav(short[] samples)
    {
        var data = samples.Length * 2;
        var bytes = new byte[44 + data];
        var s = bytes.AsSpan();
        "RIFF"u8.CopyTo(s);
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], 36 + data);
        "WAVEfmt "u8.CopyTo(s[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(s[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(s[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(s[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(s[28..], SampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(s[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(s[34..], 16);
        "data"u8.CopyTo(s[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[40..], data);
        for (var i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(s[(44 + (i * 2))..], samples[i]);
        }

        return bytes;
    }
}
