using System.Reflection;
using Idm.Application.Network;
using Idm.Domain.Settings;
using Xunit;

namespace Idm.Application.Tests.Network;

public class ProxyResolverTests
{
    [Fact]
    public void AddressOnTheBypassListIgnoresTheIntentProxy()
    {
        var settings = Settings(
            proxyBypass: ["HTTPS://cdn.example.com/file.zip"],
            proxyScript: "http://127.0.0.1/proxy.pac",
            systemProxy: "http=127.0.0.1:8080",
            schemeProxies: [new SchemeProxy("https", "manual.proxy:9")]);

        var listed = ProxyResolver.Resolve(
            "https://cdn.example.com/file.zip",
            settings,
            useIntentProxy: true,
            intentProxy: "browser.proxy:8888");
        var otherPath = ProxyResolver.Resolve(
            "https://cdn.example.com/other.bin",
            settings,
            useIntentProxy: true,
            intentProxy: "browser.proxy:8888");

        Assert.Equal(ProxyRoute.Direct, listed);
        Assert.Equal(ProxyRouteKind.Direct, listed.Kind);
        Assert.Null(listed.Proxy);
        Assert.Equal(ProxyRouteKind.Intent, otherPath.Kind);
        Assert.Equal("browser.proxy:8888", otherPath.Proxy);
    }

    [Fact]
    public void HostPatternOnTheBypassListIgnoresTheIntentProxy()
    {
        var settings = Settings(
            proxyBypass: ["*.Example.COM"],
            schemeProxies: [new SchemeProxy("https", "manual.proxy:9")]);

        var matched = ProxyResolver.Resolve(
            "https://CDN.example.com/a.bin",
            settings,
            useIntentProxy: true,
            intentProxy: "browser.proxy:8888");
        var otherHost = ProxyResolver.Resolve(
            "https://cdn.example.com.evil.test/a.bin",
            settings,
            useIntentProxy: true,
            intentProxy: "browser.proxy:8888");

        Assert.Equal(ProxyRouteKind.Direct, matched.Kind);
        Assert.Null(matched.Proxy);
        Assert.Equal(ProxyRouteKind.Intent, otherHost.Kind);
        Assert.Equal("browser.proxy:8888", otherHost.Proxy);
    }

    [Fact]
    public void MissingProxySettingsResolveDirect()
    {
        var settings = new AppSettings([], [], [], quota: null, AppTheme.Light, silentMode: false);

        var route = ProxyResolver.Resolve("https://files.example/a.bin", settings);

        Assert.Equal(ProxyRoute.Direct, route);
        Assert.Equal(ProxyRouteKind.Direct, route.Kind);
        Assert.Null(route.Proxy);
        Assert.Empty(settings.ProxyBypass);
        Assert.Equal(string.Empty, settings.ProxyScript);
        Assert.Equal(string.Empty, settings.SystemProxy);
        Assert.Empty(settings.SchemeProxies);

        var blanks = Settings(proxyScript: " ", systemProxy: " \t");
        Assert.Equal(string.Empty, blanks.ProxyScript);
        Assert.Equal(string.Empty, blanks.SystemProxy);
        Assert.Equal(ProxyRouteKind.Direct, ProxyResolver.Resolve("ftp://files.example/a.bin", blanks).Kind);
    }

    [Fact]
    public void IntentProxyIsUsedForThatCallOnly()
    {
        var settings = Settings(
            proxyScript: "http://127.0.0.1/proxy.pac",
            systemProxy: "http=10.0.0.1:8080",
            schemeProxies: [new SchemeProxy("https", "manual.proxy:9")]);

        var asked = ProxyResolver.Resolve(
            "https://files.example/a.bin",
            settings,
            useIntentProxy: true,
            intentProxy: "  browser.proxy:8888  ");
        var next = ProxyResolver.Resolve("https://files.example/a.bin", settings);

        Assert.Equal(ProxyRouteKind.Intent, asked.Kind);
        Assert.Equal("browser.proxy:8888", asked.Proxy);
        Assert.Equal(ProxyRouteKind.Script, next.Kind);
        Assert.Equal("http://127.0.0.1/proxy.pac", next.Proxy);
        Assert.Equal("http://127.0.0.1/proxy.pac", settings.ProxyScript);
    }

    [Fact]
    public void AskedIntentWithoutAProxyStaysDirect()
    {
        var settings = Settings(
            proxyScript: "http://127.0.0.1/proxy.pac",
            schemeProxies: [new SchemeProxy("https", "manual.proxy:9")]);

        var route = ProxyResolver.Resolve(
            "https://files.example/a.bin",
            settings,
            useIntentProxy: true,
            intentProxy: " ");

        Assert.Equal(ProxyRoute.Direct, route);
        Assert.Null(route.Proxy);
    }

    [Fact]
    public void ScriptPrecedesTheCopiedSystemProxy()
    {
        var settings = Settings(
            proxyScript: " http://127.0.0.1/proxy.pac ",
            systemProxy: "http=10.0.0.1:8080",
            schemeProxies: [new SchemeProxy("https", "manual.proxy:9")]);

        var route = ProxyResolver.Resolve("https://files.example/a.bin", settings);

        Assert.Equal(ProxyRouteKind.Script, route.Kind);
        Assert.Equal("http://127.0.0.1/proxy.pac", route.Proxy);
    }

