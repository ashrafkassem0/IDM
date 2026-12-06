using System.Reflection;
using Idm.Domain.Categories;
using Idm.Domain.Grabber;
using Idm.Domain.Queues;
using Idm.Domain.Settings;
using Xunit;

namespace Idm.Domain.Tests.DataShapes;

public class DomainShapeTests
{
    [Fact]
    public void ConstructingTheseTypesDoesNotWriteAFile()
    {
        var outputBefore = Directory.GetFiles(AppContext.BaseDirectory);

        ConstructSamples();

        Assert.Equal(outputBefore, Directory.GetFiles(AppContext.BaseDirectory));
        AssertDomainSourcesDoNotUseDiskOrNetwork();
    }

    [Fact]
    public void CategoryGrabberAndSettingsStoreTheirFields()
    {
        var extensions = new List<string> { "zip", "rar" };
        var category = new Category(
            Guid.Parse("11111111-2222-3333-4444-555555555555"),
            "Compressed",
            extensions,
            @"D:\Downloads\Compressed",
            rememberLastFolder: true,
            siteMask: "*.example.com");
        extensions.Add("7z");
        extensions[0] = "exe";

        Assert.Equal(Guid.Parse("11111111-2222-3333-4444-555555555555"), category.Id);
        Assert.Equal("Compressed", category.Name);
        Assert.Equal(["zip", "rar"], category.Extensions);
        Assert.Equal("*.example.com", category.SiteMask);
        Assert.Equal(@"D:\Downloads\Compressed", category.Folder);
        Assert.True(category.RememberLastFolder);

        var bare = new Category(Guid.NewGuid(), "General", ["bin"], @"D:\Downloads", rememberLastFolder: false);
        Assert.Null(bare.SiteMask);
        Assert.False(bare.RememberLastFolder);

        var login = new GrabberLogin("ada", "vault-login-1");
        var exitPages = new List<string> { "https://example.com/logout" };
        var pageFilters = new List<string> { "*/docs/*" };
        var fileFilters = new List<string> { "*.pdf", "image*.jpg" };
        var start = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
        var stop = new DateTimeOffset(2026, 12, 3, 17, 0, 0, TimeSpan.Zero);
        var project = new GrabberProject(
            Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            "Docs mirror",
            "Offline copy",
            "https://example.com/start",
            exitPages,
            GrabberSaveMode.RelativeTree,
            convertLinks: true,
            overwriteExisting: false,
            pageFilters,
            fileFilters,
            currentSiteDepth: 2,
            otherSitesDepth: 0,
            login: login,
            template: "Site mirror",
            startAt: start,
            stopAt: stop,
            runState: GrabberRunState.OpenAndStopped,
            minimumFileBytes: 128,
            maximumFileBytes: 4096);
        exitPages.Clear();
        pageFilters.Clear();
        fileFilters.Clear();

        Assert.Equal("Docs mirror", project.Name);
        Assert.Equal("Offline copy", project.Description);
        Assert.Equal("https://example.com/start", project.StartPage);
        Assert.NotNull(project.Login);
        Assert.Equal("ada", project.Login.UserName);
        Assert.Equal("vault-login-1", project.Login.SecretRefId);
        Assert.Equal(["https://example.com/logout"], project.ExitPages);
        Assert.Equal("Site mirror", project.Template);
        Assert.Equal(GrabberSaveMode.RelativeTree, project.SaveMode);
        Assert.True(project.ConvertLinks);
        Assert.False(project.OverwriteExisting);
        Assert.Equal(["*/docs/*"], project.PageFilters);
        Assert.Equal(["*.pdf", "image*.jpg"], project.FileFilters);
        Assert.Equal(128, project.MinimumFileBytes);
        Assert.Equal(4096, project.MaximumFileBytes);
        Assert.Equal(2, project.CurrentSiteDepth);
        Assert.Equal(0, project.OtherSitesDepth);
        Assert.False(project.ExploreJavaScript);
        Assert.Equal(start, project.StartAt);
        Assert.Equal(stop, project.StopAt);
        Assert.Equal(GrabberRunState.OpenAndStopped, project.RunState);

        var limits = new List<HostConnectionLimit> { new("cdn.example", 2) };
        var quota = new Quota(40L * 1024 * 1024, TimeSpan.FromHours(1));
        var settings = new AppSettings(
            ["pdf", "zip"],
            ["*.example.com"],
            limits,
            quota,
            AppTheme.Dark,
            silentMode: true);
        limits.Clear();

        Assert.Equal(["pdf", "zip"], settings.CaptureExtensions);
        Assert.Equal(["*.example.com"], settings.SiteExceptions);
        var limit = Assert.Single(settings.ConnectionExceptions);
        Assert.Equal("cdn.example", limit.Host);
        Assert.Equal(2, limit.MaxConnections);
        Assert.NotNull(settings.Quota);
        Assert.Equal(40L * 1024 * 1024, settings.Quota.AmountBytes);
        Assert.Equal(TimeSpan.FromHours(1), settings.Quota.Window);
        Assert.Equal(AppTheme.Dark, settings.Theme);
        Assert.True(settings.SilentMode);
        Assert.Equal(string.Empty, settings.CompletionSoundPath);
        Assert.Equal(string.Empty, settings.FailureSoundPath);
        Assert.Equal(string.Empty, settings.AntivirusExecutablePath);
        Assert.Equal(string.Empty, settings.AntivirusArgumentTemplate);
        Assert.Equal(AppSettings.DefaultForceCaptureKey, settings.ForceCaptureKey);
        Assert.Equal("Ctrl", settings.ForceCaptureKey);
        Assert.Equal(AppSettings.DefaultPreventCaptureKey, settings.PreventCaptureKey);
        Assert.Equal("Alt", settings.PreventCaptureKey);

        var unlimited = new AppSettings([], ["localhost"], [], quota: null, AppTheme.Light, silentMode: false);
        Assert.Null(unlimited.Quota);
        Assert.Empty(unlimited.CaptureExtensions);
        Assert.Equal(AppTheme.Light, unlimited.Theme);
        Assert.False(unlimited.SilentMode);
        Assert.Equal("Ctrl", unlimited.ForceCaptureKey);
        Assert.Equal("Alt", unlimited.PreventCaptureKey);

        var changedKeys = new AppSettings(
            ["zip"],
            ["skip.example"],
            [],
            quota: null,
            AppTheme.Light,
            silentMode: false,
            forceCaptureKey: " Shift ",
            preventCaptureKey: " ");
        Assert.Equal("Shift", changedKeys.ForceCaptureKey);
        Assert.Equal(AppSettings.DefaultPreventCaptureKey, changedKeys.PreventCaptureKey);
        Assert.Empty(unlimited.ProxyBypass);
        Assert.Equal(string.Empty, unlimited.ProxyScript);
        Assert.Equal(string.Empty, unlimited.SystemProxy);
        Assert.Empty(unlimited.SchemeProxies);
    }

