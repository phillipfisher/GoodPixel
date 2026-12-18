using System.Net;

namespace GoodPixel.Content.Network;

/// <summary>Outcome category of a single HTTP request.</summary>
public enum FetchStatus
{
    /// <summary>HTTP 200 with a body within limits.</summary>
    Ok,

    /// <summary>HTTP 404.</summary>
    NotFound,

    /// <summary>HTTP 403 or 429 (GitHub's unauthenticated rate limit).</summary>
    RateLimited,

    /// <summary>Any other HTTP status.</summary>
    HttpError,

    /// <summary>Connection failure or timeout.</summary>
    NetworkError,

    /// <summary>Body exceeded the allowed size.</summary>
    TooLarge,

    /// <summary>Body was not valid for the endpoint.</summary>
    Invalid,
}

/// <summary>Result of an HTTP request.</summary>
/// <typeparam name="T">Value type.</typeparam>
/// <param name="Status">Outcome category.</param>
/// <param name="Value">Value when <see cref="FetchStatus.Ok"/>.</param>
public readonly record struct FetchResult<T>(FetchStatus Status, T? Value)
{
    /// <summary>True when the request succeeded.</summary>
    public bool IsOk => Status == FetchStatus.Ok;

    internal static FetchResult<T> Fail(FetchStatus status) => new(status, default);
}

/// <summary>Bounded HTTP helper: per-request timeout, size limits enforced on actual bytes read, no exceptions for network failures.</summary>
internal static class BoundedHttp
{
    public static async Task<FetchResult<byte[]>> SendAsync(
        HttpClient http, Func<HttpRequestMessage> createRequest, long maxBytes, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            using var request = createRequest();
            var requested = request.RequestUri;
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            if (response.RequestMessage?.RequestUri is { } final && requested is not null &&
                (final.Scheme != Uri.UriSchemeHttps || !string.Equals(final.Host, requested.Host, StringComparison.OrdinalIgnoreCase)))
            {
                // Redirected off-host or off HTTPS (handlers that report the final URI).
                return FetchResult<byte[]>.Fail(FetchStatus.Invalid);
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return FetchResult<byte[]>.Fail(FetchStatus.NotFound);
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return FetchResult<byte[]>.Fail(FetchStatus.RateLimited);
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                return FetchResult<byte[]>.Fail(FetchStatus.HttpError);
            }

            if (response.Content.Headers.ContentLength is { } declared && declared > maxBytes)
            {
                return FetchResult<byte[]>.Fail(FetchStatus.TooLarge);
            }

            var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                while (true)
                {
                    var read = await stream.ReadAsync(chunk, timeoutCts.Token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    if (buffer.Length + read > maxBytes)
                    {
                        return FetchResult<byte[]>.Fail(FetchStatus.TooLarge);
                    }

                    buffer.Write(chunk, 0, read);
                }

                return new(FetchStatus.Ok, buffer.ToArray());
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return FetchResult<byte[]>.Fail(FetchStatus.NetworkError);
        }
        catch (HttpRequestException)
        {
            return FetchResult<byte[]>.Fail(FetchStatus.NetworkError);
        }
        catch (IOException)
        {
            return FetchResult<byte[]>.Fail(FetchStatus.NetworkError);
        }
    }
}
