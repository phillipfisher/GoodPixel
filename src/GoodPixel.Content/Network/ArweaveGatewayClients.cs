using System.Text.Json;
using GoodPixel.Content.Transactions;
using GoodPixel.Formats;
using GoodPixel.Formats.Json;

namespace GoodPixel.Content.Network;

/// <summary>Gateway claim about the block containing a transaction (untrusted; compared across gateways).</summary>
/// <param name="BlockHeight">Block height.</param>
/// <param name="BlockHash">Independent block hash.</param>
public readonly record struct TransactionStatus(long BlockHeight, string BlockHash);

/// <summary>
/// Per-gateway Arweave HTTP API primitives (<c>/tx/{id}</c>, <c>/tx/{id}/status</c>, <c>/info</c>, <c>/raw/{id}</c>).
/// Responses are bounded and treated as untrusted; callers verify everything locally.
/// </summary>
public sealed class ArweaveGatewayClient
{
    private const int MaxSmallJsonBytes = 64 * 1024;
    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;

    /// <summary>Creates a client using an injected <see cref="HttpClient"/> (owned by the caller).</summary>
    public ArweaveGatewayClient(HttpClient http, TimeSpan requestTimeout)
    {
        ArgumentNullException.ThrowIfNull(http);
        _http = http;
        _timeout = requestTimeout;
    }

    /// <summary>True when <paramref name="id"/> is a canonical 32-byte base64url transaction ID (safe to place in a URL path).</summary>
    public static bool IsValidTransactionId(string? id) => id is { Length: 43 } && Base64Url.TryDecode(id, out var b) && b.Length == 32;

    /// <summary>Fetches the raw transaction envelope JSON.</summary>
    public Task<GatewayResult<byte[]>> GetTransactionJsonAsync(Uri gateway, string id, CancellationToken cancellationToken)
    {
        RequireId(id);
        return GetAsync(new Uri(gateway, "tx/" + id), ArweaveTransactionParser.MaxJsonBytes, cancellationToken);
    }

    /// <summary>Fetches transaction data bytes, rejecting bodies larger than <paramref name="maxBytes"/>.</summary>
    public Task<GatewayResult<byte[]>> GetDataAsync(Uri gateway, string id, long maxBytes, CancellationToken cancellationToken)
    {
        RequireId(id);
        return GetAsync(new Uri(gateway, "raw/" + id), maxBytes, cancellationToken);
    }

    /// <summary>Fetches the gateway's claim about the confirming block.</summary>
    public async Task<GatewayResult<TransactionStatus>> GetStatusAsync(Uri gateway, string id, CancellationToken cancellationToken)
    {
        RequireId(id);
        var r = await GetAsync(new Uri(gateway, "tx/" + id + "/status"), MaxSmallJsonBytes, cancellationToken).ConfigureAwait(false);
        if (!r.IsOk)
        {
            return GatewayResult<TransactionStatus>.Fail(r.Status);
        }

        try
        {
            using var doc = StrictJson.Parse(r.Value, MaxSmallJsonBytes);
            var root = doc.RootElement;
            var height = root.RequiredInteger("block_height");
            var hash = root.RequiredString("block_indep_hash");
            if (height < 0 || !Base64Url.TryDecode(hash, out var hashBytes) || hashBytes.Length != 48)
            {
                return GatewayResult<TransactionStatus>.Fail(GatewayStatus.Invalid);
            }

            return new(GatewayStatus.Ok, new TransactionStatus(height, hash));
        }
        catch (FormatValidationException)
        {
            return GatewayResult<TransactionStatus>.Fail(GatewayStatus.Invalid);
        }
    }

    /// <summary>Fetches the gateway's current network height from <c>/info</c>.</summary>
    public async Task<GatewayResult<long>> GetNetworkHeightAsync(Uri gateway, CancellationToken cancellationToken)
    {
        var r = await GetAsync(new Uri(gateway, "info"), MaxSmallJsonBytes, cancellationToken).ConfigureAwait(false);
        if (!r.IsOk)
        {
            return GatewayResult<long>.Fail(r.Status);
        }

        try
        {
            using var doc = StrictJson.Parse(r.Value, MaxSmallJsonBytes);
            var height = doc.RootElement.RequiredInteger("height");
            return height >= 0 ? new(GatewayStatus.Ok, height) : GatewayResult<long>.Fail(GatewayStatus.Invalid);
        }
        catch (FormatValidationException)
        {
            return GatewayResult<long>.Fail(GatewayStatus.Invalid);
        }
    }

