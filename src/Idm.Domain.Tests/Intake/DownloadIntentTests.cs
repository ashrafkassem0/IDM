using System.Diagnostics;
using System.Reflection;
using System.Text;
using Idm.Domain.Intake;
using Xunit;

namespace Idm.Domain.Tests.Intake;

public class DownloadIntentTests
{
    [Fact]
    public void ConstructionStoresTextWithoutNetworkOrFiles()
    {
        var intent = new DownloadIntent(
            "https://example.com/file.bin",
            IntentSource.Manual,
            referrer: "https://example.com/page",
            userAgent: "TestAgent/1.0",
            suggestedFileName: "file.bin",
            cookieHeader: "session=stored",
            proxyId: "proxy-1");

        Assert.Equal("https://example.com/file.bin", intent.Url);
        Assert.Equal(IntentSource.Manual, intent.Source);
        Assert.Equal("https://example.com/page", intent.Referrer);
        Assert.Equal("TestAgent/1.0", intent.UserAgent);
        Assert.Equal("file.bin", intent.SuggestedFileName);
        Assert.Equal("session=stored", intent.CookieHeader);
        Assert.Equal("proxy-1", intent.ProxyId);

        var bare = new DownloadIntent("https://example.com/a.bin", IntentSource.CommandLine);
        Assert.Equal("https://example.com/a.bin", bare.Url);
        Assert.Equal(IntentSource.CommandLine, bare.Source);
        Assert.Null(bare.Referrer);
        Assert.Null(bare.UserAgent);
        Assert.Null(bare.SuggestedFileName);
        Assert.Null(bare.CookieHeader);
        Assert.Null(bare.ProxyId);
        Assert.NotNull(bare.ToString());
    }

    [Fact]
    public void IntentSourceListsEachIntakeOrigin()
    {
        Assert.Equal(
            [
                nameof(IntentSource.Manual),
                nameof(IntentSource.BrowserClick),
                nameof(IntentSource.ContextMenu),
                nameof(IntentSource.Selection),
                nameof(IntentSource.Clipboard),
                nameof(IntentSource.DragDrop),
                nameof(IntentSource.CommandLine),
                nameof(IntentSource.Batch),
                nameof(IntentSource.Grabber),
                nameof(IntentSource.VideoPanel),
            ],
            Enum.GetNames<IntentSource>());
    }

    [Fact]
    public void EveryIntentSourceValueCanBeStoredOnADownloadIntent()
    {
        foreach (var source in Enum.GetValues<IntentSource>())
        {
            var intent = new DownloadIntent("https://example.com/file.bin", source);

            Assert.Equal(source, intent.Source);
            Assert.Equal("https://example.com/file.bin", intent.Url);
        }
    }

    [Fact]
    public void DiagnosticTextOmitsCookieHeader()
    {
        const string sentinel = "session=COOKIE_SENTINEL_8c1f0a7e4b2d49a6";

        var intent = new DownloadIntent(
            "https://example.com/secret.bin",
            IntentSource.Clipboard,
            referrer: "https://example.com/referrer-page",
            userAgent: "Agent/2.0",
            suggestedFileName: "secret.bin",
            cookieHeader: sentinel,
            proxyId: "proxy-9");

        Assert.Equal(sentinel, intent.CookieHeader);

        var diagnostic = AggregateDiagnosticText(intent);

        Assert.DoesNotContain(sentinel, intent.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(sentinel, diagnostic, StringComparison.Ordinal);
        Assert.Contains("https://example.com/referrer-page", diagnostic, StringComparison.Ordinal);
        Assert.Contains("Agent/2.0", diagnostic, StringComparison.Ordinal);

        var browsable = typeof(DownloadIntent)
            .GetProperty(nameof(DownloadIntent.CookieHeader))!
            .GetCustomAttribute<DebuggerBrowsableAttribute>();
        Assert.NotNull(browsable);
        Assert.Equal(DebuggerBrowsableState.Never, browsable.State);

        var display = typeof(DownloadIntent).GetCustomAttribute<DebuggerDisplayAttribute>();
        Assert.NotNull(display);
        Assert.DoesNotContain(sentinel, display.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(DownloadIntent.CookieHeader), display.Value, StringComparison.Ordinal);
    }

    private static string AggregateDiagnosticText(DownloadIntent intent)
    {
        var builder = new StringBuilder();
        const BindingFlags flags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        foreach (var method in typeof(DownloadIntent).GetMethods(flags))
        {
            if (method.Name == "get_" + nameof(DownloadIntent.CookieHeader))
            {
                continue;
            }

            if (method.ReturnType != typeof(string) || method.GetParameters().Length != 0)
            {
                continue;
            }

            if (method.Invoke(intent, null) is string text)
            {
                builder.AppendLine(text);
            }
        }

        foreach (var method in typeof(DownloadIntent).GetMethods(flags))
        {
            if (method.Name != "PrintMembers" || method.ReturnType != typeof(bool))
            {
                continue;
            }

            var parameters = method.GetParameters();
            if (parameters.Length != 1 || parameters[0].ParameterType != typeof(StringBuilder))
            {
                continue;
            }

            var printed = new StringBuilder();
            method.Invoke(intent, [printed]);
            builder.AppendLine(printed.ToString());
        }

        var display = typeof(DownloadIntent).GetCustomAttribute<DebuggerDisplayAttribute>();
        if (display is not null)
        {
            builder.AppendLine(display.Value);
        }

        return builder.ToString();
    }
}
