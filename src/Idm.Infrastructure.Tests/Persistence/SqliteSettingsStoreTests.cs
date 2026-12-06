using System.Globalization;
using System.Text.Json;
using Idm.Application.Grabber;
using Idm.Application.Settings;
using Idm.Domain.Grabber;
using Idm.Domain.Settings;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.Infrastructure.Tests.Persistence;

public sealed class SqliteSettingsStoreTests : IDisposable
{
    private readonly string _directory;

    public SqliteSettingsStoreTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "idm-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void SaveConnectionExceptionsThenReopenReturnsTheSameList()
    {
        var path = DatabasePath();
        var settings = new AppSettings(
            ["mp4", "mkv"],
            ["*.example.com"],
            [
                new HostConnectionLimit("cdn.example", 2),
                new HostConnectionLimit("*.slow.test", 1),
            ],
            new Quota(40L * 1024 * 1024, TimeSpan.FromHours(1)),
            AppTheme.Dark,
            silentMode: true,
            TimeSpan.FromSeconds(45),
            globalConnectionLimit: 3,
            completionSoundPath: @"C:\Windows\Media\tada.wav",
            failureSoundPath: @"C:\Windows\Media\chord.wav",
            forceCaptureKey: "Shift",
            preventCaptureKey: "Meta",
            antivirusExecutablePath: @"C:\Tools\scan.exe",
            antivirusArgumentTemplate: "[File] /quiet");

        using (var db = new IdmDb(path))
        {
            ISettingsStore store = new SqliteSettingsStore(db);
            store.Save(settings);
        }

        using (var db = new IdmDb(path))
        {
            ISettingsStore store = new SqliteSettingsStore(db);
            var loaded = store.Load();

            Assert.Equal(settings.ConnectionExceptions, loaded.ConnectionExceptions);
            Assert.Equal(settings.CaptureExtensions, loaded.CaptureExtensions);
            Assert.Equal(settings.SiteExceptions, loaded.SiteExceptions);
            Assert.Equal(settings.Quota, loaded.Quota);
            Assert.Equal(settings.Theme, loaded.Theme);
            Assert.Equal(settings.SilentMode, loaded.SilentMode);
            Assert.Equal(settings.ConnectionTimeout, loaded.ConnectionTimeout);
            Assert.Equal(settings.GlobalConnectionLimit, loaded.GlobalConnectionLimit);
            Assert.Equal(settings.CompletionSoundPath, loaded.CompletionSoundPath);
            Assert.Equal(settings.FailureSoundPath, loaded.FailureSoundPath);
            Assert.Equal("Shift", loaded.ForceCaptureKey);
            Assert.Equal("Meta", loaded.PreventCaptureKey);
            Assert.Empty(loaded.UserTemplates);
            Assert.Empty(loaded.ProxyBypass);
            Assert.Equal(string.Empty, loaded.ProxyScript);
            Assert.Equal(string.Empty, loaded.SystemProxy);
            Assert.Empty(loaded.SchemeProxies);
            Assert.Equal(@"C:\Tools\scan.exe", loaded.AntivirusExecutablePath);
            Assert.Equal("[File] /quiet", loaded.AntivirusArgumentTemplate);

            Assert.Equal(
                [
                    SettingsKeys.AntivirusArguments,
                    SettingsKeys.AntivirusExecutable,
                    SettingsKeys.CaptureExtensions,
                    SettingsKeys.CompletionSound,
                    SettingsKeys.ConnectionExceptions,
                    SettingsKeys.ConnectionTimeout,
                    SettingsKeys.FailureSound,
                    SettingsKeys.ForceCaptureKey,
                    SettingsKeys.GlobalConnectionLimit,
                    SettingsKeys.PreventCaptureKey,
                    SettingsKeys.ProxyBypass,
                    SettingsKeys.ProxyScript,
                    SettingsKeys.Quota,
                    SettingsKeys.SchemeProxies,
                    SettingsKeys.SilentMode,
                    SettingsKeys.SitesNoAutoStart,
                    SettingsKeys.SystemProxy,
                    SettingsKeys.Theme,
                    SettingsKeys.UserProjectTemplates,
                ],
                ReadKeys(db));

            using var exceptions = JsonDocument.Parse(ReadValue(db, SettingsKeys.ConnectionExceptions));
            Assert.Equal(JsonValueKind.Array, exceptions.RootElement.ValueKind);
            Assert.Equal(2, exceptions.RootElement.GetArrayLength());

            using var theme = JsonDocument.Parse(ReadValue(db, SettingsKeys.Theme));
            Assert.Equal(nameof(AppTheme.Dark), theme.RootElement.GetString());
        }
    }