    private Task<GatewayResult<byte[]>> GetAsync(Uri uri, long maxBytes, CancellationToken cancellationToken) =>
        BoundedHttp.SendAsync(_http, () => new HttpRequestMessage(HttpMethod.Get, uri), maxBytes, _timeout, cancellationToken);

    private static void RequireId(string id)
    {
        if (!IsValidTransactionId(id))
        {
            throw new ArgumentException("Invalid transaction ID.", nameof(id));
        }
    }
}

/// <summary>Untrusted discovery hint from GraphQL. Only used to decide what to fetch and verify.</summary>
/// <param name="TransactionId">Canonical transaction ID.</param>
/// <param name="BlockHeight">Claimed block height (null when pending).</param>
/// <param name="Tags">Claimed tags.</param>
public sealed record DiscoveryHint(string TransactionId, long? BlockHeight, IReadOnlyList<KeyValuePair<string, string>> Tags)
{
    /// <summary>Value of the first tag with the given name.</summary>
    public string? Tag(string name) => Tags.FirstOrDefault(t => t.Key == name).Value;
}

/// <summary>Result of a discovery walk.</summary>
/// <param name="Hints">Distinct hints gathered (possibly partial).</param>
/// <param name="IsComplete">True when one gateway returned every page.</param>
public sealed record DiscoveryResult(IReadOnlyList<DiscoveryHint> Hints, bool IsComplete);

/// <summary>
/// Arweave GraphQL discovery (owners = whitelisted publisher, tags App-Name/GoodPixel-Protocol, <c>bundledIn: null</c>,
/// ascending height, 100 per page, cursor pagination). Each gateway walks all pages; on failure the next gateway
/// restarts the walk. Results are discovery hints only.
/// </summary>
public sealed class ArweaveGraphQlClient
{
    /// <summary>Page size.</summary>
    public const int PageSize = 100;

    /// <summary>The GraphQL query (variables: owners, after).</summary>
    public const string Query =
        "query GoodPixelDiscovery($owners: [String!]!, $after: String) { transactions(owners: $owners, " +
        "tags: [{name: \"App-Name\", values: [\"GoodPixel\"]}, {name: \"GoodPixel-Protocol\", values: [\"1\"]}], " +
        "bundledIn: null, sort: HEIGHT_ASC, first: 100, after: $after) { pageInfo { hasNextPage } " +
        "edges { cursor node { id block { height } tags { name value } } } } }";

    private const int MaxCursorLength = 1024;
    private const int MaxHintTagCount = 128;

    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;
    private readonly long _maxResponseBytes;
    private readonly int _maxPages;

    /// <summary>Creates a client using an injected <see cref="HttpClient"/>.</summary>
    public ArweaveGraphQlClient(HttpClient http, TimeSpan requestTimeout, long maxResponseBytes = 2L * 1024 * 1024, int maxPages = 100)
    {
        ArgumentNullException.ThrowIfNull(http);
        _http = http;
        _timeout = requestTimeout;
        _maxResponseBytes = maxResponseBytes;
        _maxPages = maxPages;
    }

    /// <summary>Builds the JSON request body.</summary>
    public static byte[] BuildRequestBody(IReadOnlyList<string> owners, string? after)
    {
        ArgumentNullException.ThrowIfNull(owners);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("query", Query);
            w.WriteStartObject("variables");
            w.WriteStartArray("owners");
            foreach (var o in owners)
            {
                w.WriteStringValue(o);
            }

            w.WriteEndArray();
            if (after is null)
            {
                w.WriteNull("after");
            }
            else
            {
                w.WriteString("after", after);
            }

            w.WriteEndObject();
            w.WriteEndObject();
        }

