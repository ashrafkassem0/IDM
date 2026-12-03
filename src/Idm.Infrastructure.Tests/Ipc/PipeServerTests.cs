using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Idm.Infrastructure.Ipc;
using Xunit;

namespace Idm.Infrastructure.Tests.Ipc;

public class PipeServerTests
{
    [Fact]
    public async Task DefaultPipeNameIsIdmHostAndDoesNotListenUntilRun()
    {
        await using var server = new PipeServer();

        Assert.Equal("Idm.Host", PipeServer.DefaultPipeName);
        Assert.Equal(PipeServer.DefaultPipeName, server.PipeName);
        Assert.Equal(1_048_576, PipeServer.MaxMessageBytes);
    }

    [Fact]
    public void EmptyPipeNameIsRejected()
    {
        var exception = Assert.Throws<ArgumentException>(() => new PipeServer(" "));

        Assert.Equal("pipeName", exception.ParamName);
    }

    [Fact(Timeout = 20_000)]
    public async Task ClientPingReceivesOkThenServerCloses()
    {
        await WithServerAsync(async (server, cancellationToken) =>
        {
            await using var client = await ConnectAsync(server.PipeName, cancellationToken);
            await client.WriteAsync("{\"type\":\"Ping\"}\n"u8.ToArray(), cancellationToken);

            var lines = await ReadLinesAsync(client, cancellationToken);

            Assert.Equal(["{\"ok\":true}"], lines);
        });
    }

    [Fact(Timeout = 20_000)]
    public async Task MessageLargerThanOneMebibyteIsRejectedAndNotParsedAsACommand()
    {
        await WithServerAsync(async (server, cancellationToken) =>
        {
            var message = CreateOversizedPing();
            await using var client = await ConnectAsync(server.PipeName, cancellationToken);
            await client.WriteAsync(message, cancellationToken);

            var lines = await ReadLinesAsync(client, cancellationToken);

            Assert.NotEmpty(lines);
            Assert.All(lines, static line => Assert.NotEqual("{\"ok\":true}", line));

            using var document = JsonDocument.Parse(lines[0]);
            Assert.True(document.RootElement.TryGetProperty("ok", out var ok));
            Assert.False(ok.GetBoolean());
        });
    }

    [Fact(Timeout = 20_000)]
    public async Task ParseFailureRepliesWithErrorAndDoesNotCrashTheServer()
    {
        await WithServerAsync(async (server, cancellationToken) =>
        {
            await using var client = await ConnectAsync(server.PipeName, cancellationToken);
            await client.WriteAsync("{\"url\":\"https://example.com/file\"}\n"u8.ToArray(), cancellationToken);

            var lines = await ReadLinesAsync(client, cancellationToken);

            Assert.NotEmpty(lines);
            Assert.All(lines, static line => Assert.NotEqual("{\"ok\":true}", line));

            using var document = JsonDocument.Parse(lines[0]);
            Assert.False(document.RootElement.GetProperty("ok").GetBoolean());
        });
    }

    private static async Task WithServerAsync(Func<PipeServer, CancellationToken, Task> test)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var server = new PipeServer(NewPipeName());
        var run = server.RunAsync(timeout.Token);

        try
        {
            await server.WaitUntilListeningAsync(timeout.Token);
            await test(server, timeout.Token);
        }
        finally
        {
            await server.DisposeAsync();
            try
            {
                await run;
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private static string NewPipeName()
    {
        var name = $"Idm.Test.{Guid.NewGuid():N}";
        Assert.NotEqual(PipeServer.DefaultPipeName, name);
        return name;
    }

    private static async Task<NamedPipeClientStream> ConnectAsync(string pipeName, CancellationToken cancellationToken)
    {
        var client = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

        try
        {
            await client.ConnectAsync(cancellationToken);
            return client;
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    private static async Task<List<string>> ReadLinesAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(
            stream,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: false,
            bufferSize: 1024,
            leaveOpen: true);

        var lines = new List<string>();
        while (lines.Count < 8)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                break;
            }

            lines.Add(line);
        }

        return lines;
    }

    private static byte[] CreateOversizedPing()
    {
        // Trailing spaces keep this a valid Ping if the size limit is ignored.
        var contentLength = PipeServer.MaxMessageBytes + 1;
        var message = new byte[contentLength + 1];
        var prefix = "{\"type\":\"Ping\"}"u8;
        prefix.CopyTo(message);
        message.AsSpan(prefix.Length, contentLength - prefix.Length).Fill((byte)' ');
        message[contentLength] = (byte)'\n';
        return message;
    }
}
