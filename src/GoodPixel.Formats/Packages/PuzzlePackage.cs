using GoodPixel.Core;

namespace GoodPixel.Formats.Packages;

public sealed record PuzzleMetadata
{
    public required string Name { get; init; }

    public required string Category { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public required DateTimeOffset DatePublished { get; init; }

    /// <summary>True when the file used the YYYY-MM-DD form.</summary>
    public bool DateIsDateOnly { get; init; }

    public required IReadOnlyList<Rgb> Palette { get; init; }
}

/// <summary>A validated, immutable .goodpixel package. <see cref="Bytes"/> are the exact original bytes.</summary>
public sealed class PuzzlePackage
{
    public const string ManifestPath = "manifest.json";
    public const string PuzzlePath = "puzzle.json";
    public const string ImagePath = "images/original.png";
    public const string FileExtension = ".goodpixel";
    public const string MimeType = "application/zip";

    internal PuzzlePackage(Guid puzzleId, string formatVersion, PuzzleMetadata metadata, PuzzleImage image, string sha256, byte[] bytes)
    {
        PuzzleId = puzzleId;
        FormatVersion = formatVersion;
        Metadata = metadata;
        Image = image;
        Sha256 = sha256;
        Bytes = bytes;
    }

    public Guid PuzzleId { get; }

    public string FormatVersion { get; }

    public PuzzleMetadata Metadata { get; }

    public PuzzleImage Image { get; }

    /// <summary>Lowercase hex SHA-256 of the exact package bytes.</summary>
    public string Sha256 { get; }

    public ReadOnlyMemory<byte> Bytes { get; }
}
