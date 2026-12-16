using GoodPixel.Formats;

namespace GoodPixel.Content.Sync;

/// <summary>
/// Central, app-defined publisher trust configuration. Never populated from content, settings or backups.
/// When <see cref="OwnerAddress"/> is null or empty the remote channel is disabled: <see cref="IsConfigured"/> is
/// false and <see cref="ContentSyncService"/> performs no network I/O.
/// </summary>
public sealed class PublisherConfig
{
    /// <summary>Default minimum confirmations (owner decision 6.6).</summary>
    public const int DefaultMinimumConfirmations = 10;

    /// <summary>Creates a configuration. A non-empty <paramref name="ownerAddress"/> must be a 43-character base64url SHA-256 address.</summary>
    /// <exception cref="ArgumentException">The address or a gateway is invalid.</exception>
    public PublisherConfig(string? ownerAddress, IReadOnlyList<Uri>? gateways = null)
    {
        if (!string.IsNullOrEmpty(ownerAddress)
            && (ownerAddress.Length != 43 || !Base64Url.TryDecode(ownerAddress, out var bytes) || bytes.Length != 32))
        {
            throw new ArgumentException("Publisher address must be a base64url SHA-256 Arweave address.", nameof(ownerAddress));
        }

        OwnerAddress = string.IsNullOrEmpty(ownerAddress) ? null : ownerAddress;
        var list = new List<Uri>();
        foreach (var gateway in gateways ?? DefaultGateways)
        {
            ArgumentNullException.ThrowIfNull(gateway, nameof(gateways));
            if (!gateway.IsAbsoluteUri || gateway.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(gateway.Query) || !string.IsNullOrEmpty(gateway.Fragment))
            {
                throw new ArgumentException($"Gateway '{gateway}' must be an absolute HTTPS URL without query.", nameof(gateways));
            }

            var text = gateway.AbsoluteUri;
            list.Add(text.EndsWith('/') ? gateway : new Uri(text + "/"));
        }

        if (list.Count == 0)
        {
            throw new ArgumentException("At least one gateway is required.", nameof(gateways));
        }

        Gateways = list;
    }

    /// <summary>Public gateways tried in order with fallback (no paid credentials).</summary>
    public static IReadOnlyList<Uri> DefaultGateways { get; } =
    [
        new("https://arweave.net/"),
        new("https://ardrive.net/"),
        new("https://ar-io.net/"),
    ];

    /// <summary>A disabled configuration.</summary>
    public static PublisherConfig Disabled { get; } = new(null);

    /// <summary>Whitelisted publisher wallet address, or <c>null</c> when remote content is disabled.</summary>
    public string? OwnerAddress { get; }

    /// <summary>True when a publisher address is configured.</summary>
    public bool IsConfigured => OwnerAddress is not null;

    /// <summary>Gateway base URLs (normalized with a trailing slash).</summary>
    public IReadOnlyList<Uri> Gateways { get; }

    /// <summary>Required confirmations: network height - block height + 1 must be at least this value.</summary>
    public int MinimumConfirmations { get; init; } = DefaultMinimumConfirmations;

    /// <summary>Gateways that must report the same confirming block (clamped to the gateway count).</summary>
    public int MinimumGatewayAgreement { get; init; } = 2;

    /// <summary>Per-request timeout.</summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Maximum GraphQL response size per page.</summary>
    public long MaxGraphQlResponseBytes { get; init; } = 2L * 1024 * 1024;

    /// <summary>Maximum GraphQL pages walked per check (100 results per page).</summary>
    public int MaxDiscoveryPages { get; init; } = 100;

    /// <summary>Package safety limits (package size bound for downloads).</summary>
    public FormatLimits Limits { get; init; } = FormatLimits.Default;

    /// <summary>Owner addresses accepted as signers (empty when disabled).</summary>
    public IReadOnlyList<string> WhitelistedOwners => OwnerAddress is null ? [] : [OwnerAddress];
}

/// <summary>
/// The app's single trusted publisher constant. Set <see cref="OwnerAddress"/> to the publisher's public Arweave
/// wallet address (never a key) to enable official downloads; <c>null</c> ships with remote content disabled.
/// </summary>
public static class OfficialPublisher
{
    /// <summary>The official publisher address; <c>null</c> until the owner creates a wallet (gate decision 1).</summary>
    public const string? OwnerAddress = null;

    /// <summary>The configuration the app uses.</summary>
    public static PublisherConfig Config { get; } = new(OwnerAddress);
}
