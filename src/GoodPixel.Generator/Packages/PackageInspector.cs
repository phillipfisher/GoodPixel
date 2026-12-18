using System.Security.Cryptography;
using GoodPixel.Core;
using GoodPixel.Formats;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Png;
using GoodPixel.Imaging;

namespace GoodPixel.Generator.Packages;

public sealed record PaletteEntryInfo(int Number, string Hex, int Count);

/// <summary>Everything known about one package file. Invalid packages carry errors and no metadata.</summary>
public sealed record PackageInfo
{
    public required string Path { get; init; }

    public required bool Valid { get; init; }

    public long FileSizeBytes { get; init; }

    public string? Sha256 { get; init; }

    public string? PuzzleId { get; init; }

    public string? FormatVersion { get; init; }

    public string? Name { get; init; }

    public string? Category { get; init; }

    public IReadOnlyList<string>? Tags { get; init; }

    public string? DatePublished { get; init; }

    public int? Width { get; init; }

    public int? Height { get; init; }

    public int? PlayablePixels { get; init; }

    public int? TransparentPixels { get; init; }

    public int? Colors { get; init; }

    public string? Difficulty { get; init; }

    public IReadOnlyList<PaletteEntryInfo>? Palette { get; init; }

    /// <summary>SHA-256 of width, height and the decoded RGBA solution; equal for identical artwork in different packages.</summary>
    public string? ImageHash { get; init; }

    /// <summary>64-bit difference hash (hex) of the solution composited over white; used for near-duplicate review.</summary>
    public string? PerceptualHash { get; init; }

    public IReadOnlyList<Diagnostic> Warnings { get; init; } = [];

    public IReadOnlyList<Diagnostic> Errors { get; init; } = [];

    /// <summary>The decoded package (not serialised).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public PuzzlePackage? Package { get; init; }
}

/// <summary>Reads and validates packages with the game's own reader and derives inspection data.</summary>
public static class PackageInspector
{
    public static PackageInfo InspectFile(string path, FormatLimits? limits = null, string? displayPath = null)
    {
        limits ??= FormatLimits.Default;
        displayPath ??= path;
        long size;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return Invalid(displayPath, 0, new Diagnostic { Code = "io.not_found", Message = $"'{path}' does not exist.", Path = displayPath });
            }

            if (info.LinkTarget is not null)
            {
                return Invalid(displayPath, 0, new Diagnostic { Code = "content.symlink", Message = "Symbolic links are not allowed for packages.", Path = displayPath, Remediation = "Replace the link with the real file." });
            }

            size = info.Length;
            if (size > limits.MaxPackageBytes)
            {
                return Invalid(displayPath, size, FormatErrorCodes.ToDiagnostic(new FormatValidationException(FormatError.ZipTooLarge, "Puzzle package is too large."), displayPath));
            }

