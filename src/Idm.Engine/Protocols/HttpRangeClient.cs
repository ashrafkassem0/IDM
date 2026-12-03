using System.Net;
using System.Net.Http.Headers;

namespace Idm.Engine.Protocols;

/// <summary>
/// Reads HTTP and HTTPS byte ranges.
/// One <see cref="SocketsHttpHandler"/> pools keep-alive connections, and one
/// <see cref="HttpClient"/> is created from that handler. Every range read uses that pair.
/// Disposing this type disposes both. Cookies and passwords are not recorded.
/// </summary>
public sealed class HttpRangeClient : IProtocolClient, IDisposable
{
    private readonly SocketsHttpHandler _handler;
    private readonly HttpClient _client;
    private int _disposed;

    /// <summary>Creates the shared handler and the client that range reads reuse.</summary>
    public HttpRangeClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
        };

        try
        {
            _client = new HttpClient(handler, disposeHandler: false)
            {
                Timeout = Timeout.InfiniteTimeSpan,
                DefaultRequestVersion = HttpVersion.Version11,
                DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            };
        }
        catch
        {
            handler.Dispose();
            throw;
        }

        _handler = handler;
    }

    /// <summary>
    /// Sends <c>Range: bytes={start}-{end}</c> when <paramref name="end"/> is set,
    /// otherwise <c>Range: bytes={start}-</c>.
    /// 206 Partial Content is the expected result.
    /// 200 OK is accepted only when <paramref name="start"/> is zero.
    /// A 200 response for a later start throws <see cref="ResumeRejectedException"/> and its body is not returned.
    /// </summary>
    public async Task<ProtocolReadResult> ReadRangeAsync(
        Uri address,
        long start,
        long? end,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (!address.IsAbsoluteUri)
        {
            throw new ArgumentException("The address must be absolute.", nameof(address));
        }

        if (!IsHttp(address))
        {
            throw new ArgumentException("HttpRangeClient only reads http and https addresses.", nameof(address));
        }

        if (string.IsNullOrEmpty(address.Host))
        {
            throw new ArgumentException("The address host is empty.", nameof(address));
        }

        if (start < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start), start, "Start must be zero or greater.");
        }

        if (end is long inclusiveEnd && inclusiveEnd < start)
        {
            throw new ArgumentOutOfRangeException(
                nameof(end),
                end,
                "End must be greater than or equal to start.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Version = HttpVersion.Version11;
        request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        request.Headers.ConnectionClose = false;
        request.Headers.Range = end is long rangeEnd
            ? new RangeHeaderValue(start, rangeEnd)
            : new RangeHeaderValue(start, null);

        var response = await _client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        var owned = false;
        try
        {
            var status = response.StatusCode;
            if (status == HttpStatusCode.OK && start > 0)
            {
                throw new ResumeRejectedException(start);
            }

            if (status != HttpStatusCode.PartialContent && status != HttpStatusCode.OK)
            {
                throw new InvalidOperationException(
                    $"The server returned HTTP {(int)status} for a ranged read. Expected 206 Partial Content.");
            }

            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var result = new ProtocolReadResult(stream, (int)status, response);
            owned = true;
            return result;
        }
        finally
        {
            if (!owned)
            {
                response.Dispose();
            }
        }
    }

    /// <summary>Disposes the shared client and the handler that owns its connection pool.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _client.Dispose();
        }
        finally
        {
            _handler.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    private static bool IsHttp(Uri address)
    {
        return string.Equals(address.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }
}
