using System.Text;
using GoodPixel.Formats;

namespace GoodPixel.Generator;

/// <summary>Maps the game reader's <see cref="FormatError"/> values to stable generator codes and remediation text.</summary>
public static class FormatErrorCodes
{
    /// <summary>"package." + snake_case of the reader's reason, e.g. <c>package.png_partial_alpha</c>.</summary>
    public static string Code(FormatError error) => "package." + Snake(error.ToString());

    public static Diagnostic ToDiagnostic(FormatValidationException ex, string? path) => new()
    {
        Code = Code(ex.Error),
        Message = ex.Message,
        Path = path,
        Field = Field(ex.Error),
        Remediation = Remediation(ex.Error),
    };

    public static string? Field(FormatError error) => error switch
    {
        FormatError.InvalidPuzzleId or FormatError.UnsupportedVersion => "manifest.json",
        FormatError.InvalidDate or FormatError.InvalidPalette or FormatError.JsonFieldMissing or FormatError.JsonFieldInvalid
            or FormatError.JsonDuplicateKey or FormatError.JsonMalformed or FormatError.PaletteColorUnused => "puzzle.json",
        FormatError.PngMalformed or FormatError.PngUnsupported or FormatError.PngAnimated or FormatError.PngTooLarge
            or FormatError.PngChecksum or FormatError.PngPartialAlpha or FormatError.PngColorNotInPalette
            or FormatError.NoPlayablePixels => "images/original.png",
        _ => null,
    };

    public static string Remediation(FormatError error) => error switch
    {
        FormatError.NotAZip or FormatError.ZipCorrupt => "The file is not an intact ZIP archive. Regenerate it with 'goodpixel generate'.",
        FormatError.ZipEntryMissing or FormatError.ZipEntryUnexpected or FormatError.ZipEntryDuplicate =>
            "A package must contain exactly manifest.json, puzzle.json and images/original.png. Regenerate it.",
        FormatError.ZipUnsafePath or FormatError.ZipSymlink or FormatError.ZipEncrypted or FormatError.ZipUnsupportedCompression =>
            "The archive uses unsafe or unsupported ZIP features. Regenerate it; never hand-edit packages.",
        FormatError.ZipTooLarge or FormatError.ZipCompressionRatio or FormatError.PngTooLarge =>
            "The package exceeds the app's safety limits. Generate a smaller puzzle.",
        FormatError.UnsupportedVersion => "Only format version 1.x is supported by the app.",
        FormatError.InvalidPuzzleId => "puzzleId must be a canonical hyphenated UUID.",
        FormatError.InvalidDate => "datePublished must be YYYY-MM-DD or an ISO 8601 UTC instant.",
        FormatError.InvalidPalette => "palette must be unique #RRGGBB strings.",
        FormatError.PngPartialAlpha => "Every pixel must be fully opaque or fully transparent. Regenerate with --alpha-threshold or --background.",
        FormatError.PngColorNotInPalette or FormatError.PaletteColorUnused =>
            "The palette must list exactly the opaque colours used by the image. Regenerate the package.",
        FormatError.NoPlayablePixels => "The image has no opaque pixels. Use different artwork or --background.",
        FormatError.PngAnimated => "Animated PNGs are not allowed.",
        _ => "Regenerate the package with 'goodpixel generate'. Published packages are immutable; corrections need a new UUID.",
    };

    internal static string Snake(string pascal)
    {
        var sb = new StringBuilder(pascal.Length + 8);
        for (var i = 0; i < pascal.Length; i++)
        {
            var c = pascal[i];
            if (char.IsUpper(c) && i > 0)
            {
                sb.Append('_');
            }

            sb.Append(char.ToLowerInvariant(c));
        }

        return sb.ToString();
    }
}
