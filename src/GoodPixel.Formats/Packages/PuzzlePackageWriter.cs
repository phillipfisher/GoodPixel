using System.Text.Json;
using GoodPixel.Core;
using GoodPixel.Formats.Json;
using GoodPixel.Formats.Png;
using GoodPixel.Formats.Zip;

namespace GoodPixel.Formats.Packages;

/// <summary>Writes a new v1 package. Output is deterministic and is validated by re-reading before returning.</summary>
public static class PuzzlePackageWriter
{
    public static byte[] Write(Guid puzzleId, PuzzleMetadata metadata, PuzzleImage image, FormatLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(image);
        if (puzzleId == Guid.Empty)
        {
            throw new ArgumentException("Puzzle ID required.", nameof(puzzleId));
        }

        using var ms = new MemoryStream();
        using (var zip = new DeterministicZipWriter(ms))
        {
            zip.Add(PuzzlePackage.ManifestPath, WriteManifest(puzzleId));
            zip.Add(PuzzlePackage.PuzzlePath, WritePuzzleJson(metadata));
            zip.Add(PuzzlePackage.ImagePath, PngEncoder.Encode(ToRgba(image)));
        }

        var bytes = ms.ToArray();
        PuzzlePackageReader.Read(bytes, limits);
        return bytes;
    }

    public static RgbaImage ToRgba(PuzzleImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var rgba = RgbaImage.Create(image.Width, image.Height);
        for (var i = 0; i < image.Target.Length; i++)
        {
            var t = image.TargetAt(i);
            if (t == PuzzleImage.Transparent)
            {
                continue;
            }

            var c = image.Palette[t];
            rgba.Pixels[i * 4] = c.R;
            rgba.Pixels[(i * 4) + 1] = c.G;
            rgba.Pixels[(i * 4) + 2] = c.B;
            rgba.Pixels[(i * 4) + 3] = 255;
        }

        return rgba;
    }

    private static byte[] WriteManifest(Guid id)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("formatVersion", "1.0");
            w.WriteString("puzzleId", StrictJson.FormatUuid(id));
            w.WriteEndObject();
        }

        return ms.ToArray();
    }

    private static byte[] WritePuzzleJson(PuzzleMetadata m)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("name", m.Name);
            w.WriteString("category", m.Category);
            w.WriteStartArray("tags");
            foreach (var t in m.Tags)
            {
                w.WriteStringValue(t);
            }

            w.WriteEndArray();
            w.WriteString("datePublished", m.DateIsDateOnly
                ? m.DatePublished.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
                : StrictJson.FormatUtcInstant(m.DatePublished));
            w.WriteStartArray("palette");
            foreach (var c in m.Palette)
            {
                w.WriteStringValue(c.ToHex());
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return ms.ToArray();
    }
}
