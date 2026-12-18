using System.Globalization;
using GoodPixel.Formats;
using GoodPixel.Formats.Json;
using GoodPixel.Formats.Packages;
using GoodPixel.Formats.Png;
using GoodPixel.Generator.Imaging;
using GoodPixel.Generator.IO;
using GoodPixel.Generator.Packages;
using GoodPixel.Generator.Preview;

namespace GoodPixel.Generator;

public interface IPuzzleGenerator
{
    Task<GenerateResult> GenerateAsync(GenerateRequest request, CancellationToken ct = default);
}

/// <summary>
/// Source image → validated immutable .goodpixel package. Offline; never uploads or embeds the source.
/// The produced bytes are re-read with the game's own reader before the atomic, no-overwrite write.
/// </summary>
public sealed class PuzzleGenerator : IPuzzleGenerator
{
    private readonly SourceLimits _sourceLimits;
    private readonly FormatLimits _formatLimits;
    private readonly TimeProvider _time;

    public PuzzleGenerator(SourceLimits? sourceLimits = null, FormatLimits? formatLimits = null, TimeProvider? time = null)
    {
        _sourceLimits = sourceLimits ?? SourceLimits.Default;
        _formatLimits = formatLimits ?? FormatLimits.Default;
        _time = time ?? TimeProvider.System;
    }