    [Fact]
    public void ProxySettingsStoreTheRouteInputs()
    {
        var proxies = new List<SchemeProxy> { new(" HTTPS ", " 127.0.0.1:8443 ") };
        var settings = new AppSettings(
            [],
            [],
            [],
            quota: null,
            AppTheme.Light,
            silentMode: false,
            proxyBypass: ["localhost", "*.example.com"],
            proxyScript: " http://127.0.0.1/proxy.pac ",
            systemProxy: " http=127.0.0.1:8080 ",
            schemeProxies: proxies,
            antivirusExecutablePath: @" C:\Tools\scan.exe ",
            antivirusArgumentTemplate: " [File] /quiet ");
        proxies.Clear();

        Assert.Equal(["localhost", "*.example.com"], settings.ProxyBypass);
        Assert.Equal("http://127.0.0.1/proxy.pac", settings.ProxyScript);
        Assert.Equal("http=127.0.0.1:8080", settings.SystemProxy);
        var scheme = Assert.Single(settings.SchemeProxies);
        Assert.Equal("HTTPS", scheme.Scheme);
        Assert.Equal("127.0.0.1:8443", scheme.Address);

        var kept = settings.WithUserTemplate(new ProjectTemplate(
            "Route",
            ["*"],
            ["*.bin"],
            currentSiteDepth: 1,
            otherSitesDepth: 0,
            convertLinks: false));
        Assert.Equal(["localhost", "*.example.com"], kept.ProxyBypass);
        Assert.Equal(settings.ProxyScript, kept.ProxyScript);
        Assert.Equal(settings.SystemProxy, kept.SystemProxy);
        Assert.Equal(settings.SchemeProxies, kept.SchemeProxies);
        Assert.Equal(@"C:\Tools\scan.exe", kept.AntivirusExecutablePath);
        Assert.Equal("[File] /quiet", kept.AntivirusArgumentTemplate);

        Assert.Throws<ArgumentException>(() => new SchemeProxy(" ", "127.0.0.1:80"));
        Assert.Throws<ArgumentException>(() => new SchemeProxy("https", " "));
    }