    [Fact]
    public void CorruptQuotaKeepsThemeAndLeavesOtherKeys()
    {
        var path = DatabasePath();
        const string corruptQuota = "{";
        const string themeJson = "\"Dark\"";
        const string silentJson = "true";
        const string extensionsJson = "[\"zip\",\"mkv\"]";

        using (var db = new IdmDb(path))
        {
            InsertValue(db, SettingsKeys.Theme, themeJson);
            InsertValue(db, SettingsKeys.Quota, corruptQuota);
            InsertValue(db, SettingsKeys.SilentMode, silentJson);
            InsertValue(db, SettingsKeys.CaptureExtensions, extensionsJson);
        }

        using (var db = new IdmDb(path))
        {
            var loaded = new SqliteSettingsStore(db).Load();

            Assert.Null(loaded.Quota);
            Assert.Equal(AppTheme.Dark, loaded.Theme);
            Assert.True(loaded.SilentMode);
            Assert.Equal(["zip", "mkv"], loaded.CaptureExtensions);
            Assert.Empty(loaded.SiteExceptions);
            Assert.Empty(loaded.ConnectionExceptions);
            Assert.Equal(AppSettings.DefaultConnectionTimeout, loaded.ConnectionTimeout);
            Assert.Equal(AppSettings.DefaultGlobalConnectionLimit, loaded.GlobalConnectionLimit);
            Assert.Equal(string.Empty, loaded.CompletionSoundPath);
            Assert.Equal(string.Empty, loaded.FailureSoundPath);
            Assert.Equal(AppSettings.DefaultForceCaptureKey, loaded.ForceCaptureKey);
            Assert.Equal(AppSettings.DefaultPreventCaptureKey, loaded.PreventCaptureKey);
            Assert.Empty(loaded.UserTemplates);
            Assert.Empty(loaded.ProxyBypass);
            Assert.Equal(string.Empty, loaded.ProxyScript);
            Assert.Equal(string.Empty, loaded.SystemProxy);
            Assert.Empty(loaded.SchemeProxies);
            Assert.Equal(string.Empty, loaded.AntivirusExecutablePath);
            Assert.Equal(string.Empty, loaded.AntivirusArgumentTemplate);

            Assert.Equal(themeJson, ReadValue(db, SettingsKeys.Theme));
            Assert.Equal(corruptQuota, ReadValue(db, SettingsKeys.Quota));
            Assert.Equal(silentJson, ReadValue(db, SettingsKeys.SilentMode));
            Assert.Equal(extensionsJson, ReadValue(db, SettingsKeys.CaptureExtensions));
            Assert.Equal(4, CountRows(db));
            Assert.False(HasKey(db, SettingsKeys.ConnectionTimeout));
            Assert.False(HasKey(db, SettingsKeys.GlobalConnectionLimit));
            Assert.False(HasKey(db, SettingsKeys.SitesNoAutoStart));
            Assert.False(HasKey(db, SettingsKeys.ConnectionExceptions));
        }
    }

    [Fact]
    public void CorruptConnectionExceptionDoesNotHideTheme()
    {
        var path = DatabasePath();
        const string themeJson = "\"Light\"";
        const string exceptionsJson = "[{\"host\":\"cdn.example\",\"maxConnections\":0}]";

        using (var db = new IdmDb(path))
        {
            InsertValue(db, SettingsKeys.Theme, themeJson);
            InsertValue(db, SettingsKeys.ConnectionExceptions, exceptionsJson);
        }

        using (var db = new IdmDb(path))
        {
            var loaded = new SqliteSettingsStore(db).Load();

            Assert.Empty(loaded.ConnectionExceptions);
            Assert.Equal(AppTheme.Light, loaded.Theme);
            Assert.Equal(string.Empty, loaded.CompletionSoundPath);
            Assert.Equal(string.Empty, loaded.FailureSoundPath);
            Assert.Equal(themeJson, ReadValue(db, SettingsKeys.Theme));
            Assert.Equal(exceptionsJson, ReadValue(db, SettingsKeys.ConnectionExceptions));
        }
    }

