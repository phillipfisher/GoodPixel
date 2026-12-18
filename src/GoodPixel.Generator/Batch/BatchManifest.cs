using System.Globalization;
using System.Text.Json;
using GoodPixel.Core;
using GoodPixel.Formats;
using GoodPixel.Formats.Json;

namespace GoodPixel.Generator.Batch;

/// <summary>One fully parsed batch job. Paths are absolute (resolved against the manifest's directory).</summary>
public sealed record BatchJob
{
    public required int Index { get; init; }

    public required string Source { get; init; }

    public required string Name { get; init; }

    public required string Category { get; init; }

    public required IReadOnlyList<string> Tags { get; init; }

    public required ImageOptions Image { get; init; }

    public DateTimeOffset? DatePublished { get; init; }

    public bool DateIsDateOnly { get; init; }

    public Guid? PuzzleId { get; init; }

    /// <summary>Optional explicit output file name relative to the batch output directory.</summary>
    public string? Output { get; init; }

    public bool StrictDifficulty { get; init; }

    /// <summary>Provenance / rights notes for reviewers. Stored only in the receipt and report, never in the package.</summary>
    public string? Notes { get; init; }
}

public sealed record BatchManifest(string Path, string Version, IReadOnlyList<BatchJob> Jobs);

/// <summary>
/// Parses the versioned batch manifest (<c>version</c> 1.x). Unknown fields, duplicate keys and invalid values fail
/// before anything is written. Relative paths resolve against the manifest directory, never the working directory.
/// </summary>
public static class BatchManifestParser
{
    public const int MaxManifestBytes = 4 * 1024 * 1024;
    public const int MaxJobs = 10000;

    private static readonly HashSet<string> OptionFields = new(StringComparer.Ordinal)
    {
        "category", "tags", "difficulty", "width", "height", "colors", "mode", "fit", "crop", "alphaThreshold",
        "background", "dither", "datePublished", "strictDifficulty", "notes",
    };

    private static readonly HashSet<string> JobOnlyFields = new(StringComparer.Ordinal) { "source", "name", "id", "output" };

