using System.Globalization;

namespace GoodPixel.Core;

/// <summary>An exact 8-bit sRGB colour. No alpha: Good Pixel stores colour and playability separately.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public int Packed => (R << 16) | (G << 8) | B;

    public static Rgb FromPacked(int packed) => new((byte)(packed >> 16), (byte)(packed >> 8), (byte)packed);

    /// <summary>Uppercase #RRGGBB.</summary>
    public string ToHex() => string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}");

    public override string ToString() => ToHex();

    /// <summary>Parses exactly "#RRGGBB" (hex digits in either case).</summary>
    public static bool TryParseHex(string? text, out Rgb color)
    {
        color = default;
        if (text is null || text.Length != 7 || text[0] != '#')
        {
            return false;
        }

        for (var i = 1; i < 7; i++)
        {
            if (!Uri.IsHexDigit(text[i]))
            {
                return false;
            }
        }

        var value = int.Parse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        color = FromPacked(value);
        return true;
    }

    /// <summary>Relative luminance (WCAG 2.x) in 0..1.</summary>
    public double RelativeLuminance
    {
        get
        {
            static double Channel(byte c)
            {
                var s = c / 255.0;
                return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }

            return (0.2126 * Channel(R)) + (0.7152 * Channel(G)) + (0.0722 * Channel(B));
        }
    }

    public static double ContrastRatio(Rgb a, Rgb b)
    {
        var la = a.RelativeLuminance;
        var lb = b.RelativeLuminance;
        var hi = Math.Max(la, lb);
        var lo = Math.Min(la, lb);
        return (hi + 0.05) / (lo + 0.05);
    }

    /// <summary>Picks black or white text, whichever has higher contrast against this colour.</summary>
    public Rgb ContrastingText()
    {
        var black = new Rgb(0x1A, 0x1A, 0x2E);
        var white = new Rgb(0xFF, 0xFF, 0xFF);
        return ContrastRatio(this, black) >= ContrastRatio(this, white) ? black : white;
    }
}
