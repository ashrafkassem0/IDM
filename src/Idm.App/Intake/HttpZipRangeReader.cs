using System.IO;
using Idm.Application.Intake;
using Idm.Engine.Protocols;

namespace Idm.App.Intake;

/// <summary>
/// Reads ZIP preview windows with <see cref="HttpRangeClient"/>.
/// The tail request asks for the last bytes only. A longer body is not kept.
/// </summary>
public sealed class HttpZipRangeReader : IZipRangeReader, IDisposable
{
    private readonly HttpRangeClient _client;
    private readonly bool _ownsClient;

    /// <summary>Creates the HTTP client this reader owns.</summary>
    public HttpZipRangeReader()
        : this(new HttpRangeClient(), ownsClient: true)
    {
    }

    /// <summary>Reads ranges through <paramref name="client"/>. This reader does not dispose it.</summary>
    public HttpZipRangeReader(HttpRangeClient client)
        : this(client, ownsClient: false)
    {
    }

    private HttpZipRangeReader(HttpRangeClient client, bool ownsClient)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        _ownsClient = ownsClient;
    }

    /// <inheritdoc />
    public async Task<ZipWindow> ReadTailAsync(
        Uri address,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        using var result = await _client.ReadTailAsync(address, maximumBytes, cancellationToken).ConfigureAwait(false);
        var bytes = await ReadAtMostAsync(result.Content, maximumBytes, cancellationToken).ConfigureAwait(false);
        return new ZipWindow(bytes, OffsetOf(result, bytes.Length, fallback: 0), result.TotalLength);
    }

    /// <inheritdoc />
    public async Task<ZipWindow> ReadRangeAsync(
        Uri address,
        long start,
        long endInclusive,
        CancellationToken cancellationToken)
    {
        if (start < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start), start, "Start cannot be negative.");
        }

        if (endInclusive < start || endInclusive - start >= int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(endInclusive),
                endInclusive,
                "The range must fit in a preview buffer.");
        }

        var maximumBytes = (int)(endInclusive - start + 1);
        using var result = await _client
            .ReadRangeAsync(address, start, endInclusive, cancellationToken)
            .ConfigureAwait(false);
        var bytes = await ReadAtMostAsync(result.Content, maximumBytes, cancellationToken).ConfigureAwait(false);
        return new ZipWindow(bytes, OffsetOf(result, bytes.Length, fallback: start), result.TotalLength);
    }

    /// <summary>Disposes the client created by this reader. A caller-supplied client stays open.</summary>
    public void Dispose()
    {
        if (_ownsClient)
        {
            _client.Dispose();
        }
    }

    private static long OffsetOf(ProtocolReadResult result, int byteCount, long fallback)
    {
        if (result.RangeStart is long start)
        {
            return start;
        }

        if (result.TotalLength is long total && total >= byteCount)
        {
            return total - byteCount;
        }

        return fallback;
    }

    private static async Task<byte[]> ReadAtMostAsync(Stream stream, int maximumBytes, CancellationToken cancellationToken)
    {
        var buffer = new byte[maximumBytes];
        var read = 0;
        while (read < maximumBytes)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(read, maximumBytes - read), cancellationToken)
                .ConfigureAwait(false);
            if (count == 0)
            {
                return buffer[..read];
            }

            read += count;
        }

        var extra = new byte[1];
        var more = await stream.ReadAsync(extra.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
        if (more > 0)
        {
            throw new InvalidOperationException("The range response is larger than the requested window.");
        }

        return buffer;
    }
}
