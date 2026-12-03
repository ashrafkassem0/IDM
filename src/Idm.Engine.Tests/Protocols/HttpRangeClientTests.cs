using System.Net;
using System.Net.Sockets;
using Idm.Engine.Protocols;
using Xunit;

namespace Idm.Engine.Tests.Protocols;

public class HttpRangeClientTests
{
    [Fact]
    public async Task PartialContent_ReturnsTheRequestedBytes()
    {
        var payload = new byte[] { 9, 8, 7, 6, 5, 4, 3 };
        var body = payload[2..6];

        using var server = new LoopbackHttpServer();
        using var client = new HttpRangeClient();
        var exchange = server.RespondAsync(206, body, "bytes 2-5/7");

        using var result = await client
            .ReadRangeAsync(server.FileUri, start: 2, end: 5, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));
        var actual = await ReadAllAsync(result.Content);

        var captured = await exchange.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("bytes=2-5", captured.Range);
        Assert.True(captured.KeepAlive);
        Assert.Equal(206, result.StatusCode);
        Assert.Equal(body, actual);
    }

    [Fact]
    public async Task SameClient_ReadsASecondRange()
    {
        var payload = Enumerable.Range(0, 20).Select(value => (byte)value).ToArray();

        using var server = new LoopbackHttpServer();
        using var client = new HttpRangeClient();

        var firstExchange = server.RespondAsync(206, payload[0..4], "bytes 0-3/20");
        using (var first = await client
            .ReadRangeAsync(server.FileUri, start: 0, end: 3, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5)))
        {
            Assert.Equal(payload[0..4], await ReadAllAsync(first.Content));
            Assert.Equal(206, first.StatusCode);
        }

        Assert.Equal("bytes=0-3", (await firstExchange.WaitAsync(TimeSpan.FromSeconds(5))).Range);

        var secondExchange = server.RespondAsync(206, payload[10..15], "bytes 10-14/20");
        using (var second = await client
            .ReadRangeAsync(server.FileUri, start: 10, end: 14, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5)))
        {
            Assert.Equal(payload[10..15], await ReadAllAsync(second.Content));
            Assert.Equal(206, second.StatusCode);
        }

        var secondCaptured = await secondExchange.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("bytes=10-14", secondCaptured.Range);
        Assert.True(secondCaptured.KeepAlive);
    }

    [Fact]
    public async Task OkStatus_IsAcceptedWhenStartIsZero()
    {
        var body = new byte[] { 1, 2, 3, 4 };

        using var server = new LoopbackHttpServer();
        using var client = new HttpRangeClient();
        var exchange = server.RespondAsync(200, body, contentRange: null);

        using var result = await client
            .ReadRangeAsync(server.FileUri, start: 0, end: null, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));
        var actual = await ReadAllAsync(result.Content);

        var captured = await exchange.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("bytes=0-", captured.Range);
        Assert.Equal(200, result.StatusCode);
        Assert.Equal(body, actual);
    }

    [Fact]
    public async Task OkStatus_IsRejectedWhenStartIsGreaterThanZero()
    {
        var body = new byte[] { 10, 11, 12, 13, 14, 15, 16, 17 };

        using var server = new LoopbackHttpServer();
        using var client = new HttpRangeClient();
        var exchange = server.RespondAsync(200, body, contentRange: null);

        var exception = await Assert.ThrowsAsync<ResumeRejectedException>(() =>
            client.ReadRangeAsync(server.FileUri, start: 4, end: null, CancellationToken.None));

        var captured = await exchange.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("bytes=4-", captured.Range);
        Assert.Equal(4, exception.Start);
        Assert.Equal(ResumeRejectionReason.ResumeNotSupported, exception.Reason);
        Assert.Contains("200", exception.Message, StringComparison.Ordinal);
        Assert.Contains("206", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ftp://127.0.0.1/file")]
    [InlineData("mms://127.0.0.1/clip")]
    public async Task NonHttpAddress_IsRejected(string address)
    {
        using var client = new HttpRangeClient();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            client.ReadRangeAsync(new Uri(address), start: 0, end: null, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(2)));

        Assert.Equal("address", exception.ParamName);
    }

    [Fact]
    public async Task ReadAfterDispose_Throws()
    {
        var client = new HttpRangeClient();
        client.Dispose();
        client.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            client.ReadRangeAsync(new Uri("http://127.0.0.1/file"), start: 0, end: null, CancellationToken.None));
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer).WaitAsync(TimeSpan.FromSeconds(5));
        return buffer.ToArray();
    }

    private sealed class LoopbackHttpServer : IDisposable
    {
        private readonly HttpListener _listener;

        public LoopbackHttpServer()
        {
            Port = ReserveLoopbackPort();
            _listener = new HttpListener();
            _listener.Prefixes.Add(Prefix);
            try
            {
                _listener.Start();
            }
            catch
            {
                _listener.Close();
                throw;
            }
        }

        public int Port { get; }

        public string Prefix => $"http://127.0.0.1:{Port}/";

        public Uri FileUri => new($"{Prefix}file");

        public async Task<CapturedRequest> RespondAsync(int statusCode, byte[] body, string? contentRange)
        {
            var context = await _listener.GetContextAsync();
            var captured = new CapturedRequest(context.Request.Headers["Range"], context.Request.KeepAlive);
            try
            {
                context.Response.StatusCode = statusCode;
                if (contentRange is not null)
                {
                    context.Response.AddHeader("Content-Range", contentRange);
                }

                context.Response.ContentLength64 = body.Length;
                await context.Response.OutputStream.WriteAsync(body);
                context.Response.OutputStream.Close();
                context.Response.Close();
            }
            catch (Exception ex) when (ex is IOException or HttpListenerException or ObjectDisposedException)
            {
                try
                {
                    context.Response.Abort();
                }
                catch (Exception)
                {
                    // The client closed the socket after rejecting the status.
                }
            }

            return captured;
        }

        public void Dispose()
        {
            try
            {
                _listener.Stop();
            }
            finally
            {
                _listener.Close();
            }
        }

        private static int ReserveLoopbackPort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            try
            {
                return ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            finally
            {
                probe.Stop();
            }
        }
    }

    private readonly record struct CapturedRequest(string? Range, bool KeepAlive);
}