    public static BatchManifest Load(string path)
    {
        var full = Path.GetFullPath(path);
        byte[] bytes;
        try
        {
            var info = new FileInfo(full);
            if (!info.Exists)
            {
                throw new GeneratorException(ErrorKind.InvalidOptions, "batch.not_found", $"Batch manifest '{path}' does not exist.", path);
            }

            if (info.Length > MaxManifestBytes)
            {
                throw new GeneratorException(ErrorKind.Validation, "batch.too_large", "Batch manifest is larger than 4 MB.", path);
            }

            bytes = File.ReadAllBytes(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new GeneratorException(ErrorKind.Io, "io.read_failed", ex.Message, path, innerException: ex);
        }

        return Parse(bytes, full);
    }

    public static BatchManifest Parse(byte[] utf8, string manifestPath)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
        JsonDocument doc;
        try
        {
            // Operator-authored file: tolerate the UTF-8 BOM that many Windows editors and PowerShell 5.1 emit.
            ReadOnlyMemory<byte> json = utf8.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? utf8.AsMemory(3) : utf8;
            doc = StrictJson.Parse(json, MaxManifestBytes);
        }
        catch (FormatValidationException ex)
        {
            throw Invalid("batch.malformed_json", "Batch manifest is not valid JSON: " + ex.Message, null);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw Invalid("batch.malformed_json", "Batch manifest must be a JSON object.", null);
            }

            foreach (var p in root.EnumerateObject())
            {
                if (p.Name is not ("version" or "defaults" or "puzzles" or "$schema"))
                {
                    throw Invalid("batch.unknown_field", $"Unknown top-level field '{p.Name}'.", p.Name);
                }
            }

            if (!root.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.String)
            {
                throw Invalid("batch.version_missing", "Batch manifest requires \"version\": \"1.0\".", "version");
            }

            var version = v.GetString()!;
            try
            {
                if (StrictJson.ParseVersion(version).Major != 1)
                {
                    throw Invalid("batch.unsupported_version", $"Batch manifest version {version} is not supported (1.x only).", "version");
                }
            }
            catch (FormatValidationException)
            {
                throw Invalid("batch.unsupported_version", $"Batch manifest version '{version}' is invalid.", "version");
            }

            var defaults = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (root.TryGetProperty("defaults", out var d))
            {
                if (d.ValueKind != JsonValueKind.Object)
                {
                    throw Invalid("batch.invalid_field", "\"defaults\" must be an object.", "defaults");
                }

                foreach (var p in d.EnumerateObject())
                {
                    if (JobOnlyFields.Contains(p.Name))
                    {
                        throw Invalid("batch.invalid_default", $"'{p.Name}' must be set per puzzle, not in defaults.", "defaults." + p.Name);
                    }

                    if (!OptionFields.Contains(p.Name))
                    {
                        throw Invalid("batch.unknown_field", $"Unknown defaults field '{p.Name}'.", "defaults." + p.Name);
                    }

                    defaults[p.Name] = p.Value.Clone();
                }
            }

            if (!root.TryGetProperty("puzzles", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            {
                throw Invalid("batch.no_puzzles", "\"puzzles\" must be a non-empty array.", "puzzles");
            }

            if (list.GetArrayLength() > MaxJobs)
            {
                throw Invalid("batch.too_many_jobs", $"At most {MaxJobs} puzzles per batch.", "puzzles");
            }

            var jobs = new List<BatchJob>();
            var index = 0;
            foreach (var item in list.EnumerateArray())
            {
                jobs.Add(ParseJob(item, index, defaults, baseDir));
                index++;
            }

            CheckUnique(jobs);
            return new BatchManifest(Path.GetFullPath(manifestPath), version, jobs);
        }
    }

    private static BatchJob ParseJob(JsonElement item, int index, Dictionary<string, JsonElement> defaults, string baseDir)
    {
        var prefix = $"puzzles[{index}]";
        if (item.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("batch.invalid_field", $"{prefix} must be an object.", prefix);
        }

        var fields = new Dictionary<string, JsonElement>(defaults, StringComparer.Ordinal);
        // A job that picks its own sizing style drops the other style inherited from defaults (job conflicts still fail).
        if (item.TryGetProperty("difficulty", out _))
        {
            fields.Remove("width");
            fields.Remove("height");
            fields.Remove("colors");
        }
        else if (item.TryGetProperty("width", out _) || item.TryGetProperty("height", out _) || item.TryGetProperty("colors", out _))
        {
            fields.Remove("difficulty");
        }
        foreach (var p in item.EnumerateObject())
        {
            if (!OptionFields.Contains(p.Name) && !JobOnlyFields.Contains(p.Name))
            {
                throw Invalid("batch.unknown_field", $"Unknown field '{p.Name}' in {prefix}.", $"{prefix}.{p.Name}");
            }

            fields[p.Name] = p.Value;
        }


        string Str(string name, bool required)
        {
            if (!fields.TryGetValue(name, out var e))
            {
                return required ? throw Invalid("batch.field_missing", $"{prefix}.{name} is required.", $"{prefix}.{name}") : null!;
            }

            return e.ValueKind == JsonValueKind.String
                ? e.GetString()!
                : throw Invalid("batch.invalid_field", $"{prefix}.{name} must be a string.", $"{prefix}.{name}");
        }

        int? Int(string name)
        {
            if (!fields.TryGetValue(name, out var e))
            {
                return null;
            }

            return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var n)
                ? n
                : throw Invalid("batch.invalid_field", $"{prefix}.{name} must be an integer.", $"{prefix}.{name}");
        }

        try
        {
            var source = Str("source", true);
            var image = new ImageOptions
            {
                Difficulty = fields.ContainsKey("difficulty")
                    ? Names.TryParseDifficulty(Str("difficulty", true), out var diff) ? diff : throw Invalid("batch.invalid_field", $"{prefix}.difficulty must be beginner, easy, medium, hard or expert.", $"{prefix}.difficulty")
                    : null,
                Width = Int("width"),
                Height = Int("height"),
                Colors = Int("colors"),
                Fit = fields.ContainsKey("fit")
                    ? Names.TryParseFit(Str("fit", true), out var fit) ? fit : throw Invalid("batch.invalid_field", $"{prefix}.fit must be crop, contain or stretch.", $"{prefix}.fit")
                    : FitMode.Crop,
                Mode = fields.ContainsKey("mode")
                    ? Names.TryParseMode(Str("mode", true), out var mode) ? mode : throw Invalid("batch.invalid_field", $"{prefix}.mode must be auto, pixel-art or photo.", $"{prefix}.mode")
                    : ProcessingMode.Auto,
                Crop = fields.TryGetValue("crop", out var cropValue) ? ParseCrop(cropValue, prefix) : null,
                AlphaThreshold = Int("alphaThreshold") ?? 128,
                Background = fields.ContainsKey("background")
                    ? Rgb.TryParseHex(Str("background", true), out var bg) ? bg : throw Invalid("batch.invalid_field", $"{prefix}.background must be #RRGGBB.", $"{prefix}.background")
                    : null,
                Dither = fields.ContainsKey("dither")
                    ? Names.TryParseDither(Str("dither", true), out var dither) ? dither : throw Invalid("batch.invalid_field", $"{prefix}.dither must be none or ordered.", $"{prefix}.dither")
                    : DitherMode.None,
            };
            PuzzleBuilder_Validate(image, prefix);

            var tags = new List<string>();
            if (fields.TryGetValue("tags", out var t))
            {
                if (t.ValueKind != JsonValueKind.Array)
                {
                    throw Invalid("batch.invalid_field", $"{prefix}.tags must be an array of strings.", $"{prefix}.tags");
                }

                foreach (var tag in t.EnumerateArray())
                {
                    tags.Add(tag.ValueKind == JsonValueKind.String ? tag.GetString()! : throw Invalid("batch.invalid_field", $"{prefix}.tags must contain strings.", $"{prefix}.tags"));
                }
            }

            var meta = MetadataRules.Normalize(Str("name", true), Str("category", true), tags);
            DateTimeOffset? date = null;
            var dateOnly = false;
            if (fields.ContainsKey("datePublished"))
            {
                (var dt, dateOnly) = PuzzleGenerator.ParseDate(Str("datePublished", true));
                date = dt;
            }

            Guid? id = fields.ContainsKey("id") ? PuzzleGenerator.ParseId(Str("id", true)) : null;
            var output = fields.ContainsKey("output") ? Str("output", true) : null;
            if (output is not null)
            {
                ValidateRelativeOutput(output, prefix);
            }

            var strict = false;
            if (fields.TryGetValue("strictDifficulty", out var s))
            {
                strict = s.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => throw Invalid("batch.invalid_field", $"{prefix}.strictDifficulty must be true or false.", $"{prefix}.strictDifficulty"),
                };
            }

            return new BatchJob
            {
                Index = index,
                Source = Path.GetFullPath(Path.Combine(baseDir, source)),
                Name = meta.Name,
                Category = meta.Category,
                Tags = meta.Tags,
                Image = image,
                DatePublished = date,
                DateIsDateOnly = dateOnly,
                PuzzleId = id,
                Output = output,
                StrictDifficulty = strict,
                Notes = fields.ContainsKey("notes") ? Str("notes", true) : null,
            };
        }
        catch (GeneratorException ex) when (ex.Kind == ErrorKind.InvalidOptions && !ex.Code.StartsWith("batch.", StringComparison.Ordinal))
        {
            throw new GeneratorException(ErrorKind.InvalidOptions, ex.Code, $"{prefix}: {ex.Message}", field: $"{prefix}.{ex.Field}", remediation: ex.Remediation, innerException: ex);
        }
    }

    private static void PuzzleBuilder_Validate(ImageOptions image, string prefix)
    {
        Imaging.PuzzleBuilder.ResolveTarget(image);
        if (image.AlphaThreshold is < 1 or > 255)
        {
            throw Invalid("batch.invalid_field", $"{prefix}.alphaThreshold must be 1-255.", $"{prefix}.alphaThreshold");
        }
    }

    private static SourceRect ParseCrop(JsonElement e, string prefix)
    {
        if (e.ValueKind == JsonValueKind.String && Names.TryParseCrop(e.GetString(), out var r))
        {
            return r;
        }

        if (e.ValueKind == JsonValueKind.Array && e.GetArrayLength() == 4)
        {
            var v = e.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out var n) && n >= 0 ? n : -1).ToArray();
            if (v.All(n => n >= 0) && v[2] > 0 && v[3] > 0)
            {
                return new SourceRect(v[0], v[1], v[2], v[3]);
            }
        }

        throw Invalid("batch.invalid_field", $"{prefix}.crop must be \"X,Y,W,H\" or [X,Y,W,H] with non-negative integers.", $"{prefix}.crop");
    }

    internal static void ValidateRelativeOutput(string output, string field)
    {
        var bad = output.Length == 0 || output.Length > 200 || Path.IsPathRooted(output) || output.Contains(':', StringComparison.Ordinal)
            || output.Split('/', '\\').Any(seg => seg is "" or "." or ".." || seg.EndsWith('.') || seg.EndsWith(' ') || seg.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || seg.IndexOfAny(['<', '>', '"', '|', '?', '*']) >= 0)
            || !output.EndsWith(Formats.Packages.PuzzlePackage.FileExtension, StringComparison.OrdinalIgnoreCase);
        if (bad)
        {
            throw Invalid("batch.unsafe_output", $"{field}.output must be a relative .goodpixel path inside the output directory without '..', drive letters or reserved characters.", $"{field}.output");
        }
    }

    private static void CheckUnique(List<BatchJob> jobs)
    {
        var ids = new HashSet<Guid>();
        var outputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var j in jobs)
        {
            if (j.PuzzleId is { } id && !ids.Add(id))
            {
                throw Invalid("batch.duplicate_id", $"puzzles[{j.Index}] reuses puzzle ID {id}.", $"puzzles[{j.Index}].id");
            }

            if (j.Output is { } o && !outputs.Add(o.Replace('\\', '/')))
            {
                throw Invalid("batch.duplicate_output", $"puzzles[{j.Index}] reuses output '{o}' (outputs are compared case-insensitively for cross-platform safety).", $"puzzles[{j.Index}].output");
            }
        }
    }

    private static GeneratorException Invalid(string code, string message, string? field) =>
        new(ErrorKind.InvalidOptions, code, message, field: field);

    internal static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