    public async Task<GenerateResult> GenerateAsync(GenerateRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        var warnings = new List<Diagnostic>();

        // Validate everything cheap before touching pixels.
        var meta = MetadataRules.Normalize(request.Name, request.Category, request.Tags);
        PuzzleBuilder.ResolveTarget(request.Image);
        if (request.OutputPath is null && request.OutputDirectory is null && !request.DryRun)
        {
            throw GeneratorException.Options("options.output_missing", "Specify --output (file) or --output-dir.", "output");
        }

        if (request.OutputPath is not null && !request.OutputPath.EndsWith(PuzzlePackage.FileExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw GeneratorException.Options("options.output_extension", $"--output must end with {PuzzlePackage.FileExtension}.", "output");
        }

        var id = request.PuzzleId ?? Guid.NewGuid();
        if (id == Guid.Empty)
        {
            throw GeneratorException.Options("options.invalid_id", "The nil UUID cannot be used as a puzzle ID.", "id");
        }

        var (date, dateOnly) = request.DatePublished is { } d
            ? (d.ToUniversalTime(), request.DateIsDateOnly)
            : (new DateTimeOffset(_time.GetUtcNow().UtcDateTime.Date, TimeSpan.Zero), false);

        var source = SourceImageLoader.LoadFile(request.SourcePath, _sourceLimits);
        if (source.Orientation is >= 2 and <= 8)
        {
            warnings.Add(Diagnostic.Warn("source.orientation_applied", $"EXIF orientation {source.Orientation} was applied; source metadata is not copied."));
        }

        var built = await Task.Run(() => PuzzleBuilder.Build(source.Pixels, request.Image, ct), ct).ConfigureAwait(false);
        warnings.AddRange(built.Warnings);
        var hints = PuzzleHintAnalyzer.Analyze(built.Image, warnings);

        if (request.StrictDifficulty && request.Image.Difficulty is { } wanted && built.Image.Difficulty != wanted)
        {
            throw new GeneratorException(
                ErrorKind.Validation,
                "difficulty.strict_mismatch",
                $"--strict-difficulty: requested {Names.Difficulty(wanted)} but produced {Names.Difficulty(built.Image.Difficulty)}.",
                field: "difficulty",
                remediation: "Use artwork with more colours/opaque cells, a different preset, or drop --strict-difficulty.");
        }

        var metadata = new PuzzleMetadata
        {
            Name = meta.Name,
            Category = meta.Category,
            Tags = meta.Tags,
            DatePublished = date,
            DateIsDateOnly = dateOnly,
            Palette = built.Image.Palette,
        };

        byte[] bytes;
        PuzzlePackage package;
        try
        {
            bytes = PuzzlePackageWriter.Write(id, metadata, built.Image, _formatLimits);
            package = PuzzlePackageReader.Read(bytes, _formatLimits);
        }
        catch (FormatValidationException ex)
        {
            throw new GeneratorException(ErrorKind.Validation, FormatErrorCodes.Code(ex.Error), "Generated package failed game validation: " + ex.Message, field: FormatErrorCodes.Field(ex.Error), innerException: ex);
        }

        VerifyRoundTrip(built.Image, package);

        foreach (var dir in request.CheckAgainst)
        {
            CheckIdAgainst(dir, package);
        }

        string? output = null;
        var status = "dry-run";
        if (request.OutputPath is not null || request.OutputDirectory is not null)
        {
            output = request.OutputPath ?? Path.Combine(request.OutputDirectory!, Names.PackageFileName(meta.Name, id));
        }

        if (!request.DryRun && output is not null)
        {
            var outcome = await AtomicFile.WriteNewAsync(output, bytes, ct).ConfigureAwait(false);
            status = outcome == WriteOutcome.Created ? "created" : "unchanged";
        }

        var previews = new List<PreviewFile>();
        if (request.PreviewDirectory is not null && !request.DryRun)
        {
            previews.AddRange(await WritePreviewsAsync(package, request.PreviewDirectory, Path.GetFileNameWithoutExtension(output ?? Names.PackageFileName(meta.Name, id)), warnings, ct).ConfigureAwait(false));
        }

        return new GenerateResult
        {
            PuzzleId = id.ToString("D", CultureInfo.InvariantCulture),
            Name = meta.Name,
            Category = meta.Category,
            Tags = meta.Tags,
            DatePublished = FormatDate(date, dateOnly),
            Status = status,
            Output = output is null ? null : PackageValidator.Normalize(output),
            RequestedDifficulty = request.Image.Difficulty is { } r ? Names.Difficulty(r) : null,
            ActualDifficulty = Names.Difficulty(package.Image.Difficulty),
            Mode = Names.Mode(built.Mode),
            Width = package.Image.Width,
            Height = package.Image.Height,
            PlayablePixels = package.Image.PlayableCount,
            TransparentPixels = (package.Image.Width * package.Image.Height) - package.Image.PlayableCount,
            RequestedColors = built.RequestedColors,
            Colors = package.Image.UsedColorCount,
            Sha256 = package.Sha256,
            FileSizeBytes = bytes.LongLength,
            Hints = hints,
            Previews = previews,
            Warnings = warnings,
        };
    }

    /// <summary>Writes solution, uncolored, numbered and legend previews next to each other (never inside the package).</summary>
    public static async Task<IReadOnlyList<PreviewFile>> WritePreviewsAsync(PuzzlePackage package, string directory, string baseName, List<Diagnostic>? warnings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(package);
        var image = package.Image;
        var edge = Math.Max(image.Width, image.Height);
        var scale = Math.Clamp(512 / edge, 1, 16);
        var numberedScale = Math.Max(PreviewRenderer.MinNumberedTile(image.Palette.Count), Math.Clamp(1024 / edge, 1, 32));
        var list = new List<PreviewFile>();
        foreach (var (variant, s) in new[] { (PreviewVariant.Solution, scale), (PreviewVariant.Uncolored, scale), (PreviewVariant.Numbered, numberedScale), (PreviewVariant.Legend, 1) })
        {
            ct.ThrowIfCancellationRequested();
            RgbaImage rendered;
            try
            {
                rendered = PreviewRenderer.Render(image, variant, s, warnings);
            }
            catch (GeneratorException ex) when (ex.Code == "preview.too_large")
            {
                warnings?.Add(Diagnostic.Warn("preview.skipped", $"{variant} preview skipped: {ex.Message}"));
                continue;
            }

            var name = $"{baseName}.{variant.ToString().ToLowerInvariant()}.png";
            var path = Path.Combine(directory, name);
            var png = PngEncoder.Encode(rendered);
            await WriteReplaceableAsync(path, png, ct).ConfigureAwait(false);
            list.Add(new PreviewFile(variant.ToString().ToLowerInvariant(), PackageValidator.Normalize(path), rendered.Width, rendered.Height));
        }

        return list;
    }

    /// <summary>Previews are derived review artefacts, so they may be replaced (atomically) unlike packages.</summary>
    /// <summary>Writes a review artefact (preview, CSV, receipt) atomically, replacing any previous version. Never used for packages.</summary>
    public static async Task WriteReplaceableAsync(string path, byte[] bytes, CancellationToken ct)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
            File.Move(temp, full, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new GeneratorException(ErrorKind.Io, "io.write_failed", $"Cannot write '{full}': {ex.Message}", full, innerException: ex);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    public static string FormatDate(DateTimeOffset date, bool dateOnly) => dateOnly
        ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        : date.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>Parses YYYY-MM-DD or an ISO 8601 UTC instant (trailing Z) exactly like the game reader.</summary>
    public static (DateTimeOffset Date, bool DateOnly) ParseDate(string text)
    {
        try
        {
            var value = StrictJson.ParseUtcDate(text, out var dateOnly);
            return (value, dateOnly);
        }
        catch (FormatValidationException)
        {
            throw GeneratorException.Options("options.invalid_date", $"'{text}' is not YYYY-MM-DD or an ISO 8601 UTC instant ending in Z.", "datePublished");
        }
    }

    public static Guid ParseId(string text)
    {
        try
        {
            return StrictJson.ParseUuid(text);
        }
        catch (FormatValidationException)
        {
            throw GeneratorException.Options("options.invalid_id", $"'{text}' is not a canonical hyphenated UUID.", "id");
        }
    }

    private static void VerifyRoundTrip(GoodPixel.Core.PuzzleImage expected, PuzzlePackage package)
    {
        var actual = package.Image;
        if (actual.Width != expected.Width || actual.Height != expected.Height || !actual.Palette.SequenceEqual(expected.Palette) || !actual.Target.SequenceEqual(expected.Target))
        {
            throw new GeneratorException(ErrorKind.Unexpected, "generate.roundtrip_mismatch", "Package did not round-trip to the exact generated cells and palette.");
        }
    }

    private void CheckIdAgainst(string dir, PuzzlePackage package)
    {
        var id = package.PuzzleId.ToString("D", CultureInfo.InvariantCulture);
        foreach (var (full, display) in PackageValidator.Enumerate(dir, recursive: true))
        {
            var info = PackageInspector.InspectFile(full, _formatLimits, display);
            if (info.Valid && info.PuzzleId == id && info.Sha256 != package.Sha256)
            {
                throw new GeneratorException(ErrorKind.Conflict, "collection.uuid_conflict", $"Puzzle ID {id} is already used by {full}.", full, "id", "Use a new UUID.");
            }
        }
    }
}
