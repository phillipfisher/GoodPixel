using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace GoodPixel.Content.Network;

/// <summary>One file entry from a recursive git tree listing.</summary>
/// <param name="Path">Repository-relative path.</param>
/// <param name="BlobSha">Git blob SHA-1.</param>
/// <param name="Size">Size in bytes.</param>
public sealed record GitTreeFile(string Path, string BlobSha, long Size);

/// <summary>A recursive git tree listing.</summary>
/// <param name="Files">Blob entries.</param>
/// <param name="Truncated">True when GitHub truncated the listing.</param>
public sealed record GitTreeListing(IReadOnlyList<GitTreeFile> Files, bool Truncated);

/// <summary>
/// Minimal anonymous client for a public GitHub repository: head commit SHA, recursive tree, and raw file bytes pinned
/// to a commit. Never follows API pagination, never sends credentials, never throws for network failures.
/// </summary>
internal sealed class GitHubContentClient
{
    private const int MaxTreeEntries = 100_000;
    private readonly HttpClient _http;
    private readonly Sync.ContentRepositoryConfig _config;

    public GitHubContentClient(HttpClient http, Sync.ContentRepositoryConfig config)
    {
        _http = http;
        _config = config;
    }

    /// <summary>Head commit SHA of the configured branch.</summary>
    public async Task<FetchResult<string>> GetHeadCommitAsync(CancellationToken ct)
    {
        var uri = new Uri(_config.ApiBase, $"repos/{Esc(_config.Owner)}/{Esc(_config.Repository)}/commits/{Esc(_config.Branch)}");
        var result = await BoundedHttp.SendAsync(_http, () => Api(uri, "application/vnd.github.sha"), 1024, _config.RequestTimeout, ct).ConfigureAwait(false);
        if (!result.IsOk)
        {
            return FetchResult<string>.Fail(result.Status);
        }

        var sha = Encoding.ASCII.GetString(result.Value!).Trim();
        return GitBlob.IsObjectId(sha) ? new(FetchStatus.Ok, sha) : FetchResult<string>.Fail(FetchStatus.Invalid);
    }

    /// <summary>Recursive tree for a commit SHA (blob entries only).</summary>
    public async Task<FetchResult<GitTreeListing>> GetTreeAsync(string commitSha, CancellationToken ct)
    {
        var uri = new Uri(_config.ApiBase, $"repos/{Esc(_config.Owner)}/{Esc(_config.Repository)}/git/trees/{commitSha}?recursive=1");
        var result = await BoundedHttp.SendAsync(_http, () => Api(uri, "application/vnd.github+json"), _config.MaxTreeBytes, _config.RequestTimeout, ct).ConfigureAwait(false);
        if (!result.IsOk)
        {
            return FetchResult<GitTreeListing>.Fail(result.Status);
        }

        try
        {
            return new(FetchStatus.Ok, ParseTree(result.Value!));
        }
        catch (JsonException)
        {
            return FetchResult<GitTreeListing>.Fail(FetchStatus.Invalid);
        }
        catch (InvalidOperationException)
        {
            return FetchResult<GitTreeListing>.Fail(FetchStatus.Invalid);
        }
        catch (FormatException)
        {
            return FetchResult<GitTreeListing>.Fail(FetchStatus.Invalid);
        }
    }

    /// <summary>Raw bytes of <paramref name="path"/> at <paramref name="commitSha"/>.</summary>
    public Task<FetchResult<byte[]>> GetRawFileAsync(string commitSha, string path, long maxBytes, CancellationToken ct)
    {
        var escapedPath = string.Join('/', path.Split('/').Select(Esc));
        var uri = new Uri(_config.RawBase, $"{Esc(_config.Owner)}/{Esc(_config.Repository)}/{commitSha}/{escapedPath}");
        return BoundedHttp.SendAsync(_http, () => new HttpRequestMessage(HttpMethod.Get, uri), maxBytes, _config.RequestTimeout, ct);
    }

    internal static GitTreeListing ParseTree(byte[] json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tree", out var tree) || tree.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("Tree response has no tree array.");
        }

        var truncated = root.TryGetProperty("truncated", out var t) && t.ValueKind == JsonValueKind.True;
        var files = new List<GitTreeFile>();
        foreach (var e in tree.EnumerateArray())
        {
            if (files.Count >= MaxTreeEntries)
            {
                truncated = true;
                break;
            }

            if (e.ValueKind != JsonValueKind.Object
                || !e.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != "blob"
                || !e.TryGetProperty("path", out var path) || path.ValueKind != JsonValueKind.String
                || !e.TryGetProperty("sha", out var sha) || sha.ValueKind != JsonValueKind.String
                || !e.TryGetProperty("size", out var size) || !size.TryGetInt64(out var bytes) || bytes < 0)
            {
                continue;
            }

            var shaText = sha.GetString();
            if (!GitBlob.IsObjectId(shaText))
            {
                continue;
            }

            files.Add(new GitTreeFile(path.GetString()!, shaText!, bytes));
        }

        return new GitTreeListing(files, truncated);
    }

    private static HttpRequestMessage Api(Uri uri, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        return request;
    }

    private static string Esc(string segment) => Uri.EscapeDataString(segment);
}
