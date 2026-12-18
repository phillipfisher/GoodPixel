using GoodPixel.Formats;

namespace GoodPixel.Content.Sync;

/// <summary>
/// Location of the official puzzle content repository on GitHub and the safety limits used when reading it. Content
/// is read anonymously from the public GitHub REST API and <c>raw.githubusercontent.com</c>; no account or token exists.
/// </summary>
public sealed record ContentRepositoryConfig
{
    /// <summary>Repository owner (user or organisation).</summary>
    public required string Owner { get; init; }

    /// <summary>Repository name.</summary>
    public required string Repository { get; init; }

    /// <summary>Branch whose head is published content.</summary>
    public string Branch { get; init; } = "main";

    /// <summary>GitHub REST API base.</summary>
    public Uri ApiBase { get; init; } = new("https://api.github.com/");

    /// <summary>Raw file host base.</summary>
    public Uri RawBase { get; init; } = new("https://raw.githubusercontent.com/");

    /// <summary>Per-request timeout.</summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Maximum size of the recursive tree listing.</summary>
    public long MaxTreeBytes { get; init; } = 8L * 1024 * 1024;

    /// <summary>Package and JSON limits; <see cref="FormatLimits.MaxPackageBytes"/> bounds each downloaded package.</summary>
    public FormatLimits Limits { get; init; } = FormatLimits.Default;

    /// <summary>False disables all network access (<see cref="SyncStatus.NotConfigured"/>).</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>The official Good Pixel content source, fixed at build time.</summary>
public static class OfficialContent
{
    /// <summary>The public repository <c>phillipfisher/GoodPixel.Content</c>, branch <c>main</c>.</summary>
    public static ContentRepositoryConfig Repository { get; } = new()
    {
        Owner = "phillipfisher",
        Repository = "GoodPixel.Content",
        Branch = "main",
    };
}
