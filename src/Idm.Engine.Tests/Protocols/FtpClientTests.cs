using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Idm.Engine.Protocols;
using Xunit;

namespace Idm.Engine.Tests.Protocols;

public class FtpClientTests
{
    private const string UserName = "ftpuser";
    private const string SecretId = "0123456789abcdef0123456789abcdef";
    private const string Password = "Kp4$mQ9.wL2-sentinel";
    private const long SegmentOffset = 4096;

    [Fact]
    public async Task PassiveRead_SendsPasvBeforeRetrAndRestAtTheSegmentOffset()
    {
        var capture = await TransferAsync(passive: true);

        var verbs = Verbs(capture.Commands);
        var pasv = verbs.IndexOf("PASV");
        var retr = verbs.IndexOf("RETR");
        Assert.True(pasv >= 0 && retr > pasv);
        Assert.Equal("REST " + SegmentOffset.ToString(CultureInfo.InvariantCulture), RestCommand(capture.Commands));
        Assert.Equal(["USER", "PASS", "TYPE", "PASV", "REST", "RETR"], verbs);
        Assert.Equal(new IPEndPoint(IPAddress.Loopback, 1025), capture.PassiveEndpoint);
        Assert.Equal(new byte[] { 9, 8, 7, 6 }, capture.Body);
        AssertSameSecret(PassArgument(capture.Commands));
    }

