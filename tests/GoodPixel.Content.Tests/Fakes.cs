using System.Net;
using System.Text;
using System.Text.Json;
using GoodPixel.Content.Sync;

namespace GoodPixel.Content.Tests;

internal sealed class PublishedTx
{
    public required BuiltTx Built { get; init; }

    public long? Height { get; set; }

    /// <summary>Tags advertised by GraphQL (defaults to the signed tags).</summary>
    public List<(string Name, string Value)>? HintTags { get; set; }
}

/// <summary>Offline fake of the Arweave gateway HTTP API (GraphQL, /tx, /tx/status, /info, /raw).</summary>
internal sealed class FakeGateway : HttpMessageHandler
{
    private readonly object _gate = new();

    public List<PublishedTx> Published { get; } = [];

    public long Tip { get; set; } = 1000;

    public int PageSize { get; set; } = 100;

    public HashSet<string> FailingHosts { get; } = [];

    /// <summary>Per host overrides: (host, path) => response; returning null falls through.</summary>
    public Func<string, string, HttpResponseMessage?>? Override { get; set; }

    public List<string> Requests { get; } = [];

    public PublishedTx Publish(BuiltTx built, long? height = 900)
    {
        var p = new PublishedTx { Built = built, Height = height };
        Published.Add(p);
        return p;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var host = request.RequestUri!.Host;
        var path = request.RequestUri.AbsolutePath;
        lock (_gate)
        {
            Requests.Add(host + path);
        }

        if (Override?.Invoke(host, path) is { } overridden)
        {
            return overridden;
        }

        if (FailingHosts.Contains(host))
        {
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        }

        if (path == "/graphql" && request.Method == HttpMethod.Post)
        {
            var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            return Json(GraphQl(body));
        }

        if (path == "/info")
        {
            return Json($"{{\"network\":\"arweave.N.1\",\"height\":{Tip}}}");
        }

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var tx = parts.Length >= 2 ? Published.FirstOrDefault(p => p.Built.Tx.Id == parts[1]) : null;
        if (tx is null)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (parts is ["tx", _, "status"])
        {
            if (tx.Height is not { } h)
            {
                return new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent("Pending") };
            }

            var hash = Base64Url.Encode(System.Security.Cryptography.SHA384.HashData(BitConverter.GetBytes(h)));
            return Json($"{{\"block_height\":{h},\"block_indep_hash\":\"{hash}\",\"number_of_confirmations\":{Tip - h + 1}}}");
        }

        if (parts is ["tx", _])
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(tx.Built.Json) };
        }

        if (parts is ["raw", _])
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(tx.Built.Data) };
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private string GraphQl(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        var vars = doc.RootElement.GetProperty("variables");
        var owners = vars.GetProperty("owners").EnumerateArray().Select(e => e.GetString()).ToHashSet();
        var after = vars.GetProperty("after").ValueKind == JsonValueKind.String ? int.Parse(vars.GetProperty("after").GetString()!, System.Globalization.CultureInfo.InvariantCulture) : 0;
        var all = Published.Where(p => owners.Contains(p.Built.Tx.OwnerAddress)).ToList();
        var page = all.Skip(after).Take(PageSize).ToList();
        var sb = new StringBuilder("{\"data\":{\"transactions\":{\"pageInfo\":{\"hasNextPage\":");
        sb.Append(after + page.Count < all.Count ? "true" : "false").Append("},\"edges\":[");
        for (var i = 0; i < page.Count; i++)
        {
            var p = page[i];
            if (i > 0)
            {
                sb.Append(',');
            }

            var tags = p.HintTags ?? p.Built.Tx.Tags.Select(t => (t.NameText!, t.ValueText!)).ToList();
            sb.Append("{\"cursor\":\"").Append(after + i + 1).Append("\",\"node\":{\"id\":\"").Append(p.Built.Tx.Id).Append("\",\"block\":");
            sb.Append(p.Height is { } h ? $"{{\"height\":{h}}}" : "null").Append(",\"tags\":[");
            sb.Append(string.Join(',', tags.Select(t => $"{{\"name\":{JsonSerializerString(t.Item1)},\"value\":{JsonSerializerString(t.Item2)}}}")));
            sb.Append("]}}");
        }

        sb.Append("]}}}");
        return sb.ToString();
    }

    private static string JsonSerializerString(string s)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStringValue(s);
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static HttpResponseMessage Json(string s) =>
        new(HttpStatusCode.OK) { Content = new StringContent(s, Encoding.UTF8, "application/json") };
}

internal sealed class FakePolicy : INetworkPolicy
{
    public bool IsOnline { get; set; } = true;

    public bool IsCellular { get; set; }

    public bool CellularDownloadsAllowed { get; set; }

    public bool AutomaticDownloadsEnabled { get; set; } = true;
}

internal sealed class FakeStore : IContentStore
{
    public Dictionary<Guid, PuzzleNoticeState> States { get; } = [];

    public Dictionary<Guid, LocalPuzzleInfo> Locals { get; } = [];

    public HashSet<string> Handled { get; } = [];

    public List<VerifiedPackage> Saved { get; } = [];

    public List<Guid> Deleted { get; } = [];

    public List<(DateTimeOffset, bool)> Checks { get; } = [];

    public long SpaceRemaining { get; set; } = long.MaxValue;

    public Task<IReadOnlyDictionary<Guid, PuzzleNoticeState>> GetNoticeStatesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, PuzzleNoticeState>>(new Dictionary<Guid, PuzzleNoticeState>(States));

    public Task<LocalPuzzleInfo?> GetLocalPuzzleAsync(Guid puzzleId, CancellationToken cancellationToken) =>
        Task.FromResult(Locals.GetValueOrDefault(puzzleId));

    public Task<bool> IsTransactionHandledAsync(string transactionId, CancellationToken cancellationToken) =>
        Task.FromResult(Handled.Contains(transactionId));

    public Task MarkTransactionHandledAsync(string transactionId, CancellationToken cancellationToken)
    {
        Handled.Add(transactionId);
        return Task.CompletedTask;
    }

    public Task<bool> HasSpaceForAsync(long bytes, CancellationToken cancellationToken) => Task.FromResult(bytes <= SpaceRemaining);

    public Task SaveOfficialPackageAsync(VerifiedPackage package, CancellationToken cancellationToken)
    {
        Saved.Add(package);
        SpaceRemaining -= package.Package.Bytes.Length;
        Locals[package.Package.PuzzleId] = new LocalPuzzleInfo(package.Package.PuzzleId, LocalPuzzleSource.Official, true, false, package.Package.Sha256, package.TransactionId);
        return Task.CompletedTask;
    }

    public Task DeletePackageAndProgressAsync(Guid puzzleId, CancellationToken cancellationToken)
    {
        Deleted.Add(puzzleId);
        Locals.Remove(puzzleId);
        return Task.CompletedTask;
    }

    public Task SaveNoticeStateAsync(PuzzleNoticeState state, VerifiedNotice evidence, CancellationToken cancellationToken)
    {
        States[state.PuzzleId] = state;
        return Task.CompletedTask;
    }

    public Task RecordCheckAsync(DateTimeOffset attemptedUtc, bool completedSuccessfully, CancellationToken cancellationToken)
    {
        Checks.Add((attemptedUtc, completedSuccessfully));
        return Task.CompletedTask;
    }
}
