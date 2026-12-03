using System.Globalization;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.Infrastructure.Tests.Persistence;

public sealed class IdmDbTests : IDisposable
{
    private readonly string _directory;

    public IdmDbTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "idm-db-" + Guid.NewGuid().ToString("N"));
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
    public void OpenCreatesTheEightTables()
    {
        using var db = new IdmDb(DatabasePath());

        Assert.Equal(
            [
                "Categories",
                "Downloads",
                "GrabberProjects",
                "QueueItems",
                "Queues",
                "SchemaVersion",
                "Segments",
                "Settings",
            ],
            ReadTableNames(db));
    }

    [Fact]
    public void OpeningTheSameFileTwiceKeepsSchemaVersionAtOne()
    {
        var path = DatabasePath();

        using (var first = new IdmDb(path))
        {
            Assert.Equal(1L, ReadInt64(first, "SELECT Version FROM SchemaVersion;"));
        }

        using var second = new IdmDb(path);

        Assert.Equal(1L, ReadInt64(second, "SELECT COUNT(*) FROM SchemaVersion;"));
        Assert.Equal(1L, ReadInt64(second, "SELECT Version FROM SchemaVersion;"));
    }

    [Fact]
    public void OpenSetsJournalModeToWal()
    {
        using var db = new IdmDb(DatabasePath());

        using var command = db.Connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        var mode = Assert.IsType<string>(command.ExecuteScalar());

        Assert.Equal("wal", mode);
    }

    private string DatabasePath() => Path.Combine(_directory, "idm.sqlite");

    private static List<string> ReadTableNames(IdmDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText =
            """
            SELECT name
            FROM sqlite_master
            WHERE type = 'table' AND name NOT LIKE 'sqlite_%'
            ORDER BY name;
            """;

        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private static long ReadInt64(IdmDb db, string sql)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }
}
