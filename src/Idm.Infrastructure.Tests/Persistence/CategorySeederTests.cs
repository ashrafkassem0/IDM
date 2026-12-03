using System.Globalization;
using System.Text.Json;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.Infrastructure.Tests.Persistence;

public sealed class CategorySeederTests : IDisposable
{
    private static readonly string[] ExpectedNames =
    [
        "Compressed",
        "Documents",
        "General",
        "Music",
        "Programs",
        "Video",
    ];

    private readonly string _directory;

    public CategorySeederTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "idm-categories-" + Guid.NewGuid().ToString("N"));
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
    public void FirstSeedCreatesSixCategoriesAndSecondSeedDoesNotDuplicate()
    {
        var path = DatabasePath("twice");
        var root = DownloadsRoot();

        using (var db = new IdmDb(path))
        {
            var seeder = new CategorySeeder(db, root);
            seeder.Seed();
            Assert.Equal(ExpectedNames, ReadNames(db));

            seeder.Seed();
            Assert.Equal(6, Count(db));
            Assert.Equal(ExpectedNames, ReadNames(db));
        }

        using (var db = new IdmDb(path))
        {
            Assert.Equal(6, Count(db));
            Assert.Equal(ExpectedNames, ReadNames(db));
        }
    }

    [Fact]
    public void DeletedCategoryStaysDeletedWhenSeededAgain()
    {
        var path = DatabasePath("deleted");

        using (var db = new IdmDb(path))
        {
            new CategorySeeder(db, DownloadsRoot()).Seed();
            using var delete = db.Connection.CreateCommand();
            delete.CommandText = "DELETE FROM Categories WHERE Name = 'Music';";
            Assert.Equal(1, delete.ExecuteNonQuery());
        }

        using (var db = new IdmDb(path))
        {
            new CategorySeeder(db, DownloadsRoot()).Seed();
            var names = ReadNames(db);
            Assert.DoesNotContain("Music", names);
            Assert.Equal(5, names.Count);
            Assert.Equal(["Compressed", "Documents", "General", "Programs", "Video"], names);
        }
    }

    [Fact]
    public void CompressedContainsZipRar7zAndArj()
    {
        using var db = new IdmDb(DatabasePath("compressed"));
        new CategorySeeder(db, DownloadsRoot()).Seed();

        var extensions = ReadExtensions(db, "Compressed");
        Assert.Contains("zip", extensions);
        Assert.Contains("rar", extensions);
        Assert.Contains("7z", extensions);
        Assert.Contains("arj", extensions);
    }

    [Fact]
    public void FolderPathsEndWithCategoryUnderTheInjectedRoot()
    {
        var root = DownloadsRoot();
        using var db = new IdmDb(DatabasePath("folders"));
        new CategorySeeder(db, root).Seed();

        var rows = ReadRows(db);
        Assert.Equal(ExpectedNames, rows.Select(row => row.Name).ToList());
        foreach (var row in rows)
        {
            var expected = Path.Combine(root, "IDM", row.Name);
            Assert.Equal(expected, row.Folder);
            Assert.EndsWith(Path.Combine("IDM", row.Name), row.Folder, StringComparison.Ordinal);
            Assert.Null(row.SiteMask);
            Assert.False(row.RememberLastFolder);
        }
    }

    private string DatabasePath(string name) => Path.Combine(_directory, name + ".sqlite");

    private string DownloadsRoot() => Path.Combine(_directory, "downloads");

    private static long Count(IdmDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Categories;";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static List<string> ReadNames(IdmDb db)
        => ReadRows(db).Select(row => row.Name).ToList();

    private static string[] ReadExtensions(IdmDb db, string name)
    {
        var row = Assert.Single(ReadRows(db), item => item.Name == name);
        var extensions = JsonSerializer.Deserialize<string[]>(row.ExtensionsJson);
        Assert.NotNull(extensions);
        return extensions;
    }

    private static List<StoredCategory> ReadRows(IdmDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText =
            """
            SELECT Name, Extensions, SiteMask, Folder, RememberLastFolder
            FROM Categories
            ORDER BY Name;
            """;

        using var reader = command.ExecuteReader();
        var rows = new List<StoredCategory>();
        while (reader.Read())
        {
            rows.Add(new StoredCategory(
                reader.GetString(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetString(3),
                reader.GetInt64(4) != 0));
        }

        return rows;
    }

    private readonly record struct StoredCategory(
        string Name,
        string ExtensionsJson,
        string? SiteMask,
        string Folder,
        bool RememberLastFolder);
}
