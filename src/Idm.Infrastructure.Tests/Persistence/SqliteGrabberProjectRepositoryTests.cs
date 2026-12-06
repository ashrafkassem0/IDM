using Idm.Application.Downloads;
using Idm.Application.Grabber;
using Idm.Domain.Downloads;
using Idm.Domain.Grabber;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.Infrastructure.Tests.Persistence;

public sealed class SqliteGrabberProjectRepositoryTests : IDisposable
{
    private readonly string _directory;

    public SqliteGrabberProjectRepositoryTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "idm-grabber-" + Guid.NewGuid().ToString("N"));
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
    public void SaveThenReopenReturnsEveryProjectField()
    {
        var path = DatabasePath();
        var start = new DateTimeOffset(2026, 12, 6, 8, 30, 0, TimeSpan.Zero);
        var stop = new DateTimeOffset(2026, 12, 6, 18, 0, 0, TimeSpan.Zero);
        var project = Project(
            "Docs mirror",
            Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            GrabberRunState.WizardOpen,
            start,
            stop,
            login: new GrabberLogin("ada", "vault-1"),
            template: "custom",
            exploreJavaScript: true);
        var later = Project(
            "alpha shots",
            Guid.Parse("bbbbbbbb-bbbb-cccc-dddd-eeeeeeeeeeee"),
            GrabberRunState.Closed);

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
            repository.Save(project);
            repository.Save(later);
            Assert.Empty(repository.ListResults(project.Id));
            Assert.DoesNotContain(
                ReadColumnNames(db),
                name => name.Contains("password", StringComparison.OrdinalIgnoreCase));
        }

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);

            Assert.Null(repository.Get(Guid.Parse("00000000-0000-0000-0000-000000000001")));
            var projects = repository.List();
            Assert.Equal(2, projects.Count);
            Assert.Equal(later.Id, projects[0].Id);
            AssertProject(project, projects[1]);
            AssertProject(project, repository.Get(project.Id));
            Assert.Empty(repository.ListResults(project.Id));
        }
    }

    [Fact]
    public void UpdatingAProjectKeepsStoredResults()
    {
        var path = DatabasePath();
        var project = Project("Docs", Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"), GrabberRunState.Closed);
        var updated = Project(
            "Docs renamed",
            project.Id,
            GrabberRunState.Closed,
            description: "Edited");

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
            repository.Save(project);
            repository.ReplaceResults(project.Id, ["https://example.com/a.pdf", "https://example.com/b.pdf"]);
            repository.Save(updated);
        }

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
            var loaded = repository.Get(project.Id);
            Assert.NotNull(loaded);
            Assert.Equal("Docs renamed", loaded.Name);
            Assert.Equal("Edited", loaded.Description);
            Assert.Equal(["https://example.com/a.pdf", "https://example.com/b.pdf"], repository.ListResults(project.Id));
        }
    }

    [Fact]
    public void ScheduleUpdatesTimesAndLeavesTheRunState()
    {
        var path = DatabasePath();
        var project = Project("Docs", Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"), GrabberRunState.WizardOpen);
        var start = new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);
        var stop = new DateTimeOffset(2026, 12, 7, 17, 0, 0, TimeSpan.Zero);

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
            IDownloadRepository downloads = new SqliteDownloadRepository(db);
            repository.Save(project);
            repository.Schedule(project.Id, start, stop);

            var stored = repository.Get(project.Id);
            Assert.NotNull(stored);
            Assert.Equal(start, stored.StartAt);
            Assert.Equal(stop, stored.StopAt);
            Assert.Equal(GrabberRunState.WizardOpen, stored.RunState);
            Assert.Empty(repository.ListResults(project.Id));
            Assert.Empty(downloads.List());
        }

        using (var db = new IdmDb(path))
        {
            var stored = new SqliteGrabberProjectRepository(db).Get(project.Id);
            Assert.NotNull(stored);
            Assert.Equal(start, stored.StartAt);
            Assert.Equal(stop, stored.StopAt);
            Assert.Equal(GrabberRunState.WizardOpen, stored.RunState);
        }
    }

    [Fact]
    public void DeleteRemovesTheProjectAndLeavesTheDownloadJob()
    {
        var path = DatabasePath();
        var project = Project("Docs", Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"), GrabberRunState.Closed);
        var categoryId = Guid.Parse("12121212-3434-5656-7878-909090909090");
        var job = new DownloadJob(
            Guid.Parse("6f1e0c2a-7b3d-4e5f-9a10-112233445566"),
            "https://example.com/moved.pdf",
            "moved.part",
            @"D:\Downloads\Documents\moved.pdf",
            DownloadProtocol.Https,
            categoryId: categoryId);

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository grabber = new SqliteGrabberProjectRepository(db);
            IDownloadRepository downloads = new SqliteDownloadRepository(db);
            grabber.Save(project);
            grabber.ReplaceResults(project.Id, ["https://example.com/moved.pdf"]);
            downloads.Add(job, []);
            grabber.Delete(project.Id);

            Assert.Null(grabber.Get(project.Id));
            Assert.Empty(grabber.List());
            var kept = Assert.Single(downloads.List());
            Assert.Equal(job.Id, kept.Id);
            Assert.Equal(categoryId, kept.CategoryId);
            Assert.Equal(job.FinalPath, kept.FinalPath);
        }

        using (var db = new IdmDb(path))
        {
            Assert.Empty(new SqliteGrabberProjectRepository(db).List());
            var kept = Assert.Single(new SqliteDownloadRepository(db).List());
            Assert.Equal(job.Id, kept.Id);
            Assert.Equal(categoryId, kept.CategoryId);
            Assert.Equal(@"D:\Downloads\Documents\moved.pdf", kept.FinalPath);
        }
    }

    [Fact]
    public void SaveOnADatabaseFromBeforeFileColumnsAddsThem()
    {
        var path = DatabasePath();
        CreateLegacyDatabase(path);
        var project = Project(
            "Docs",
            Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            GrabberRunState.WizardOpen,
            minimumFileBytes: 32,
            maximumFileBytes: 4096);

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
            repository.Save(project);
            repository.ReplaceResults(project.Id, ["https://example.com/a.pdf"]);
        }

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
            var loaded = repository.Get(project.Id);
            Assert.NotNull(loaded);
            Assert.Equal(32, loaded.MinimumFileBytes);
            Assert.Equal(4096, loaded.MaximumFileBytes);
            Assert.Equal(["https://example.com/a.pdf"], repository.ListResults(project.Id));
        }
    }

    [Fact]
    public void DuplicateNameIsRejected()
    {
        var path = DatabasePath();
        var first = Project("Docs", Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"), GrabberRunState.Closed);
        var second = Project(" docs ", Guid.Parse("bbbbbbbb-bbbb-cccc-dddd-eeeeeeeeeeee"), GrabberRunState.Closed);

        using var db = new IdmDb(path);
        IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
        repository.Save(first);

        var error = Assert.Throws<InvalidOperationException>(() => repository.Save(second));
        Assert.Contains("docs", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(first.Id, Assert.Single(repository.List()).Id);
    }

    private string DatabasePath() => Path.Combine(_directory, "idm.sqlite");

    private static GrabberProject Project(
        string name,
        Guid id,
        GrabberRunState runState,
        DateTimeOffset? startAt = null,
        DateTimeOffset? stopAt = null,
        GrabberLogin? login = null,
        string? template = null,
        string description = "Offline copy",
        long? minimumFileBytes = 128,
        long? maximumFileBytes = 4096,
        bool exploreJavaScript = false)
    {
        return new GrabberProject(
            id,
            name,
            description,
            "https://example.com/start",
            ["https://example.com/logout"],
            GrabberSaveMode.RelativeTree,
            convertLinks: true,
            overwriteExisting: false,
            ["*/docs/*"],
            ["*.pdf"],
            currentSiteDepth: 2,
            otherSitesDepth: 0,
            login,
            template,
            startAt,
            stopAt,
            runState,
            minimumFileBytes,
            maximumFileBytes,
            exploreJavaScript);
    }

    private static void AssertProject(GrabberProject expected, GrabberProject? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Description, actual.Description);
        Assert.Equal(expected.StartPage, actual.StartPage);
        Assert.Equal(expected.ExitPages, actual.ExitPages);
        Assert.Equal(expected.Login, actual.Login);
        Assert.Equal(expected.Template, actual.Template);
        Assert.Equal(expected.SaveMode, actual.SaveMode);
        Assert.Equal(expected.ConvertLinks, actual.ConvertLinks);
        Assert.Equal(expected.OverwriteExisting, actual.OverwriteExisting);
        Assert.Equal(expected.PageFilters, actual.PageFilters);
        Assert.Equal(expected.FileFilters, actual.FileFilters);
        Assert.Equal(expected.MinimumFileBytes, actual.MinimumFileBytes);
        Assert.Equal(expected.MaximumFileBytes, actual.MaximumFileBytes);
        Assert.Equal(expected.CurrentSiteDepth, actual.CurrentSiteDepth);
        Assert.Equal(expected.OtherSitesDepth, actual.OtherSitesDepth);
        Assert.Equal(expected.ExploreJavaScript, actual.ExploreJavaScript);
        Assert.Equal(expected.StartAt, actual.StartAt);
        Assert.Equal(expected.StopAt, actual.StopAt);
        Assert.Equal(expected.RunState, actual.RunState);
    }

    private static List<string> ReadColumnNames(IdmDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(GrabberProjects);";
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(1));
        }

        return names;
    }

    private static void CreateLegacyDatabase(string path)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };
        using var connection = new SqliteConnection(builder.ConnectionString);
        connection.Open();
        Execute(
            connection,
            """
            CREATE TABLE GrabberProjects (
                Id TEXT NOT NULL PRIMARY KEY,
                Name TEXT NOT NULL,
                Description TEXT NOT NULL,
                StartPage TEXT NOT NULL,
                LoginUserName TEXT NULL,
                LoginSecretRefId TEXT NULL,
                ExitPages TEXT NOT NULL,
                Template TEXT NULL,
                SaveMode TEXT NOT NULL,
                ConvertLinks INTEGER NOT NULL,
                OverwriteExisting INTEGER NOT NULL,
                PageFilters TEXT NOT NULL,
                FileFilters TEXT NOT NULL,
                CurrentSiteDepth INTEGER NOT NULL,
                OtherSitesDepth INTEGER NOT NULL,
                StartAt TEXT NULL,
                StopAt TEXT NULL,
                RunState TEXT NOT NULL,
                CHECK (ConvertLinks IN (0, 1)),
                CHECK (OverwriteExisting IN (0, 1)),
                CHECK (LoginSecretRefId IS NULL OR LoginUserName IS NOT NULL)
            );
            """);
        Execute(connection, "CREATE TABLE SchemaVersion (Version INTEGER NOT NULL);");
        Execute(connection, "INSERT INTO SchemaVersion (Version) VALUES (1);");
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
