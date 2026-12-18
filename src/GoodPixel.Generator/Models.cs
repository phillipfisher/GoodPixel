using GoodPixel.Core;

namespace GoodPixel.Generator;

/// <summary>How the source is fitted into the target grid.</summary>
public enum FitMode
{
    /// <summary>Centre-crop to the target aspect ratio (default).</summary>
    Crop,

    /// <summary>Scale to fit inside the target and pad with transparent pixels.</summary>
    Contain,

    /// <summary>Scale each axis independently. Only when explicitly requested.</summary>
    Stretch,
}

/// <summary>Resampling and colour strategy.</summary>
public enum ProcessingMode
{
    /// <summary>Deterministic heuristic; see <see cref="PuzzleBuilder.ResolveMode"/>.</summary>
    Auto,

    /// <summary>Nearest-neighbour; detects integer-upscaled pixel grids; preserves exact pixels when they already fit.</summary>
    PixelArt,

    /// <summary>Exact area-average downsampling then deterministic colour reduction.</summary>
    Photo,
}

public enum DitherMode
{
    None,

    /// <summary>4×4 Bayer ordered dithering; only when explicitly requested.</summary>
    Ordered,
}

/// <summary>An integer rectangle in source pixel coordinates (after EXIF orientation is applied).</summary>
public readonly record struct SourceRect(int X, int Y, int Width, int Height);

/// <summary>Image-processing options independent of file system and metadata.</summary>
public sealed record ImageOptions
{
    /// <summary>Requested preset; mutually exclusive with <see cref="Width"/>/<see cref="Height"/>/<see cref="Colors"/>.</summary>
    public Difficulty? Difficulty { get; init; }

    public int? Width { get; init; }

    public int? Height { get; init; }

    /// <summary>Maximum number of distinct palette colours.</summary>
    public int? Colors { get; init; }

    public FitMode Fit { get; init; } = FitMode.Crop;

    public SourceRect? Crop { get; init; }

    public ProcessingMode Mode { get; init; } = ProcessingMode.Auto;

    /// <summary>Alpha at or above this becomes opaque; below becomes transparent. Ignored when <see cref="Background"/> is set.</summary>
    public int AlphaThreshold { get; init; } = 128;

    /// <summary>When set, every pixel is composited over this colour and the puzzle is fully opaque.</summary>
    public Rgb? Background { get; init; }

    public DitherMode Dither { get; init; } = DitherMode.None;
}

/// <summary>A complete request to create one .goodpixel package.</summary>
public sealed record GenerateRequest
{
    public required string SourcePath { get; init; }

    public required string Name { get; init; }

    public required string Category { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public ImageOptions Image { get; init; } = new();

    /// <summary>Explicit publication date/instant; null uses today's UTC date (date-only form).</summary>
    public DateTimeOffset? DatePublished { get; init; }

    public bool DateIsDateOnly { get; init; }

    /// <summary>Explicit puzzle UUID; null generates a new random UUID.</summary>
    public Guid? PuzzleId { get; init; }

    /// <summary>Exact output file. Either this or <see cref="OutputDirectory"/> is required.</summary>
    public string? OutputPath { get; init; }

    /// <summary>Directory that receives a safe generated file name (<c>title-slug--uuid.goodpixel</c>).</summary>
    public string? OutputDirectory { get; init; }

    public bool DryRun { get; init; }

    /// <summary>Fail (without writing) when the computed difficulty differs from the requested preset.</summary>
    public bool StrictDifficulty { get; init; }

    /// <summary>Optional directory for review previews (never inside the package).</summary>
    public string? PreviewDirectory { get; init; }

    /// <summary>Directories whose packages must not share this puzzle's UUID.</summary>
    public IReadOnlyList<string> CheckAgainst { get; init; } = [];
}

public sealed record PreviewFile(string Variant, string Path, int Width, int Height);

/// <summary>Informational review hints. Thresholds produce warnings only; they never block generation.</summary>
public sealed record PuzzleHints
{
    public double IsolatedCellShare { get; init; }

    public double DominantColorShare { get; init; }

    public double TransparentShare { get; init; }

    /// <summary>Bounding box of playable pixels as a share of the full grid area.</summary>
    public double EffectiveAreaShare { get; init; }

    /// <summary>1-based palette number pairs whose colours are hard to tell apart.</summary>
    public IReadOnlyList<int[]> NearIdenticalColors { get; init; } = [];
}

public sealed record GenerateResult
{
    public required string PuzzleId { get; init; }

    public required string Name { get; init; }

    public required string Category { get; init; }

    public required IReadOnlyList<string> Tags { get; init; }

    public required string DatePublished { get; init; }

    /// <summary>"created", "unchanged" (identical file already present) or "dry-run".</summary>
    public required string Status { get; init; }

    public string? Output { get; init; }

    public string? RequestedDifficulty { get; init; }

    public required string ActualDifficulty { get; init; }

    public required string Mode { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public required int PlayablePixels { get; init; }

    public required int TransparentPixels { get; init; }

    public required int RequestedColors { get; init; }

    public required int Colors { get; init; }

    public required string Sha256 { get; init; }

    public required long FileSizeBytes { get; init; }

    public required PuzzleHints Hints { get; init; }

    public IReadOnlyList<PreviewFile> Previews { get; init; } = [];

    public IReadOnlyList<Diagnostic> Warnings { get; init; } = [];
}