    [Fact]
    public async Task CommandLogAndTrace_OmitThePassword()
    {
        var capture = await TransferAsync(passive: true);

        Assert.Contains(capture.Log, line => line.Contains("PASV", StringComparison.Ordinal));
        Assert.Contains(capture.Log, line => line.Contains("REST " + SegmentOffset.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        Assert.Contains(capture.Log, line => line.Contains("RETR", StringComparison.Ordinal));
        Assert.Contains(capture.Trace, line => line.Contains("PASV", StringComparison.Ordinal));
        AssertOmitsSecret(capture.Log);
        AssertOmitsSecret(capture.Trace);
        Assert.True(!capture.ClientText.Contains(Password, StringComparison.Ordinal));
    }

    [Fact]
    public async Task PassiveOff_DoesNotSendPasvAndOmitsThePassword()
    {
        var channel = Script();
        channel.Replies.Enqueue("220 ready");
        channel.Replies.Enqueue("331 need password");
        channel.Replies.Enqueue("230 logged in");
        channel.Replies.Enqueue("200 type set");
        var log = new List<string>();
        var listener = new RecordingListener();
        FtpClient.Trace.Listeners.Add(listener);
        try
        {
            var client = new FtpClient(UserName, SecretId, ReadSecret, passive: false, channel, log.Add);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                client.ReadRangeAsync(new Uri("ftp://127.0.0.1/pub/file.bin"), SegmentOffset, null, CancellationToken.None));

            Assert.Equal("FTP passive mode is off.", error.Message);
            Assert.True(!error.ToString().Contains(Password, StringComparison.Ordinal));
            Assert.DoesNotContain("PASV", Verbs(channel.Commands));
            Assert.DoesNotContain("RETR", Verbs(channel.Commands));
            AssertOmitsSecret(log);
            AssertOmitsSecret(listener.Lines);
        }
        finally
        {
            FtpClient.Trace.Listeners.Remove(listener);
        }
    }

    [Fact]
    public async Task LoopbackTransfer_SendsPasvBeforeRetrAndOmitsThePassword()
    {
        var payload = new byte[] { 4, 5, 6 };
        using var server = new LoopbackFtpServer();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var listener = new RecordingListener();
        FtpClient.Trace.Listeners.Add(listener);
        var serve = server.RunAsync(payload, timeout.Token);
        try
        {
            using var client = new FtpClient(UserName, SecretId, ReadSecret, passive: true);
            using var result = await client
                .ReadRangeAsync(server.FileUri, SegmentOffset, null, timeout.Token)
                .WaitAsync(TimeSpan.FromSeconds(5));
            var body = await ReadAllAsync(result.Content);

            await serve.WaitAsync(TimeSpan.FromSeconds(5));
            var verbs = Verbs(server.Commands);
            var pasv = verbs.IndexOf("PASV");
            var retr = verbs.IndexOf("RETR");
            Assert.True(pasv >= 0 && retr > pasv);
            Assert.Equal("REST " + SegmentOffset.ToString(CultureInfo.InvariantCulture), RestCommand(server.Commands));
            Assert.Equal(payload, body);
            AssertSameSecret(PassArgument(server.Commands));
            Assert.Contains(listener.Lines, line => line.Contains("PASV", StringComparison.Ordinal));
            AssertOmitsSecret(listener.Lines);
            Assert.True(!client.ToString().Contains(Password, StringComparison.Ordinal));
        }
        finally
        {
            await timeout.CancelAsync();
            FtpClient.Trace.Listeners.Remove(listener);
            try
            {
                await serve;
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException)
            {
            }
        }
    }

    private static async Task<Capture> TransferAsync(bool passive)
    {
        var channel = Script();
        channel.Replies.Enqueue("220 ready");
        channel.Replies.Enqueue("331 need password");
        channel.Replies.Enqueue("230 logged in");
        channel.Replies.Enqueue("200 type set");
        channel.Replies.Enqueue("227 Entering Passive Mode (127,0,0,1,4,1)");
        channel.Replies.Enqueue("350 restart");
        channel.Replies.Enqueue("150 opening");
        var log = new List<string>();
        var listener = new RecordingListener();
        FtpClient.Trace.Listeners.Add(listener);
        try
        {
            var client = new FtpClient(UserName, SecretId, ReadSecret, passive, channel, log.Add);
            using var result = await client
                .ReadRangeAsync(new Uri("ftp://127.0.0.1/pub/file.bin"), SegmentOffset, null, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(5));
            var body = await ReadAllAsync(result.Content);
            return new Capture(channel.Commands, log, listener.Lines.ToList(), channel.PassiveEndpoint, body, client.ToString());
        }
        finally
        {
            FtpClient.Trace.Listeners.Remove(listener);
        }
    }

    private static ScriptedFtpChannel Script()
    {
        var channel = new ScriptedFtpChannel();
        channel.Data = new MemoryStream(new byte[] { 9, 8, 7, 6 });
        return channel;
    }

    private static string ReadSecret(string id)
    {
        if (!string.Equals(id, SecretId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The saved password could not be read.");
        }

        return Password;
    }

    private static List<string> Verbs(IReadOnlyList<string> commands)
    {
        var verbs = new List<string>(commands.Count);
        foreach (var command in commands)
        {
            var space = command.IndexOf(' ', StringComparison.Ordinal);
            verbs.Add(space < 0 ? command : command[..space]);
        }

        return verbs;
    }

    private static string RestCommand(IReadOnlyList<string> commands)
    {
        foreach (var command in commands)
        {
            if (command.StartsWith("REST ", StringComparison.Ordinal))
            {
                return command;
            }
        }

        return string.Empty;
    }

    private static string PassArgument(IReadOnlyList<string> commands)
    {
        foreach (var command in commands)
        {
            if (command.StartsWith("PASS ", StringComparison.Ordinal))
            {
                return command["PASS ".Length..];
            }
        }

        return string.Empty;
    }

    private static void AssertSameSecret(string actual)
    {
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Password))),
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(actual))));
    }

    private static void AssertOmitsSecret(IReadOnlyList<string> lines)
    {
        foreach (var line in lines)
        {
            Assert.True(line.IndexOf("PASS", StringComparison.OrdinalIgnoreCase) < 0);
            Assert.True(!line.Contains(Password, StringComparison.Ordinal));
        }
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer).WaitAsync(TimeSpan.FromSeconds(5));
        return buffer.ToArray();
    }

    private sealed record Capture(
        IReadOnlyList<string> Commands,
        IReadOnlyList<string> Log,
        IReadOnlyList<string> Trace,
        IPEndPoint? PassiveEndpoint,
        byte[] Body,
        string ClientText);

    private sealed class ScriptedFtpChannel : IFtpCommandChannel
    {
        public List<string> Commands { get; } = [];

        public Queue<string> Replies { get; } = new();

        public MemoryStream Data { get; set; } = new();

        public IPEndPoint? PassiveEndpoint { get; private set; }

        public Task<string> ReadReplyAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Replies.Dequeue());
        }

        public Task SendCommandAsync(string command, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Commands.Add(command);
            return Task.CompletedTask;
        }

        public Task<Stream> OpenPassiveDataAsync(IPEndPoint endpoint, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PassiveEndpoint = endpoint;
            Data.Position = 0;
            return Task.FromResult<Stream>(Data);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingListener : TraceListener
    {
        public List<string> Lines { get; } = [];

        public override void Write(string? message) => Lines.Add(message ?? string.Empty);

        public override void WriteLine(string? message) => Lines.Add(message ?? string.Empty);

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? message)
        {
            Lines.Add(message ?? string.Empty);
        }

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? format,
            params object?[]? args)
        {
            if (string.IsNullOrEmpty(format))
            {
                Lines.Add(string.Empty);
                return;
            }

            Lines.Add(args is { Length: > 0 }
                ? string.Format(CultureInfo.InvariantCulture, format, args)
                : format);
        }
    }

    private sealed class LoopbackFtpServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly List<string> _commands = [];

        public LoopbackFtpServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        }

        public int Port { get; }

        public Uri FileUri => new($"ftp://127.0.0.1:{Port}/pub/file.bin");

        public IReadOnlyList<string> Commands => _commands;

        public async Task RunAsync(byte[] payload, CancellationToken cancellationToken)
        {
            using var control = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            control.NoDelay = true;
            await using var stream = control.GetStream();
            using var reader = new StreamReader(
                stream,
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: false,
                leaveOpen: true);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true)
            {
                NewLine = "\r\n",
                AutoFlush = true,
            };

            await writer.WriteLineAsync("220 ready".AsMemory(), cancellationToken).ConfigureAwait(false);
            await ReadExpectVerbAsync(reader, "USER", cancellationToken).ConfigureAwait(false);
            await writer.WriteLineAsync("331 need password".AsMemory(), cancellationToken).ConfigureAwait(false);
            await ReadPassAsync(reader, cancellationToken).ConfigureAwait(false);
            await writer.WriteLineAsync("230 logged in".AsMemory(), cancellationToken).ConfigureAwait(false);
            await ReadExpectVerbAsync(reader, "TYPE", cancellationToken).ConfigureAwait(false);
            await writer.WriteLineAsync("200 type set".AsMemory(), cancellationToken).ConfigureAwait(false);
            await ReadExpectVerbAsync(reader, "PASV", cancellationToken).ConfigureAwait(false);

            var dataListener = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                dataListener.Start();
                var dataPort = ((IPEndPoint)dataListener.LocalEndpoint).Port;
                var accept = dataListener.AcceptTcpClientAsync(cancellationToken);
                await writer.WriteLineAsync(
                    $"227 Entering Passive Mode (127,0,0,1,{dataPort / 256},{dataPort % 256})".AsMemory(),
                    cancellationToken).ConfigureAwait(false);
                await ReadExpectVerbAsync(reader, "REST", cancellationToken).ConfigureAwait(false);
                await writer.WriteLineAsync("350 restart".AsMemory(), cancellationToken).ConfigureAwait(false);
                await ReadExpectVerbAsync(reader, "RETR", cancellationToken).ConfigureAwait(false);

                using var data = await accept.ConfigureAwait(false);
                data.NoDelay = true;
                await writer.WriteLineAsync("150 opening".AsMemory(), cancellationToken).ConfigureAwait(false);
                await data.GetStream().WriteAsync(payload, cancellationToken).ConfigureAwait(false);
                data.Close();
                await writer.WriteLineAsync("226 done".AsMemory(), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                dataListener.Stop();
            }
        }

        public void Dispose()
        {
            _listener.Stop();
        }

        private async Task ReadExpectVerbAsync(StreamReader reader, string verb, CancellationToken cancellationToken)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                throw new InvalidOperationException("The FTP control connection closed.");
            }

            _commands.Add(line);
            var space = line.IndexOf(' ', StringComparison.Ordinal);
            var actual = space < 0 ? line : line[..space];
            if (!actual.Equals(verb, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Expected FTP command " + verb + ".");
            }
        }

        private async Task ReadPassAsync(StreamReader reader, CancellationToken cancellationToken)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null || !line.StartsWith("PASS ", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Expected FTP command PASS.");
            }

            _commands.Add(line);
        }
    }
}