    [Fact]
    public void GrabberLoginDoesNotStoreAPassword()
    {
        var login = new GrabberLogin("ada");
        Assert.Equal("ada", login.UserName);
        Assert.Null(login.SecretRefId);

        foreach (var type in typeof(GrabberProject).Assembly.GetTypes())
        {
            if (type.Namespace != typeof(GrabberProject).Namespace)
            {
                continue;
            }

            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Assert.DoesNotContain("password", property.Name, StringComparison.OrdinalIgnoreCase);
            }

            foreach (var constructor in type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                foreach (var parameter in constructor.GetParameters())
                {
                    Assert.DoesNotContain("password", parameter.Name, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    private static void ConstructSamples()
    {
        _ = new Category(Guid.NewGuid(), "General", ["bin"], @"D:\Downloads", rememberLastFolder: false);

        _ = DownloadQueue.Main(Guid.NewGuid(), "Main", parallelFiles: 2);
        _ = DownloadQueue.Additional(Guid.NewGuid(), "Extra", QueueMode.Download, parallelFiles: 1);
        _ = DownloadQueue.Additional(Guid.NewGuid(), "Mirror", QueueMode.Sync, parallelFiles: 1, everyMinutes: 15);

        _ = new GrabberProject(
            Guid.NewGuid(),
            "Pictures",
            "",
            "example.com/gallery",
            ["https://example.com/logout"],
            GrabberSaveMode.ByCategory,
            convertLinks: false,
            overwriteExisting: true,
            pageFilters: ["*"],
            fileFilters: ["*.png"],
            currentSiteDepth: 1,
            otherSitesDepth: 0,
            login: new GrabberLogin("ada", "vault-1"),
            template: "All pictures",
            startAt: null,
            stopAt: null,
            runState: GrabberRunState.Closed);

        _ = new AppSettings(
            ["exe", "msi"],
            ["*.local"],
            [new HostConnectionLimit("slow.example", 1)],
            new Quota(150L * 1024 * 1024, TimeSpan.FromHours(4)),
            AppTheme.Light,
            silentMode: false);

        _ = new AppSettings(["zip"], ["skip.example"], [], quota: null, AppTheme.Dark, silentMode: true);
    }

    private static void AssertDomainSourcesDoNotUseDiskOrNetwork()
    {
        var domainRoot = FindDomainRoot();
        var forbidden = new[]
        {
            "System.IO",
            "System.Net",
            "HttpClient",
            "Sqlite",
            "File.",
            "Directory.",
            "FileStream",
            "StreamWriter",
            "StreamReader",
        };

        foreach (var file in Directory.EnumerateFiles(domainRoot, "*.cs", SearchOption.AllDirectories))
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

    private static string FindDomainRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var current = new DirectoryInfo(start);
            while (current is not null)
            {
                var direct = Path.Combine(current.FullName, "Idm.Domain", "Idm.Domain.csproj");
                if (File.Exists(direct))
                {
                    return Path.Combine(current.FullName, "Idm.Domain");
                }

                var nested = Path.Combine(current.FullName, "src", "Idm.Domain", "Idm.Domain.csproj");
                if (File.Exists(nested))
                {
                    return Path.Combine(current.FullName, "src", "Idm.Domain");
                }

                current = current.Parent;
            }
        }

        throw new InvalidOperationException("Idm.Domain sources were not found.");
    }
}
