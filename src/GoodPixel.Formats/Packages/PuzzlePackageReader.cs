using System.Security.Cryptography;
using System.Text.Json;
using GoodPixel.Core;
using GoodPixel.Formats.Json;
using GoodPixel.Formats.Png;
using GoodPixel.Formats.Zip;

namespace GoodPixel.Formats.Packages;

/// <summary>Reference validator for Good Pixel puzzle packages (format v1).</summary>
public static class PuzzlePackageReader
{
    public const int SupportedMajor = 1;

    public static PuzzlePackage Read(byte[] bytes, FormatLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        limits ??= FormatLimits.Default;
        if (bytes.LongLength > limits.MaxPackageBytes)
        {
            throw new FormatValidationException(FormatError.ZipTooLarge, "Puzzle package is too large.");
        }

        using var stream = new MemoryStream(bytes, writable: false);
        var zip = SafeZipReader.Open(stream, limits.MaxZipEntries);
        string[] required = [PuzzlePackage.ManifestPath, PuzzlePackage.PuzzlePath, PuzzlePackage.ImagePath];
        foreach (var entry in zip.Entries)
        {
            if (!required.Contains(entry.Name, StringComparer.Ordinal))
            {
                throw new FormatValidationException(FormatError.ZipEntryUnexpected, $"Unexpected entry '{entry.Name}'.");
            }
        }

        ZipEntryInfo Find(string name) =>
            zip.Entries.FirstOrDefault(e => e.Name == name)
            ?? throw new FormatValidationException(FormatError.ZipEntryMissing, $"Missing required entry '{name}'.");

        var manifestBytes = zip.ReadEntry(Find(PuzzlePackage.ManifestPath), limits.MaxJsonBytes);
        var puzzleBytes = zip.ReadEntry(Find(PuzzlePackage.PuzzlePath), limits.MaxJsonBytes);
        var pngBytes = zip.ReadEntry(Find(PuzzlePackage.ImagePath), limits.MaxPackageBytes, limits.SuspiciousCompressionRatio);

        var (id, version) = ParseManifest(manifestBytes, limits);
        var metadata = ParsePuzzleJson(puzzleBytes, limits);
        var image = BuildImage(PngDecoder.Decode(pngBytes, limits), metadata.Palette);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return new PuzzlePackage(id, version, metadata, image, hash, bytes);
    }

    public static (Guid Id, string Version) ParseManifest(byte[] json, FormatLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        using var doc = StrictJson.Parse(json, limits.MaxJsonBytes);
        var root = doc.RootElement;
        var version = root.RequiredString("formatVersion");
        var (major, _) = StrictJson.ParseVersion(version);
        if (major != SupportedMajor)
        {
            throw new FormatValidationException(FormatError.UnsupportedVersion, $"Unsupported puzzle format version {version}.");
        }

        return (StrictJson.ParseUuid(root.RequiredString("puzzleId")), version);
    }

    public static PuzzleMetadata ParsePuzzleJson(byte[] json, FormatLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        using var doc = StrictJson.Parse(json, limits.MaxJsonBytes);
        var root = doc.RootElement;
        var name = root.RequiredString("name").Trim();
        var category = root.RequiredString("category").Trim();
        if (name.Length == 0)
        {
            throw new FormatValidationException(FormatError.JsonFieldInvalid, "Puzzle name must not be empty.");
        }

        if (category.Length == 0)
        {
            throw new FormatValidationException(FormatError.JsonFieldInvalid, "Puzzle category must not be empty.");
        }

        var tags = new List<string>();
        foreach (var tag in root.Required("tags", JsonValueKind.Array).EnumerateArray())
        {
            if (tag.ValueKind != JsonValueKind.String)
            {
                throw new FormatValidationException(FormatError.JsonFieldInvalid, "Tags must be strings.");
            }

            tags.Add(tag.GetString()!);
        }

        var date = StrictJson.ParseUtcDate(root.RequiredString("datePublished"), out var dateOnly);
        var palette = new List<Rgb>();
        var seen = new HashSet<Rgb>();
        foreach (var entry in root.Required("palette", JsonValueKind.Array).EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String || !Rgb.TryParseHex(entry.GetString(), out var color))
            {
                throw new FormatValidationException(FormatError.InvalidPalette, "Palette entries must be #RRGGBB strings.");
            }

            if (!seen.Add(color))
            {
                throw new FormatValidationException(FormatError.InvalidPalette, $"Duplicate palette colour {color}.");
            }

            palette.Add(color);
        }

        if (palette.Count == 0 || palette.Count > limits.MaxPaletteColors)
        {
            throw new FormatValidationException(FormatError.InvalidPalette, "Palette size is not supported.");
        }

        return new PuzzleMetadata
        {
            Name = name,
            Category = category,
            Tags = tags,
            DatePublished = date,
            DateIsDateOnly = dateOnly,
            Palette = palette,
        };
    }

    /// <summary>Maps decoded RGBA to palette indices, enforcing binary alpha, palette membership and full palette use.</summary>
    public static PuzzleImage BuildImage(RgbaImage rgba, IReadOnlyList<Rgb> palette)
    {
        ArgumentNullException.ThrowIfNull(rgba);
        ArgumentNullException.ThrowIfNull(palette);
        var lookup = new Dictionary<int, int>(palette.Count);
        for (var i = 0; i < palette.Count; i++)
        {
            lookup[palette[i].Packed] = i;
        }

        var px = rgba.Pixels;
        var target = new int[rgba.Width * rgba.Height];
        var used = new bool[palette.Count];
        for (var i = 0; i < target.Length; i++)
        {
            var a = px[(i * 4) + 3];
            if (a == 0)
            {
                target[i] = PuzzleImage.Transparent;
                continue;
            }

            if (a != 255)
            {
                throw new FormatValidationException(FormatError.PngPartialAlpha, "Image contains partially transparent pixels.");
            }

            var packed = (px[i * 4] << 16) | (px[(i * 4) + 1] << 8) | px[(i * 4) + 2];
            if (!lookup.TryGetValue(packed, out var index))
            {
                throw new FormatValidationException(FormatError.PngColorNotInPalette, $"Image colour {Rgb.FromPacked(packed)} is not in the palette.");
            }

            target[i] = index;
            used[index] = true;
        }

        var unused = Array.IndexOf(used, false);
        if (unused >= 0)
        {
            throw new FormatValidationException(FormatError.PaletteColorUnused, $"Palette colour {palette[unused]} is not used.");
        }

        if (target.All(t => t == PuzzleImage.Transparent))
        {
            throw new FormatValidationException(FormatError.NoPlayablePixels, "Puzzle has no playable pixels.");
        }

        return new PuzzleImage(rgba.Width, rgba.Height, palette, target);
    }
}