            return Inspect(File.ReadAllBytes(path), displayPath, limits);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Invalid(displayPath, 0, new Diagnostic { Code = "io.read_failed", Message = ex.Message, Path = displayPath });
        }
    }

    public static PackageInfo Inspect(byte[] bytes, string displayPath, FormatLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        limits ??= FormatLimits.Default;
        PuzzlePackage package;
        try
        {
            package = PuzzlePackageReader.Read(bytes, limits);
        }
        catch (FormatValidationException ex)
        {
            return Invalid(displayPath, bytes.LongLength, FormatErrorCodes.ToDiagnostic(ex, displayPath)) with
            {
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            };
        }

        return Describe(package, displayPath);
    }

    public static PackageInfo Describe(PuzzlePackage package, string displayPath)
    {
        ArgumentNullException.ThrowIfNull(package);
        var image = package.Image;
        var meta = package.Metadata;
        var palette = new List<PaletteEntryInfo>(image.Palette.Count);
        for (var i = 0; i < image.Palette.Count; i++)
        {
            palette.Add(new PaletteEntryInfo(i + 1, image.Palette[i].ToHex(), image.TotalForColor(i)));
        }

        var warnings = new List<Diagnostic>();
        AddMetadataWarnings(meta, displayPath, warnings);
        if (image.Width > Imaging.PuzzleBuilder.ReviewedMaxDimension || image.Height > Imaging.PuzzleBuilder.ReviewedMaxDimension)
        {
            warnings.Add(Diagnostic.Warn("compat.size_review", $"{image.Width}x{image.Height} exceeds the reviewed game configuration; test on devices before publishing.", displayPath));
        }

        if (image.Palette.Count > Imaging.PuzzleBuilder.ReviewedMaxColors)
        {
            warnings.Add(Diagnostic.Warn("compat.colors_review", $"{image.Palette.Count} colours exceeds the reviewed game configuration.", displayPath));
        }

        var rgba = PuzzlePackageWriter.ToRgba(image);
        return new PackageInfo
        {
            Path = displayPath,
            Valid = true,
            FileSizeBytes = package.Bytes.Length,
            Sha256 = package.Sha256,
            PuzzleId = package.PuzzleId.ToString("D"),
            FormatVersion = package.FormatVersion,
            Name = meta.Name,
            Category = meta.Category,
            Tags = meta.Tags,
            DatePublished = meta.DateIsDateOnly
                ? meta.DatePublished.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
                : meta.DatePublished.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
            Width = image.Width,
            Height = image.Height,
            PlayablePixels = image.PlayableCount,
            TransparentPixels = (image.Width * image.Height) - image.PlayableCount,
            Colors = image.UsedColorCount,
            Difficulty = Names.Difficulty(image.Difficulty),
            Palette = palette,
            ImageHash = ImageHash(rgba),
            PerceptualHash = PerceptualHash(rgba).ToString("x16", System.Globalization.CultureInfo.InvariantCulture),
            Warnings = warnings,
            Package = package,
        };
    }

    public static string ImageHash(RgbaImage rgba)
    {
        ArgumentNullException.ThrowIfNull(rgba);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> header = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, rgba.Width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header[4..], rgba.Height);
        sha.AppendData(header);
        sha.AppendData(rgba.Pixels);
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    /// <summary>
    /// dHash: composite over white, area-resize to 9×8 greyscale, one bit per horizontally adjacent pair (left brighter).
    /// Hamming distance ≤ <see cref="DuplicateFinder.NearDuplicateDistance"/> is reported as a possible near duplicate.
    /// </summary>
    public static ulong PerceptualHash(RgbaImage rgba)
    {
        ArgumentNullException.ThrowIfNull(rgba);
        var flat = RgbaImage.Create(rgba.Width, rgba.Height);
        var s = rgba.Pixels;
        var d = flat.Pixels;
        for (var i = 0; i < s.Length; i += 4)
        {
            int a = s[i + 3];
            d[i] = (byte)(((s[i] * a) + (255 * (255 - a)) + 127) / 255);
            d[i + 1] = (byte)(((s[i + 1] * a) + (255 * (255 - a)) + 127) / 255);
            d[i + 2] = (byte)(((s[i + 2] * a) + (255 * (255 - a)) + 127) / 255);
            d[i + 3] = 255;
        }

        // Upscale tiny images first so area resampling always averages.
        var small = ImageOps.ResizeArea(flat.Width < 9 || flat.Height < 8 ? ImageOps.ResizeNearest(flat, flat.Width * 9, flat.Height * 8) : flat, 9, 8);
        ulong hash = 0;
        var bit = 0;
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                if (Luma(small, x, y) > Luma(small, x + 1, y))
                {
                    hash |= 1UL << bit;
                }

                bit++;
            }
        }

        return hash;
    }

    private static int Luma(RgbaImage img, int x, int y)
    {
        var o = ((y * img.Width) + x) * 4;
        return (299 * img.Pixels[o]) + (587 * img.Pixels[o + 1]) + (114 * img.Pixels[o + 2]);
    }

    private static void AddMetadataWarnings(PuzzleMetadata meta, string path, List<Diagnostic> warnings)
    {
        try
        {
            MetadataRules.Normalize(meta.Name, meta.Category, meta.Tags);
        }
        catch (GeneratorException ex)
        {
            warnings.Add(Diagnostic.Warn(ex.Code.Replace("metadata.", "metadata_style.", StringComparison.Ordinal), ex.Message + " (accepted by the app; fix in a new package if desired)", path, ex.Field));
        }
    }

    private static PackageInfo Invalid(string path, long size, Diagnostic error) => new()
    {
        Path = path,
        Valid = false,
        FileSizeBytes = size,
        Errors = [error],
    };
}