        return ms.ToArray();
    }

    /// <summary>Walks all pages with gateway fallback. Never throws for network failures.</summary>
    public async Task<DiscoveryResult> DiscoverAsync(IReadOnlyList<Uri> gateways, IReadOnlyList<string> owners, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gateways);
        var union = new Dictionary<string, DiscoveryHint>(StringComparer.Ordinal);
        foreach (var gateway in gateways)
        {
            var (hints, complete) = await WalkAsync(gateway, owners, cancellationToken).ConfigureAwait(false);
            foreach (var h in hints)
            {
                union.TryAdd(h.TransactionId, h);
            }

            if (complete)
            {
                return new DiscoveryResult(hints, true);
            }
        }

        return new DiscoveryResult(union.Values.ToList(), false);
    }

    private async Task<(List<DiscoveryHint> Hints, bool Complete)> WalkAsync(Uri gateway, IReadOnlyList<string> owners, CancellationToken cancellationToken)
    {
        var hints = new List<DiscoveryHint>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? after = null;
        var endpoint = new Uri(gateway, "graphql");
        for (var page = 0; page < _maxPages; page++)
        {
            var body = BuildRequestBody(owners, after);
            var r = await BoundedHttp.SendAsync(
                _http,
                () => new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new ByteArrayContent(body) { Headers = { { "Content-Type", "application/json" } } },
                },
                _maxResponseBytes,
                _timeout,
                cancellationToken).ConfigureAwait(false);
            if (!r.IsOk || !TryParsePage(r.Value!, _maxResponseBytes, out var pageHints, out var hasNext, out var cursor))
            {
                return (hints, false);
            }

            foreach (var h in pageHints)
            {
                if (seen.Add(h.TransactionId))
                {
                    hints.Add(h);
                }
            }

            if (!hasNext)
            {
                return (hints, true);
            }

            if (cursor is null || cursor == after)
            {
                return (hints, false);
            }

            after = cursor;
        }

        return (hints, false);
    }

    /// <summary>Parses one GraphQL page strictly. Returns false for errors or malformed responses.</summary>
    public static bool TryParsePage(ReadOnlyMemory<byte> json, long maxBytes, out List<DiscoveryHint> hints, out bool hasNextPage, out string? lastCursor)
    {
        hints = [];
        hasNextPage = false;
        lastCursor = null;
        try
        {
            using var doc = StrictJson.Parse(json, maxBytes);
            var root = doc.RootElement;
            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind != JsonValueKind.Null)
            {
                return false;
            }

            var tx = root.Required("data", JsonValueKind.Object).Required("transactions", JsonValueKind.Object);
            var edges = tx.Required("edges", JsonValueKind.Array);
            if (edges.GetArrayLength() > PageSize)
            {
                return false;
            }

            foreach (var edge in edges.EnumerateArray())
            {
                if (edge.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                var cursor = edge.RequiredString("cursor");
                if (cursor.Length == 0 || cursor.Length > MaxCursorLength)
                {
                    return false;
                }

                lastCursor = cursor;
                var node = edge.Required("node", JsonValueKind.Object);
                var id = node.RequiredString("id");
                if (!ArweaveGatewayClient.IsValidTransactionId(id))
                {
                    continue;
                }

                long? height = null;
                if (node.TryGetProperty("block", out var block) && block.ValueKind == JsonValueKind.Object)
                {
                    height = block.RequiredInteger("height");
                }

                var tags = new List<KeyValuePair<string, string>>();
                var tagArray = node.Required("tags", JsonValueKind.Array);
                if (tagArray.GetArrayLength() > MaxHintTagCount)
                {
                    continue;
                }

                foreach (var t in tagArray.EnumerateArray())
                {
                    if (t.ValueKind != JsonValueKind.Object)
                    {
                        return false;
                    }

                    tags.Add(new(t.RequiredString("name"), t.RequiredString("value")));
                }

                hints.Add(new DiscoveryHint(id, height, tags));
            }

            hasNextPage = tx.TryGetProperty("pageInfo", out var pageInfo) && pageInfo.ValueKind == JsonValueKind.Object
                ? pageInfo.Required("hasNextPage", JsonValueKind.True).GetBoolean()
                : edges.GetArrayLength() == PageSize;
            return true;
        }
        catch (FormatValidationException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
