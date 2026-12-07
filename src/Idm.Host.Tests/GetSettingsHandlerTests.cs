using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Idm.Application.Settings;
using Idm.Domain.Settings;
using Idm.Infrastructure.Persistence;
using Xunit;

namespace Idm.Host.Tests;

public class GetSettingsHandlerTests
{
    [Fact]
    public void ReturnsStoredCaptureRulesIncludingChangedKeys()
    {
        var changed = new AppSettings(
            ["zip", "mkv"],
            ["*.example.com"],
            [],
            quota: null,
            AppTheme.Dark,
            silentMode: false,
            forceCaptureKey: "Shift",
            preventCaptureKey: "Meta");
        var changedReply = new GetSettingsHandler(new MemorySettingsStore(changed)).Handle();

        Assert.Equal(["zip", "mkv"], changedReply.CaptureExtensions);
        Assert.Equal(["*.example.com"], changedReply.SiteExceptions);
        Assert.Equal("Shift", changedReply.ForceKey);
        Assert.Equal("Meta", changedReply.PreventKey);

        var defaults = new AppSettings([], [], [], quota: null, AppTheme.Light, silentMode: false);
        var defaultReply = new GetSettingsHandler(new MemorySettingsStore(defaults)).Handle();

        Assert.Empty(defaultReply.CaptureExtensions);
        Assert.Empty(defaultReply.SiteExceptions);
        Assert.Equal(AppSettings.DefaultForceCaptureKey, defaultReply.ForceKey);
        Assert.Equal("Ctrl", defaultReply.ForceKey);
        Assert.Equal(AppSettings.DefaultPreventCaptureKey, defaultReply.PreventKey);
        Assert.Equal("Alt", defaultReply.PreventKey);
    }

    [Fact]
    public void EmptyCaptureListUsesCategoryExtensions()
    {
        var directory = Path.Combine(Path.GetTempPath(), "idm-capture-" + Guid.NewGuid().ToString("N"));
        var database = new IdmDb(Path.Combine(directory, "idm.sqlite"));
        try
        {
            new CategorySeeder(database, directory).Seed();
            var empty = new AppSettings([], [], [], quota: null, AppTheme.Light, silentMode: false);
            using var handler = new GetSettingsHandler(new MemorySettingsStore(empty), database);
            var reply = handler.Handle();

            Assert.Contains("pdf", reply.CaptureExtensions);
            Assert.Contains("zip", reply.CaptureExtensions);
            Assert.Contains("mp4", reply.CaptureExtensions);
            Assert.Equal("Ctrl", reply.ForceKey);
            Assert.Equal("Alt", reply.PreventKey);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact(Timeout = 5_000)]
    public async Task DoesNotOpenANetworkConnection()
    {
        var settings = new AppSettings(
            ["zip", "mkv"],
            ["*.example.com"],
            [],
            quota: null,
            AppTheme.Light,
            silentMode: false,
            forceCaptureKey: "Shift",
            preventCaptureKey: "Meta");
        using var handler = new GetSettingsHandler(new MemorySettingsStore(settings));
        var host = new NativeHost(
            (_, _) => throw new InvalidOperationException("GetSettings must not send a pipe command."),
            getSettings: handler);

        using var input = Frame(
            """{"command":"GetSettings","url":"https://example.com/a.bin"}""");
        using var output = new MemoryStream();
        await host.RunAsync(input, output);

        var raw = output.ToArray();
        var length = BinaryPrimitives.ReadInt32LittleEndian(raw);
        using var document = JsonDocument.Parse(raw.AsMemory(4, length));
        var root = document.RootElement;

        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.False(root.TryGetProperty("error", out _));
        Assert.Equal("Shift", root.GetProperty("forceKey").GetString());
        Assert.Equal("Meta", root.GetProperty("preventKey").GetString());
        Assert.Equal("zip", root.GetProperty("captureExtensions")[0].GetString());
        Assert.Equal("mkv", root.GetProperty("captureExtensions")[1].GetString());
        Assert.Equal("*.example.com", root.GetProperty("siteExceptions")[0].GetString());
        Assert.DoesNotContain("AddDownload", Encoding.UTF8.GetString(raw), StringComparison.Ordinal);

        var source = File.ReadAllText(Path.Combine(FindHostProject(), "GetSettingsHandler.cs"));
        foreach (var token in new[]
        {
            "HttpClient",
            "HttpRequestMessage",
            "SocketsHttpHandler",
            "WebRequest",
            "WebClient",
            "TcpClient",
        })
        {
            Assert.DoesNotContain(token, source, StringComparison.Ordinal);
        }
    }

    private static MemoryStream Frame(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        return new MemoryStream(frame, writable: false);
    }

    private static string FindHostProject()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var current = new DirectoryInfo(start);
            while (current is not null)
            {
                var direct = Path.Combine(current.FullName, "Idm.Host", "Idm.Host.csproj");
                if (File.Exists(direct))
                {
                    return Path.Combine(current.FullName, "Idm.Host");
                }

                var nested = Path.Combine(current.FullName, "src", "Idm.Host", "Idm.Host.csproj");
                if (File.Exists(nested))
                {
                    return Path.Combine(current.FullName, "src", "Idm.Host");
                }

                current = current.Parent;
            }
        }

        throw new InvalidOperationException("Idm.Host sources were not found.");
    }

    private sealed class MemorySettingsStore : ISettingsStore
    {
        public MemorySettingsStore(AppSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            Settings = settings;
        }

        public AppSettings Settings { get; }

        public AppSettings Load() => Settings;

        public void Save(AppSettings settings)
            => throw new InvalidOperationException("GetSettings only reads settings.");
    }
}
