using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Idm.Engine.Protocols;
using Xunit;

namespace Idm.Engine.Tests.Protocols;

public class HttpAuthenticationTests
{
    private const string UserName = "siteuser";
    private const string SecretId = "abcdef0123456789abcdef0123456789";
    private const string Password = "Hn8#rT3.vP6-sentinel";

    [Fact]
    public void Basic_AddsAuthorizationHeaderFromTheSecret()
    {
        var address = new Uri("https://files.example/report.bin");
        using var handler = new SocketsHttpHandler();
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        var authentication = new HttpAuthentication(HttpAuthenticationScheme.Basic, UserName, SecretId);
        var listener = new RecordingListener();
        Trace.Listeners.Add(listener);
        try
        {
            authentication.Apply(request, handler, address, ReadSecret);

            Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
            Assert.Null(handler.Credentials);
            AssertHeaderCarriesSecret(request.Headers.Authorization);
            Assert.True(!authentication.ToString().Contains(Password, StringComparison.Ordinal));
            AssertOmitsSecret(listener.Lines);
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [Theory]
    [InlineData(HttpAuthenticationScheme.Negotiate, "Negotiate")]
    [InlineData(HttpAuthenticationScheme.Ntlm, "NTLM")]
    [InlineData(HttpAuthenticationScheme.Kerberos, "Kerberos")]
    public void Integrated_UsesCredentialCacheAndDoesNotBuildTheHeader(
        HttpAuthenticationScheme scheme,
        string authType)
    {
        var address = new Uri("http://files.example/report.bin");
        using var handler = new SocketsHttpHandler();
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        var authentication = new HttpAuthentication(scheme, UserName, SecretId);

        authentication.Apply(request, handler, address, ReadSecret);

        Assert.Null(request.Headers.Authorization);
        Assert.False(request.Headers.Contains("Authorization"));
        Assert.False(handler.PreAuthenticate);
        var cache = Assert.IsType<CredentialCache>(handler.Credentials);
        var credential = cache.GetCredential(address, authType);
        Assert.NotNull(credential);
        Assert.Equal(UserName, credential.UserName);
        Assert.Equal(Fingerprint(Password), Fingerprint(credential.Password));
        Assert.Null(cache.GetCredential(address, "Basic"));
        Assert.True(!authentication.ToString().Contains(Password, StringComparison.Ordinal));
        Assert.True(cache.ToString() is null || !cache.ToString()!.Contains(Password, StringComparison.Ordinal));
        Assert.True(credential.ToString() is null || !credential.ToString()!.Contains(Password, StringComparison.Ordinal));
    }

    [Fact]
    public async Task HttpRangeClient_SendsBasicHeaderFromTheSecret()
    {
        using var server = new LoopbackHttpServer();
        var authentication = new HttpAuthentication(HttpAuthenticationScheme.Basic, UserName, SecretId);
        using var client = new HttpRangeClient(authentication, ReadSecret);
        var listener = new RecordingListener();
        Trace.Listeners.Add(listener);
        try
        {
            var exchange = server.RespondAsync();
            using var result = await client
                .ReadRangeAsync(server.FileUri, start: 0, end: 1, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(5));
            var body = await ReadAllAsync(result.Content);
            var authorization = await exchange.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(new byte[] { 1, 2 }, body);
            Assert.NotNull(authorization);
            AssertHeaderCarriesSecret(AuthenticationHeaderValue.Parse(authorization));
            AssertOmitsSecret(listener.Lines);
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [Fact]
    public async Task HttpRangeClient_IntegratedAuthDoesNotSendAHandBuiltHeader()
    {
        using var server = new LoopbackHttpServer();
        var authentication = new HttpAuthentication(HttpAuthenticationScheme.Ntlm, UserName, SecretId);
        using var client = new HttpRangeClient(authentication, ReadSecret);

        var exchange = server.RespondAsync();
        using var result = await client
            .ReadRangeAsync(server.FileUri, start: 0, end: null, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));
        var authorization = await exchange.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(string.IsNullOrEmpty(authorization));
        Assert.Equal(206, result.StatusCode);
    }

    private static string Fingerprint(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string ReadSecret(string id)
    {
        if (!string.Equals(id, SecretId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The saved password could not be read.");
        }

        return Password;
    }

    private static void AssertHeaderCarriesSecret(AuthenticationHeaderValue? header)
    {
        Assert.NotNull(header);
        Assert.Equal("Basic", header.Scheme);
        var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header.Parameter ?? string.Empty));
        Assert.Equal(Fingerprint(UserName + ":" + Password), Fingerprint(decoded));
    }

    private static void AssertOmitsSecret(IReadOnlyList<string> lines)
    {
        foreach (var line in lines)
        {
            Assert.True(!line.Contains(Password, StringComparison.Ordinal));
        }
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer).WaitAsync(TimeSpan.FromSeconds(5));
        return buffer.ToArray();
    }

    private sealed class RecordingListener : TraceListener
    {
        public List<string> Lines { get; } = [];

        public override void Write(string? message) => Lines.Add(message ?? string.Empty);

        public override void WriteLine(string? message) => Lines.Add(message ?? string.Empty);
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

        public async Task<string?> RespondAsync()
        {
            var context = await _listener.GetContextAsync();
            var authorization = context.Request.Headers["Authorization"];
            var body = new byte[] { 1, 2 };
            context.Response.StatusCode = 206;
            context.Response.AddHeader("Content-Range", "bytes 0-1/2");
            context.Response.ContentLength64 = body.Length;
            await context.Response.OutputStream.WriteAsync(body);
            context.Response.OutputStream.Close();
            context.Response.Close();
            return authorization;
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
}
