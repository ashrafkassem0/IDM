using System.Net;
using System.Net.Http.Headers;

namespace Idm.Engine.Protocols;

/// <summary>
/// Reads HTTP and HTTPS byte ranges.
/// One <see cref="SocketsHttpHandler"/> pools keep-alive connections, and one
/// <see cref="HttpClient"/> is created from that handler. Every range read uses that pair.
/// When an <see cref="HttpAuthentication"/> is supplied, each read applies it on this same handler.
/// Disposing this type disposes both. Cookies and passwords are not recorded.
/// </summary>
public sealed class HttpRangeClient : IProtocolClient, IDisposable
{
    private readonly SocketsHttpHandler _handler;
    private readonly HttpClient _client;
    private readonly HttpAuthentication? _authentication;
    private readonly Func<string, string>? _readSecret;
    private int _disposed;

    /// <summary>Creates the shared handler and the client that range reads reuse.</summary>
    public HttpRangeClient()
        : this(authentication: null, readSecret: null, initialized: true)
    {
    }

    /// <summary>
    /// Creates the shared handler and applies <paramref name="authentication"/> on each read.
    /// <paramref name="readSecret"/> is the vault read. It returns the password for a secret id.
    /// The password is placed on the request or the handler credential cache and is not recorded.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="authentication"/> or <paramref name="readSecret"/> is null.
    /// </exception>
    public HttpRangeClient(HttpAuthentication authentication, Func<string, string> readSecret)
        : this(
            authentication ?? throw new ArgumentNullException(nameof(authentication)),
            readSecret ?? throw new ArgumentNullException(nameof(readSecret)),
            initialized: true)
    {
    }

    private HttpRangeClient(HttpAuthentication? authentication, Func<string, string>? readSecret, bool initialized)
    {
        if (!initialized || authentication is null != readSecret is null)
        {
            throw new ArgumentNullException(authentication is null ? nameof(authentication) : nameof(readSecret));
        }

        _authentication = authentication;
        _readSecret = readSecret;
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
        Authenticate(request, address);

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
            var contentRange = response.Content.Headers.ContentRange;
            var result = new ProtocolReadResult(
                stream,
                (int)status,
                response,
                contentRange?.From,
                contentRange?.Length);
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

    /// <summary>
    /// Requests the last <paramref name="maximumBytes"/> of <paramref name="address"/>
    /// with <c>Range: bytes=-maximumBytes</c>.
    /// A shorter file comes back whole. A 200 response larger than <paramref name="maximumBytes"/>
    /// is rejected and its body is not returned, so the caller does not download the file.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumBytes"/> is not greater than zero.</exception>
    public async Task<ProtocolReadResult> ReadTailAsync(
        Uri address,
        int maximumBytes,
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

        if (maximumBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumBytes),
                maximumBytes,
                "The tail length must be greater than zero.");
        }

        var range = new RangeHeaderValue();
        range.Ranges.Add(new RangeItemHeaderValue(null, maximumBytes));

        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Version = HttpVersion.Version11;
        request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        request.Headers.ConnectionClose = false;
        request.Headers.Range = range;
        Authenticate(request, address);

        var response = await _client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        var owned = false;
        try
        {
            var status = response.StatusCode;
            long? rangeStart;
            long? totalLength;
            if (status == HttpStatusCode.PartialContent)
            {
                var contentRange = response.Content.Headers.ContentRange;
                rangeStart = contentRange?.From;
                totalLength = contentRange?.Length;
            }
            else if (status == HttpStatusCode.OK)
            {
                var length = response.Content.Headers.ContentLength;
                if (length is long size && size > maximumBytes)
                {
                    throw new InvalidOperationException(
                        "The server returned the whole file instead of a tail range.");
                }

                rangeStart = 0;
                totalLength = length;
            }
            else
            {
                throw new InvalidOperationException(
                    $"The server returned HTTP {(int)status} for a tail read. Expected 206 Partial Content.");
            }

            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var result = new ProtocolReadResult(stream, (int)status, response, rangeStart, totalLength);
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

    private void Authenticate(HttpRequestMessage request, Uri address)
    {
        if (_authentication is null || _readSecret is null)
        {
            return;
        }

        _authentication.Apply(request, _handler, address, _readSecret);
    }

    private static bool IsHttp(Uri address)
    {
        return string.Equals(address.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }
}
