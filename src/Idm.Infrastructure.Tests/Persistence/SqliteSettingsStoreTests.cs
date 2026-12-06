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
            preventCaptureKey: "Meta");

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

            Assert.Equal(
                [
                    SettingsKeys.CaptureExtensions,
                    SettingsKeys.CompletionSound,
                    SettingsKeys.ConnectionExceptions,
                    SettingsKeys.ConnectionTimeout,
                    SettingsKeys.FailureSound,
                    SettingsKeys.ForceCaptureKey,
                    SettingsKeys.GlobalConnectionLimit,
                    SettingsKeys.PreventCaptureKey,
                    SettingsKeys.Quota,
                    SettingsKeys.SilentMode,
                    SettingsKeys.SitesNoAutoStart,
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
