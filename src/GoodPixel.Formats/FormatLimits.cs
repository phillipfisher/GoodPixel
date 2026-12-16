namespace GoodPixel.Formats;

/// <summary>
/// Application safety limits (not format limits). Conservative v1 defaults approved at the initial gate;
/// reported by the app when a file is rejected.
/// </summary>
public sealed record FormatLimits
{
    public static FormatLimits Default { get; } = new();

    public int MaxDimension { get; init; } = 4096;

    public long MaxPixels { get; init; } = 4L * 1024 * 1024;

    public long MaxPackageBytes { get; init; } = 32L * 1024 * 1024;

    public long MaxJsonBytes { get; init; } = 1L * 1024 * 1024;

    public long MaxDecodedBytes { get; init; } = 64L * 1024 * 1024;

    /// <summary>Ratio above which an entry is rejected unless it is still within the hard byte budgets.</summary>
    public int SuspiciousCompressionRatio { get; init; } = 200;

    public int MaxZipEntries { get; init; } = 16;

    public int MaxPaletteColors { get; init; } = 4096;

    /// <summary>Backups may contain many packages.</summary>
    public long MaxBackupBytes { get; init; } = 2L * 1024 * 1024 * 1024;

    public int MaxBackupEntries { get; init; } = 60_000;
}
