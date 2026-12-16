using System.Net;

namespace GoodPixel.Content.Network;

/// <summary>Outcome category of a single gateway request.</summary>
public enum GatewayStatus
{
    /// <summary>HTTP 200 with a body within limits.</summary>
    Ok,

    /// <summary>HTTP 404.</summary>
    NotFound,

    /// <summary>HTTP 202 (e.g. transaction pending).</summary>
    Pending,

    /// <summary>Other HTTP error status.</summary>
    HttpError,

    /// <summary>Connection failure or timeout.</summary>
    NetworkError,

    /// <summary>Body exceeded the allowed size.</summary>
    TooLarge,

    /// <summary>Body was not valid for the endpoint.</summary>
    Invalid,
}

/// <summary>Result of a gateway request.</summary>
/// <typeparam name="T">Value type.</typeparam>
/// <param name="Status">Outcome category.</param>
/// <param name="Value">Value when <see cref="GatewayStatus.Ok"/>.</param>
public readonly record struct GatewayResult<T>(GatewayStatus Status, T? Value)
{
    /// <summary>True when the request succeeded.</summary>
    public bool IsOk => Status == GatewayStatus.Ok;

    internal static GatewayResult<T> Fail(GatewayStatus status) => new(status, default);
}

/// <summary>Bounded HTTP helper: per-request timeout, size limits enforced on actual bytes read, no exceptions for network failures.</summary>
internal static class BoundedHttp
{
    public static async Task<GatewayResult<byte[]>> SendAsync(
        HttpClient http, Func<HttpRequestMessage> createRequest, long maxBytes, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            using var request = createRequest();
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return GatewayResult<byte[]>.Fail(GatewayStatus.NotFound);
            }

            if (response.StatusCode == HttpStatusCode.Accepted)
            {
                return GatewayResult<byte[]>.Fail(GatewayStatus.Pending);
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                return GatewayResult<byte[]>.Fail(GatewayStatus.HttpError);
            }

            if (response.Content.Headers.ContentLength is { } declared && declared > maxBytes)
            {
                return GatewayResult<byte[]>.Fail(GatewayStatus.TooLarge);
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
                        return GatewayResult<byte[]>.Fail(GatewayStatus.TooLarge);
                    }

                    buffer.Write(chunk, 0, read);
                }

                return new(GatewayStatus.Ok, buffer.ToArray());
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return GatewayResult<byte[]>.Fail(GatewayStatus.NetworkError);
        }
        catch (HttpRequestException)
        {
            return GatewayResult<byte[]>.Fail(GatewayStatus.NetworkError);
        }
        catch (IOException)
        {
            return GatewayResult<byte[]>.Fail(GatewayStatus.NetworkError);
        }
    }
}
