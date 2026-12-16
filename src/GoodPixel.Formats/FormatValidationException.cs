namespace GoodPixel.Formats;

/// <summary>Stable machine-readable reasons; the app maps these to localized messages.</summary>
public enum FormatError
{
    Unknown,
    NotAZip,
    ZipEntryMissing,
    ZipEntryUnexpected,
    ZipEntryDuplicate,
    ZipUnsafePath,
    ZipEncrypted,
    ZipUnsupportedCompression,
    ZipSymlink,
    ZipTooLarge,
    ZipCompressionRatio,
    ZipCorrupt,
    JsonMalformed,
    JsonDuplicateKey,
    JsonFieldMissing,
    JsonFieldInvalid,
    UnsupportedVersion,
    InvalidPuzzleId,
    InvalidDate,
    InvalidPalette,
    PngMalformed,
    PngUnsupported,
    PngAnimated,
    PngTooLarge,
    PngChecksum,
    PngPartialAlpha,
    PngColorNotInPalette,
    PaletteColorUnused,
    NoPlayablePixels,
    ProgressMismatch,
    HashMismatch,
    BackupInvalid,
}

public sealed class FormatValidationException : Exception
{
    public FormatValidationException()
        : this(FormatError.Unknown, "Invalid file.")
    {
    }

    public FormatValidationException(string message)
        : this(FormatError.Unknown, message)
    {
    }

    public FormatValidationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Error = FormatError.Unknown;
    }

    public FormatValidationException(FormatError error, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Error = error;
    }

    public FormatError Error { get; }
}
