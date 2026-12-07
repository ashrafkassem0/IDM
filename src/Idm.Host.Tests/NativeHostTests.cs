using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Idm.Application.Ipc;
using Idm.Infrastructure.Ipc;
using Xunit;

namespace Idm.Host.Tests;

public class NativeHostTests
{
    private const string DownloadUrl = "https://example.com/a.bin";

    private const string InvalidCdnAddress = "cdn.cloudfront.net/video.mp4";

    [Fact(Timeout = 5_000)]
    public async Task MessageWithoutAValidAddressRepliesWithErrorAndDoesNotConnect()
    {
        var host = new NativeHost((command, _) =>
            throw new InvalidOperationException($"The host sent {command.Type} for an invalid address."));

        using var input = Frame($"{{\"url\":\"{InvalidCdnAddress}\",\"source\":\"BrowserClick\"}}");
        using var output = new MemoryStream();
        await host.RunAsync(input, output);

        var raw = output.ToArray();
        var text = Encoding.UTF8.GetString(raw);
        Assert.Contains("\"ok\":false", text, StringComparison.Ordinal);
        Assert.Contains("The address is not absolute.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("AddDownload", text, StringComparison.Ordinal);

        output.Position = 0;
        var read = NativeMessageFraming.Read(output);
        Assert.True(read.Succeeded, read.Error);
        var reply = read.Message;
        Assert.NotNull(reply);
        Assert.Equal("false", reply.Fields["ok"]);
        Assert.Equal("The address is not absolute.", reply.Fields["error"]);
        Assert.Equal(raw.Length - 4, reply.Length);
        AssertHostDoesNotOpenTheNetwork();
    }

    [Fact(Timeout = 5_000)]
    public async Task ValidAddressForwardsAddDownloadAndDoesNotDownload()
    {
        AddDownload? sent = null;
        var host = new NativeHost((command, _) =>
        {
            sent = Assert.IsType<AddDownload>(command);
            return Task.FromResult(PipeReply.Success("{\"ok\":true}"));
        });

        using var input = Frame($"{{\"url\":\"{DownloadUrl}\",\"source\":\"BrowserClick\"}}");
        using var output = new MemoryStream();
        await host.RunAsync(input, output);

        Assert.NotNull(sent);
        Assert.Equal(AddDownload.TypeName, sent.Type);
        Assert.Equal(DownloadUrl, sent.Url);
        output.Position = 0;
        var read = NativeMessageFraming.Read(output);
        Assert.True(read.Succeeded, read.Error);
        var reply = read.Message;
        Assert.NotNull(reply);
        Assert.Equal("true", reply.Fields["ok"]);
        Assert.False(reply.Fields.ContainsKey("error"));
        AssertHostDoesNotOpenTheNetwork();
    }

    [Fact(Timeout = 5_000)]
    public async Task UnknownSourceRepliesWithErrorAndDoesNotConnect()
    {
        var host = new NativeHost((_, _) =>
            throw new InvalidOperationException("An unknown source must not be sent."));

        using var input = Frame("""{"url":"https://example.com/a.bin","source":"Sidebar"}""");
        using var output = new MemoryStream();
        await host.RunAsync(input, output);

        output.Position = 0;
        var read = NativeMessageFraming.Read(output);
        Assert.True(read.Succeeded, read.Error);
        var reply = read.Message;
        Assert.NotNull(reply);
        Assert.Equal("false", reply.Fields["ok"]);
        Assert.Equal(BrowserIntentMapper.UnknownSourceError, reply.Fields["error"]);
    }

    [Fact(Timeout = 5_000)]
    public async Task MissingUrlRepliesWithErrorAndDoesNotConnect()
    {
        var host = new NativeHost((_, _) =>
            throw new InvalidOperationException("A message without a url must not be sent."));

        using var input = Frame("""{"source":"BrowserClick"}""");
        using var output = new MemoryStream();
        await host.RunAsync(input, output);

        output.Position = 0;
        var read = NativeMessageFraming.Read(output);
        Assert.True(read.Succeeded, read.Error);
        var reply = read.Message;
        Assert.NotNull(reply);
        Assert.Equal("false", reply.Fields["ok"]);
        Assert.Equal(BrowserIntentMapper.MissingUrlError, reply.Fields["error"]);
    }

    [Fact]
    public void ManifestPointsAtTheHostExecutable()
    {
        var path = Path.Combine(FindProjectRoot("Idm.Host"), "com.idm.host.json");
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;

        Assert.Equal(JsonValueKind.Object, root.ValueKind);
        Assert.Equal("com.idm.manager.host", root.GetProperty("name").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("description").GetString()));
        Assert.Equal("Idm.Host.exe", root.GetProperty("path").GetString());
        Assert.Equal("stdio", root.GetProperty("type").GetString());

        var origins = root.GetProperty("allowed_origins");
        Assert.Equal(JsonValueKind.Array, origins.ValueKind);
        Assert.Equal(1, origins.GetArrayLength());
        var origin = origins[0].GetString();
        Assert.NotNull(origin);
        Assert.Matches("^chrome-extension://[a-p]{32}/$", origin);
    }

    private static MemoryStream Frame(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        return new MemoryStream(frame, writable: false);
    }

    private static void AssertHostDoesNotOpenTheNetwork()
    {
        var root = FindProjectRoot("Idm.Host");
        var forbidden = new[]
        {
            "HttpClient",
            "HttpRequestMessage",
            "SocketsHttpHandler",
            "WebRequest",
            "WebClient",
            "TcpClient",
        };

        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var source = File.ReadAllText(file);
            foreach (var token in forbidden)
            {
                Assert.DoesNotContain(token, source, StringComparison.Ordinal);
            }
        }
    }

    private static string FindProjectRoot(string projectName)
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var current = new DirectoryInfo(start);
            while (current is not null)
            {
                var direct = Path.Combine(current.FullName, projectName, projectName + ".csproj");
                if (File.Exists(direct))
                {
                    return Path.Combine(current.FullName, projectName);
                }

                var nested = Path.Combine(current.FullName, "src", projectName, projectName + ".csproj");
                if (File.Exists(nested))
                {
                    return Path.Combine(current.FullName, "src", projectName);
                }

                current = current.Parent;
            }
        }

        throw new InvalidOperationException(projectName + " sources were not found.");
    }
}