    [Fact]
    public void SaveProxySettingsThenReopenReturnsThem()
    {
        var path = DatabasePath();
        var settings = new AppSettings(
            [],
            [],
            [],
            quota: null,
            AppTheme.Light,
            silentMode: false,
            proxyBypass: ["localhost", "*.example.com"],
            proxyScript: "http://127.0.0.1/proxy.pac",
            systemProxy: "http=127.0.0.1:8080;https=127.0.0.1:8080",
            schemeProxies:
            [
                new SchemeProxy("https", "127.0.0.1:8443"),
                new SchemeProxy("ftp", "10.0.0.2:21"),
            ]);

        using (var db = new IdmDb(path))
        {
            ISettingsStore store = new SqliteSettingsStore(db);
            store.Save(settings);
        }

        using (var db = new IdmDb(path))
        {
            var loaded = new SqliteSettingsStore(db).Load();

            Assert.Equal(["localhost", "*.example.com"], loaded.ProxyBypass);
            Assert.Equal("http://127.0.0.1/proxy.pac", loaded.ProxyScript);
            Assert.Equal("http=127.0.0.1:8080;https=127.0.0.1:8080", loaded.SystemProxy);
            Assert.Equal(settings.SchemeProxies, loaded.SchemeProxies);
            Assert.Equal(AppTheme.Light, loaded.Theme);

            using var proxies = JsonDocument.Parse(ReadValue(db, SettingsKeys.SchemeProxies));
            Assert.Equal(JsonValueKind.Array, proxies.RootElement.ValueKind);
            Assert.Equal("https", proxies.RootElement[0].GetProperty("scheme").GetString());
            Assert.Equal("127.0.0.1:8443", proxies.RootElement[0].GetProperty("address").GetString());
            Assert.Equal("ftp", proxies.RootElement[1].GetProperty("scheme").GetString());

            using var system = JsonDocument.Parse(ReadValue(db, SettingsKeys.SystemProxy));
            Assert.Equal("http=127.0.0.1:8080;https=127.0.0.1:8080", system.RootElement.GetString());
        }
    }

    [Fact]
    public void CorruptProxyValuesStayEmptyAndLeaveTheme()
    {
        var path = DatabasePath();
        const string themeJson = "\"Dark\"";
        const string bypassJson = "{";
        const string scriptJson = "12";
        const string systemJson = "{";
        const string schemesJson = "[{\"scheme\":\" \",\"address\":\"127.0.0.1:80\"}]";

        using (var db = new IdmDb(path))
        {
            InsertValue(db, SettingsKeys.Theme, themeJson);
            InsertValue(db, SettingsKeys.ProxyBypass, bypassJson);
            InsertValue(db, SettingsKeys.ProxyScript, scriptJson);
            InsertValue(db, SettingsKeys.SystemProxy, systemJson);
            InsertValue(db, SettingsKeys.SchemeProxies, schemesJson);
        }

        using (var db = new IdmDb(path))
        {
            var loaded = new SqliteSettingsStore(db).Load();

            Assert.Empty(loaded.ProxyBypass);
            Assert.Equal(string.Empty, loaded.ProxyScript);
            Assert.Equal(string.Empty, loaded.SystemProxy);
            Assert.Empty(loaded.SchemeProxies);
            Assert.Equal(AppTheme.Dark, loaded.Theme);
            Assert.Equal(themeJson, ReadValue(db, SettingsKeys.Theme));
            Assert.Equal(bypassJson, ReadValue(db, SettingsKeys.ProxyBypass));
            Assert.Equal(scriptJson, ReadValue(db, SettingsKeys.ProxyScript));
            Assert.Equal(systemJson, ReadValue(db, SettingsKeys.SystemProxy));
            Assert.Equal(schemesJson, ReadValue(db, SettingsKeys.SchemeProxies));
        }
    }