    [Fact]
    public void CopiedSystemProxyPrecedesTheManualProxy()
    {
        const string copied = "http=10.0.0.1:8080;https=10.0.0.1:8443";
        var settings = Settings(
            systemProxy: copied,
            schemeProxies: [new SchemeProxy("https", "manual.proxy:9")]);

        var route = ProxyResolver.Resolve("https://files.example/a.bin", settings);

        Assert.Equal(ProxyRouteKind.System, route.Kind);
        Assert.Equal(copied, route.Proxy);
    }

    [Fact]
    public void ManualProxyFollowsTheAddressScheme()
    {
        var settings = Settings(schemeProxies:
        [
            new SchemeProxy("http", "http.proxy:8080"),
            new SchemeProxy("HTTPS", "https.proxy:8443"),
            new SchemeProxy("ftp", "ftp.proxy:2121"),
            new SchemeProxy("https", "second.proxy:1"),
        ]);

        var https = ProxyResolver.Resolve("https://files.example/a.bin", settings);
        var ftp = ProxyResolver.Resolve("ftp://files.example/readme.txt", settings);
        var http = ProxyResolver.Resolve("http://files.example/a.bin", settings);
        var noScheme = ProxyResolver.Resolve("files.example/a.bin", settings);

        Assert.Equal(ProxyRouteKind.Manual, https.Kind);
        Assert.Equal("https.proxy:8443", https.Proxy);
        Assert.Equal(ProxyRouteKind.Manual, ftp.Kind);
        Assert.Equal("ftp.proxy:2121", ftp.Proxy);
        Assert.Equal("http.proxy:8080", http.Proxy);
        Assert.Equal(ProxyRouteKind.Direct, noScheme.Kind);
    }

    [Fact]
    public void BlankAddressThrows()
    {
        var settings = Settings();

        Assert.Throws<ArgumentException>(() => ProxyResolver.Resolve(" ", settings));
        Assert.Throws<ArgumentNullException>(() => ProxyResolver.Resolve(null!, settings));
    }

    [Fact]
    public void RouteTextOmitsProxyCredentials()
    {
        const string secret = "SECRET_PROXY_PASSWORD";
        var route = ProxyResolver.Resolve(
            "https://files.example/a.bin",
            Settings(),
            useIntentProxy: true,
            intentProxy: "http://ada:" + secret + "@127.0.0.1:8888");

        Assert.Equal("http://ada:" + secret + "@127.0.0.1:8888", route.Proxy);
        Assert.Contains("127.0.0.1:8888", route.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, route.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ResolverDoesNotOpenASocket()
    {
        var folder = FindNetworkFolder();
        foreach (var file in Directory.EnumerateFiles(folder, "*.cs"))
        {
            var source = File.ReadAllText(file);
            foreach (var token in new[]
            {
                "HttpClient",
                "HttpRequestMessage",
                "SocketsHttpHandler",
                "HttpWebRequest",
                "WebRequest",
                "WebClient",
                "WebProxy",
                "TcpClient",
                "UdpClient",
                "WinHttp",
                "Dns.",
                "new Socket",
                "Socket(",
            })
            {
                Assert.DoesNotContain(token, source, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void RouteDoesNotStoreAPassword()
    {
        AssertNoPasswordMember(typeof(ProxyRoute));
        AssertNoPasswordMember(typeof(ProxyResolver));
        AssertNoPasswordMember(typeof(SchemeProxy));
        AssertNoPasswordMember(typeof(AppSettings));
    }

    private static AppSettings Settings(
        IReadOnlyList<string>? proxyBypass = null,
        string? proxyScript = null,
        string? systemProxy = null,
        IReadOnlyList<SchemeProxy>? schemeProxies = null)
        => new(
            [],
            [],
            [],
            quota: null,
            AppTheme.Light,
            silentMode: false,
            proxyBypass: proxyBypass,
            proxyScript: proxyScript,
            systemProxy: systemProxy,
            schemeProxies: schemeProxies);

    private static void AssertNoPasswordMember(Type type)
    {
        const BindingFlags flags =
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        foreach (var property in type.GetProperties(flags))
        {
            Assert.DoesNotContain("password", property.Name, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var constructor in type.GetConstructors(flags))
        {
            foreach (var parameter in constructor.GetParameters())
            {
                Assert.DoesNotContain("password", parameter.Name ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            }
        }

        foreach (var method in type.GetMethods(flags))
        {
            foreach (var parameter in method.GetParameters())
            {
                Assert.DoesNotContain("password", parameter.Name ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private static string FindNetworkFolder()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var current = new DirectoryInfo(start);
            while (current is not null)
            {
                var direct = Path.Combine(current.FullName, "Idm.Application", "Network");
                if (Directory.Exists(direct) && File.Exists(Path.Combine(direct, "ProxyResolver.cs")))
                {
                    return direct;
                }

                var nested = Path.Combine(current.FullName, "src", "Idm.Application", "Network");
                if (Directory.Exists(nested) && File.Exists(Path.Combine(nested, "ProxyResolver.cs")))
                {
                    return nested;
                }

                current = current.Parent;
            }
        }

        throw new InvalidOperationException("ProxyResolver sources were not found.");
    }
}
