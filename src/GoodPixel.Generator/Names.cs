using System.Globalization;
using System.Text;
using GoodPixel.Core;

namespace GoodPixel.Generator;

/// <summary>Stable lowercase names used in CLI options and JSON output.</summary>
public static class Names
{
    public static string Difficulty(Difficulty d) => d.ToString().ToLowerInvariant();

    public static bool TryParseDifficulty(string? text, out Difficulty difficulty)
    {
        difficulty = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var d in Enum.GetValues<Difficulty>())
        {
            if (string.Equals(Difficulty(d), text.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                difficulty = d;
                return true;
            }
        }

        return false;
    }

    public static string Mode(ProcessingMode m) => m switch
    {
        ProcessingMode.PixelArt => "pixel-art",
        ProcessingMode.Photo => "photo",
        _ => "auto",
    };

    public static bool TryParseMode(string? text, out ProcessingMode mode)
    {
        mode = (text ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "auto" => ProcessingMode.Auto,
            "pixel-art" or "pixelart" => ProcessingMode.PixelArt,
            "photo" => ProcessingMode.Photo,
            _ => (ProcessingMode)(-1),
        };
        return (int)mode >= 0;
    }

    public static bool TryParseFit(string? text, out FitMode fit)
    {
        fit = (text ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "crop" => FitMode.Crop,
            "contain" => FitMode.Contain,
            "stretch" => FitMode.Stretch,
            _ => (FitMode)(-1),
        };
        return (int)fit >= 0;
    }

    public static bool TryParseDither(string? text, out DitherMode dither)
    {
        dither = (text ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "none" => DitherMode.None,
            "ordered" => DitherMode.Ordered,
            _ => (DitherMode)(-1),
        };
        return (int)dither >= 0;
    }

    public static bool TryParseCrop(string? text, out SourceRect rect)
    {
        rect = default;
        var parts = (text ?? string.Empty).Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 4)
        {
            return false;
        }

        var v = new int[4];
        for (var i = 0; i < 4; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out v[i]))
            {
                return false;
            }
        }

        rect = new SourceRect(v[0], v[1], v[2], v[3]);
        return v[2] > 0 && v[3] > 0;
    }

    /// <summary>Lowercase ASCII slug: letters/digits separated by single hyphens; diacritics folded.</summary>
    public static string Slug(string text, int maxLength = 60)
    {
        ArgumentNullException.ThrowIfNull(text);
        var normalized = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        var pendingHyphen = false;
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            var c = char.ToLowerInvariant(ch);
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                if (pendingHyphen && sb.Length > 0)
                {
                    sb.Append('-');
                }

                pendingHyphen = false;
                sb.Append(c);
            }
            else
            {
                pendingHyphen = true;
            }
        }

        var slug = sb.ToString();
        if (slug.Length > maxLength)
        {
            slug = slug[..maxLength].TrimEnd('-');
        }

        if (slug.Length == 0)
        {
            slug = "puzzle";
        }

        // Windows reserved device names are invalid file names regardless of extension.
        if (ReservedNames.Contains(slug))
        {
            slug += "-puzzle";
        }

        return slug;
    }

    /// <summary>Canonical package file name: <c>title-slug--uuid.goodpixel</c>.</summary>
    public static string PackageFileName(string name, Guid puzzleId) =>
        $"{Slug(name)}--{puzzleId.ToString("D", CultureInfo.InvariantCulture)}{Formats.Packages.PuzzlePackage.FileExtension}";

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "con", "prn", "aux", "nul",
        "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    };
}