    [Fact]
    public void SaveNamedUserTemplateThenReopenReturnsItByName()
    {
        var path = DatabasePath();
        ProjectTemplate? saved;

        using (var db = new IdmDb(path))
        {
            var wizard = new GrabberWizard();
            wizard.UseTemplate(ProjectTemplateCatalog.Load(ProjectTemplateCatalog.ImagesName));
            var library = new UserProjectTemplateStore(new SqliteSettingsStore(db));
            library.SaveCurrent(wizard, " Holiday photos ");
            saved = library.Find("HOLIDAY PHOTOS");

            using var document = JsonDocument.Parse(ReadValue(db, SettingsKeys.UserProjectTemplates));
            Assert.Equal(JsonValueKind.Array, document.RootElement.ValueKind);
            Assert.Equal(1, document.RootElement.GetArrayLength());
            Assert.Equal("Holiday photos", document.RootElement[0].GetProperty("name").GetString());
            Assert.Equal(0, CountGrabberProjects(db));
        }

        Assert.NotNull(saved);
        saved.ChangeDepth(9, 4);

        using (var db = new IdmDb(path))
        {
            var library = new UserProjectTemplateStore(new SqliteSettingsStore(db));
            var loaded = library.Find("holiday photos");
            Assert.NotNull(loaded);
            Assert.Equal("Holiday photos", loaded.Name);
            Assert.Contains("*.jpg", loaded.FileFilters);
            Assert.Contains("*.png", loaded.FileFilters);
            Assert.DoesNotContain(loaded.FileFilters, filter => filter.Contains("html", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(ProjectTemplateCatalog.LimitedCurrentSiteDepth, loaded.CurrentSiteDepth);
            Assert.Equal(0, loaded.OtherSitesDepth);
            Assert.False(loaded.ConvertLinks);

            loaded.ChangeDepth(9, 4);
            var unchanged = library.Find("Holiday photos");
            Assert.NotNull(unchanged);
            Assert.Equal(ProjectTemplateCatalog.LimitedCurrentSiteDepth, unchanged.CurrentSiteDepth);
            Assert.Equal(
                ProjectTemplateCatalog.LimitedCurrentSiteDepth,
                ProjectTemplateCatalog.Load(ProjectTemplateCatalog.ImagesName).CurrentSiteDepth);

            library.Save(new ProjectTemplate(
                "holiday photos",
                ["*/gallery/*"],
                ["*.gif"],
                currentSiteDepth: 3,
                otherSitesDepth: 0,
                convertLinks: false));
            var replaced = Assert.Single(library.Load());
            Assert.Equal("holiday photos", replaced.Name);
            Assert.Equal(["*/gallery/*"], replaced.PageFilters);
            Assert.Equal(["*.gif"], replaced.FileFilters);
            Assert.Equal(3, replaced.CurrentSiteDepth);
            Assert.Equal(0, replaced.OtherSitesDepth);
        }
    }

    [Fact]
    public void CorruptUserTemplateListStaysEmptyAndLeavesTheme()
    {
        var path = DatabasePath();
        const string themeJson = "\"Dark\"";
        const string templatesJson = "{";

        using (var db = new IdmDb(path))
        {
            InsertValue(db, SettingsKeys.Theme, themeJson);
            InsertValue(db, SettingsKeys.UserProjectTemplates, templatesJson);
        }

        using (var db = new IdmDb(path))
        {
            var loaded = new SqliteSettingsStore(db).Load();

            Assert.Empty(loaded.UserTemplates);
            Assert.Equal(AppTheme.Dark, loaded.Theme);
            Assert.Equal(themeJson, ReadValue(db, SettingsKeys.Theme));
            Assert.Equal(templatesJson, ReadValue(db, SettingsKeys.UserProjectTemplates));
        }
    }

    [Fact]
    public void CorruptSoundPathsStayEmptyAndLeaveTheme()
    {
        var path = DatabasePath();
        const string themeJson = "\"Dark\"";
        const string completionJson = "{";
        const string failureJson = "12";

        using (var db = new IdmDb(path))
        {
            InsertValue(db, SettingsKeys.Theme, themeJson);
            InsertValue(db, SettingsKeys.CompletionSound, completionJson);
            InsertValue(db, SettingsKeys.FailureSound, failureJson);
        }

        using (var db = new IdmDb(path))
        {
            var loaded = new SqliteSettingsStore(db).Load();

            Assert.Equal(string.Empty, loaded.CompletionSoundPath);
            Assert.Equal(string.Empty, loaded.FailureSoundPath);
            Assert.Equal(AppTheme.Dark, loaded.Theme);
            Assert.Equal(themeJson, ReadValue(db, SettingsKeys.Theme));
            Assert.Equal(completionJson, ReadValue(db, SettingsKeys.CompletionSound));
            Assert.Equal(failureJson, ReadValue(db, SettingsKeys.FailureSound));
        }
    }

    private string DatabasePath() => Path.Combine(_directory, "idm.sqlite");

    private static void InsertValue(IdmDb db, string key, string json)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = """INSERT INTO Settings ("Key", "Value") VALUES ($key, $value);""";
        command.Parameters.Add("$key", SqliteType.Text).Value = key;
        command.Parameters.Add("$value", SqliteType.Text).Value = json;
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static string ReadValue(IdmDb db, string key)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = """SELECT "Value" FROM Settings WHERE "Key" = $key;""";
        command.Parameters.Add("$key", SqliteType.Text).Value = key;
        return Assert.IsType<string>(command.ExecuteScalar());
    }

    private static List<string> ReadKeys(IdmDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = """SELECT "Key" FROM Settings ORDER BY "Key";""";
        using var reader = command.ExecuteReader();
        var keys = new List<string>();
        while (reader.Read())
        {
            keys.Add(reader.GetString(0));
        }

        return keys;
    }

    private static long CountGrabberProjects(IdmDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = """SELECT COUNT(*) FROM GrabberProjects;""";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static long CountRows(IdmDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = """SELECT COUNT(*) FROM Settings;""";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static bool HasKey(IdmDb db, string key)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = """SELECT COUNT(*) FROM Settings WHERE "Key" = $key;""";
        command.Parameters.Add("$key", SqliteType.Text).Value = key;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
    }
}
