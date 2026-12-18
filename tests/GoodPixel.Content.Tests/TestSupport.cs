using System.Net;
using System.Security.Cryptography;
using System.Text;
using GoodPixel.Content.Sync;
using GoodPixel.Formats.Content;
using GoodPixel.Formats.Packages;

namespace GoodPixel.Content.Tests;

internal static class Fixtures
{
    public static byte[] Bytes(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".goodpixel"));

    public static PuzzlePackage Package(string name) => PuzzlePackageReader.Read(Bytes(name));

    public static string PathFor(string name, string category = "animals") =>
        $"puzzles/{category}/{name}--{Package(name).PuzzleId:D}.goodpixel";
}

/// <summary>In-memory GitHub: commits/{branch} (sha media type), git/trees/{sha}?recursive=1 and raw.githubusercontent.com.</summary>
internal sealed class FakeGitHub : HttpMessageHandler
{
    public const string Owner = "owner";
    public const string Repo = "content";

    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    /// <summary>Raw responses served instead of the real bytes (tree still lists the real blob SHA).</summary>
    public Dictionary<string, byte[]> RawOverrides { get; } = new(StringComparer.Ordinal);

    /// <summary>Status codes forced per request kind: "commit", "tree", "withdrawn" or a file path.</summary>
    public Dictionary<string, HttpStatusCode> Status { get; } = new(StringComparer.Ordinal);

    /// <summary>Sizes reported in the tree instead of the real size.</summary>
    public Dictionary<string, long> ReportedSizes { get; } = new(StringComparer.Ordinal);

    public bool Truncated { get; set; }

    /// <summary>Request kinds whose response claims to come from another host (as after a redirect).</summary>
    public HashSet<string> RedirectedOffHost { get; } = new(StringComparer.Ordinal);

    public List<Uri> Requests { get; } = [];

    public int RawRequests => Requests.Count(u => u.Host == "raw.githubusercontent.com");

    public static ContentRepositoryConfig Config => new() { Owner = Owner, Repository = Repo, Branch = "main" };

