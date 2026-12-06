using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Idm.Domain.Intake;
using Xunit;

namespace Idm.Host.Tests;

public class BrowserIntentMapperTests
{
    [Fact]
    public void FirefoxAndChromiumSamplesUseTheSameKeys()
    {
        var chromium = ReadFixture("chromium-intent.json");
        var firefox = ReadFixture("firefox-intent.json");
        string[] keys =
        [
            "url",
            "source",
            "referrer",
            "userAgent",
            "suggestedFileName",
            "cookieHeader",
        ];

        Assert.Equal(keys, PropertyNames(chromium));
        Assert.Equal(keys, PropertyNames(firefox));

        var chromiumIntent = MapBothWays(chromium);
        var firefoxIntent = MapBothWays(firefox);

        Assert.Equal("https://example.com/a.zip", chromiumIntent.Url);
        Assert.Equal(IntentSource.BrowserClick, chromiumIntent.Source);
        Assert.Equal("https://example.com/page", chromiumIntent.Referrer);
        Assert.Equal("Mozilla/5.0 Chrome/131.0.0.0", chromiumIntent.UserAgent);
        Assert.Equal("a.zip", chromiumIntent.SuggestedFileName);
        Assert.Equal("session=chrome", chromiumIntent.CookieHeader);
        Assert.DoesNotContain("session=chrome", chromiumIntent.ToString(), StringComparison.Ordinal);

        Assert.Equal("https://example.com/a.zip", firefoxIntent.Url);
        Assert.Equal(IntentSource.ContextMenu, firefoxIntent.Source);
        Assert.Equal("https://example.com/page", firefoxIntent.Referrer);
        Assert.Equal("Mozilla/5.0 Firefox/128.0", firefoxIntent.UserAgent);
        Assert.Equal("a.zip", firefoxIntent.SuggestedFileName);
        Assert.Equal("session=firefox", firefoxIntent.CookieHeader);
        Assert.DoesNotContain("session=firefox", firefoxIntent.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void MessageWithoutACookieFieldMaps()
    {
        var json = ReadFixture("intent-without-cookie.json");
        Assert.DoesNotContain("cookie", json, StringComparison.OrdinalIgnoreCase);

        var intent = MapBothWays(json);
        Assert.Equal("https://example.com/a.zip", intent.Url);
        Assert.Equal(IntentSource.BrowserClick, intent.Source);
        Assert.Equal("https://example.com/page", intent.Referrer);
        Assert.Equal("Mozilla/5.0", intent.UserAgent);
        Assert.Equal("a.zip", intent.SuggestedFileName);
        Assert.Null(intent.CookieHeader);
    }

    [Fact]
    public void MissingUrlIsRejected()
    {
        var missing = BrowserIntentMapper.Map(ReadFixture("missing-url.json"));
        Assert.False(missing.Succeeded);
        Assert.Null(missing.Intent);
        Assert.Equal(BrowserIntentMapper.MissingUrlError, missing.Error);

        var blank = BrowserIntentMapper.Map("""{"url":"   ","source":"BrowserClick"}""");
        Assert.False(blank.Succeeded);
        Assert.Equal(BrowserIntentMapper.MissingUrlError, blank.Error);
    }

    [Fact]
    public void UnknownSourceIsRejected()
    {
        var mapped = BrowserIntentMapper.Map(ReadFixture("unknown-source.json"));
        Assert.False(mapped.Succeeded);
        Assert.Null(mapped.Intent);
        Assert.Equal(BrowserIntentMapper.UnknownSourceError, mapped.Error);
    }

    [Fact]
    public void SelectionOmitsTheCookieHeader()
    {
        var json = ReadFixture("selection-with-cookie-header.json");
        var intent = MapBothWays(json);
        Assert.Equal(IntentSource.Selection, intent.Source);
        Assert.Equal("https://example.com/a.zip", intent.Url);
        Assert.Null(intent.CookieHeader);
        Assert.DoesNotContain("session=should-not-attach", intent.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void CookieJarDoesNotFailTheMessage()
    {
        var json = ReadFixture("cookie-jar.json");
        using (var document = JsonDocument.Parse(json))
        {
            Assert.Equal(JsonValueKind.Object, document.RootElement.GetProperty("cookie").ValueKind);
        }

        var intent = MapBothWays(json);
        Assert.Equal(IntentSource.BrowserClick, intent.Source);
        Assert.Equal("https://example.com/a.zip", intent.Url);
        Assert.Null(intent.CookieHeader);
        Assert.DoesNotContain("keep", intent.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(KnownSources))]
    public void EveryKnownSourceMapsWhenTheCookieFieldIsAbsent(string source)
    {
        var json = $$"""
            {"url":"https://example.com/a.zip","source":"{{source}}","referrer":"https://example.com/page","userAgent":"Mozilla/5.0","suggestedFileName":"a.zip"}
            """;
        Assert.DoesNotContain("cookie", json, StringComparison.OrdinalIgnoreCase);

        var intent = MapBothWays(json);
        Assert.Equal(source, intent.Source.ToString());
        Assert.Null(intent.CookieHeader);
    }

    public static IEnumerable<object[]> KnownSources()
    {
        foreach (var name in Enum.GetNames<IntentSource>())
        {
            yield return new object[] { name };
        }
    }

    private static DownloadIntent MapBothWays(string json)
    {
        var fromText = BrowserIntentMapper.Map(json);
        Assert.True(fromText.Succeeded, fromText.Error);
        Assert.NotNull(fromText.Intent);

        using var input = Frame(json);
        var read = NativeMessageFraming.Read(input);
        Assert.True(read.Succeeded, read.Error);
        Assert.NotNull(read.Message);

        var fromMessage = BrowserIntentMapper.Map(read.Message);
        Assert.True(fromMessage.Succeeded, fromMessage.Error);
        Assert.Equal(fromText.Intent, fromMessage.Intent);
        return fromText.Intent;
    }

    private static List<string> PropertyNames(string json)
    {
        using var document = JsonDocument.Parse(json);
        var names = new List<string>();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            names.Add(property.Name);
        }

        return names;
    }

    private static string ReadFixture(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
        Assert.True(File.Exists(path), path);
        return File.ReadAllText(path);
    }

    private static MemoryStream Frame(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        return new MemoryStream(frame, writable: false);
    }
}