    public string Head
    {
        get
        {
            var sb = new StringBuilder(Truncated ? "t" : "f");
            foreach (var (p, b) in Files.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                sb.Append(p).Append(':').Append(GitBlob.Sha1(b)).Append('\n');
            }

            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..40];
        }
    }

    public void Add(string name, string category = "animals") => Files[Fixtures.PathFor(name, category)] = Fixtures.Bytes(name);

    public void Withdraw(params (long Seq, Guid Id, string Action)[] entries)
    {
        var json = new StringBuilder("{\"version\":\"1.0\",\"entries\":[");
        json.AppendJoin(',', entries.Select(e => $"{{\"sequence\":{e.Seq},\"puzzleId\":\"{e.Id:D}\",\"action\":\"{e.Action}\",\"date\":\"2026-03-01\"}}"));
        json.Append("]}");
        Files[WithdrawalDocument.FileName] = Encoding.UTF8.GetBytes(json.ToString());
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        Requests.Add(uri);
        Assert.Contains(request.Headers.UserAgent, _ => true);
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        if (uri.Host == "api.github.com" && path == $"/repos/{Owner}/{Repo}/commits/main")
        {
            Assert.Equal("application/vnd.github.sha", Assert.Single(request.Headers.Accept).MediaType);
            return Respond("commit", Encoding.ASCII.GetBytes(Head), request);
        }

        if (uri.Host == "api.github.com" && path == $"/repos/{Owner}/{Repo}/git/trees/{Head}" && uri.Query == "?recursive=1")
        {
            return Respond("tree", Tree(), request);
        }

        var rawPrefix = $"/{Owner}/{Repo}/{Head}/";
        if (uri.Host == "raw.githubusercontent.com" && path.StartsWith(rawPrefix, StringComparison.Ordinal))
        {
            var file = path[rawPrefix.Length..];
            var key = file == WithdrawalDocument.FileName ? "withdrawn" : file;
            if (Files.TryGetValue(file, out var bytes))
            {
                return Respond(key, RawOverrides.GetValueOrDefault(file) ?? bytes, request);
            }
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private Task<HttpResponseMessage> Respond(string key, byte[] body, HttpRequestMessage request)
    {
        var status = Status.GetValueOrDefault(key, HttpStatusCode.OK);
        var response = new HttpResponseMessage(status) { RequestMessage = request };
        if (RedirectedOffHost.Contains(key))
        {
            response.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.invalid" + request.RequestUri!.PathAndQuery);
        }

        if (status == HttpStatusCode.OK)
        {
            response.Content = new ByteArrayContent(body);
        }

        return Task.FromResult(response);
    }

    private byte[] Tree()
    {
        var sb = new StringBuilder($"{{\"sha\":\"{Head}\",\"url\":\"x\",\"tree\":[");
        sb.Append("{\"path\":\"puzzles\",\"mode\":\"040000\",\"type\":\"tree\",\"sha\":\"" + new string('d', 40) + "\"}");
        foreach (var (p, b) in Files.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            var size = ReportedSizes.GetValueOrDefault(p, b.Length);
            sb.Append($",{{\"path\":\"{p}\",\"mode\":\"100644\",\"type\":\"blob\",\"sha\":\"{GitBlob.Sha1(b)}\",\"size\":{size}}}");
        }

        sb.Append($"],\"truncated\":{(Truncated ? "true" : "false")}}}");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }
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

    public Dictionary<Guid, OfficialPackage> Saved { get; } = [];

    public HashSet<string> Handled { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Known { get; } = new(StringComparer.Ordinal);

    public string? Revision { get; set; }

    public List<Guid> Deleted { get; } = [];

    public List<(DateTimeOffset At, bool Ok)> Checks { get; } = [];

    public long SpaceLeft { get; set; } = long.MaxValue;

    public Task<IReadOnlyDictionary<Guid, PuzzleNoticeState>> GetNoticeStatesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, PuzzleNoticeState>>(new Dictionary<Guid, PuzzleNoticeState>(States));

    public Task<LocalPuzzleInfo?> GetLocalPuzzleAsync(Guid puzzleId, CancellationToken cancellationToken) =>
        Task.FromResult(Locals.GetValueOrDefault(puzzleId));

    public Task<bool> IsBlobHandledAsync(string blobSha, CancellationToken cancellationToken) => Task.FromResult(Handled.Contains(blobSha));

    public Task MarkBlobHandledAsync(string blobSha, CancellationToken cancellationToken)
    {
        Handled.Add(blobSha);
        return Task.CompletedTask;
    }

    public Task AddKnownBlobsAsync(IReadOnlyCollection<string> blobShas, CancellationToken cancellationToken)
    {
        Known.UnionWith(blobShas);
        return Task.CompletedTask;
    }

    public Task<string?> GetProcessedRevisionAsync(CancellationToken cancellationToken) => Task.FromResult(Revision);

    public Task SetProcessedRevisionAsync(string revision, CancellationToken cancellationToken)
    {
        Revision = revision;
        return Task.CompletedTask;
    }

    public Task<bool> HasSpaceForAsync(long bytes, CancellationToken cancellationToken) => Task.FromResult(bytes <= SpaceLeft);

    public Task SaveOfficialPackageAsync(OfficialPackage package, CancellationToken cancellationToken)
    {
        Saved[package.Package.PuzzleId] = package;
        Locals[package.Package.PuzzleId] = new LocalPuzzleInfo(package.Package.PuzzleId, LocalPuzzleSource.Official, true, false, package.Package.Sha256, package.SourcePath);
        SpaceLeft -= package.Package.Bytes.Length;
        return Task.CompletedTask;
    }

    public Task DeletePackageAndProgressAsync(Guid puzzleId, CancellationToken cancellationToken)
    {
        Deleted.Add(puzzleId);
        if (Saved.Remove(puzzleId, out var pkg))
        {
            Handled.Remove(pkg.BlobSha);
        }

        if (Locals.TryGetValue(puzzleId, out var l) && l.Source != LocalPuzzleSource.Personal)
        {
            Locals.Remove(puzzleId);
        }

        return Task.CompletedTask;
    }

    public Task SaveNoticeStateAsync(PuzzleNoticeState state, CancellationToken cancellationToken)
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
