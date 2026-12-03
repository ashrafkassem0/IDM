using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Idm.Infrastructure.Persistence;

/// <summary>
/// Inserts the default download categories when the Categories table is empty.
/// If any category row already exists, seeding does nothing, so a category the user deleted stays deleted.
/// </summary>
public sealed class CategorySeeder
{
    private readonly IdmDb _database;
    private readonly string _downloadsRoot;

    private static readonly (string Name, string[] Extensions)[] DefaultCategories = CreateDefaults();

    /// <summary>
    /// Creates a seeder. Each category folder is <c>IDM/&lt;category&gt;</c> under the downloads root.
    /// </summary>
    /// <param name="database">Open database whose Categories table receives the rows.</param>
    /// <param name="downloadsRoot">
    /// Downloads directory. When omitted, the signed-in user's Downloads folder is used.
    /// </param>
    public CategorySeeder(IdmDb database, string? downloadsRoot = null)
    {
        ArgumentNullException.ThrowIfNull(database);

        var root = downloadsRoot ?? UserDownloadsFolder();
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        _database = database;
        _downloadsRoot = root;
    }

    /// <summary>
    /// Inserts General, Compressed, Documents, Music, Programs, and Video when Categories has no rows.
    /// </summary>
    public void Seed()
    {
        using var transaction = _database.Connection.BeginTransaction();
        if (CountCategories(transaction) != 0)
        {
            return;
        }

        foreach (var (name, extensions) in DefaultCategories)
        {
            Insert(transaction, name, extensions);
        }

        transaction.Commit();
    }

    private long CountCategories(SqliteTransaction transaction)
    {
        using var command = _database.Connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM Categories;";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private void Insert(SqliteTransaction transaction, string name, string[] extensions)
    {
        using var command = _database.Connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO Categories (Id, Name, Extensions, SiteMask, Folder, RememberLastFolder)
            VALUES ($id, $name, $extensions, $siteMask, $folder, $rememberLastFolder);
            """;
        AddText(command, "$id", Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture));
        AddText(command, "$name", name);
        AddText(command, "$extensions", JsonSerializer.Serialize(extensions));
        AddText(command, "$siteMask", null);
        AddText(command, "$folder", Path.Combine(_downloadsRoot, "IDM", name));
        AddInteger(command, "$rememberLastFolder", 0);
        command.ExecuteNonQuery();
    }

    private static void AddText(SqliteCommand command, string name, string? value)
    {
        command.Parameters.Add(name, SqliteType.Text).Value = value is null ? DBNull.Value : value;
    }

    private static void AddInteger(SqliteCommand command, string name, long value)
    {
        command.Parameters.Add(name, SqliteType.Integer).Value = value;
    }

    private static string UserDownloadsFolder()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    private static (string Name, string[] Extensions)[] CreateDefaults()
    {
        return
        [
            ("General", []),
            ("Compressed", ["zip", "rar", "7z", "arj"]),
            // Practical starter set, not the literal Tonec list.
            ("Documents", ["pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "rtf", "csv"]),
            ("Music", ["mp3", "wav", "flac", "aac", "ogg", "m4a", "wma"]),
            ("Programs", ["exe", "msi", "msix", "apk"]),
            ("Video", ["mp4", "mkv", "avi", "mov", "wmv", "webm", "flv", "mpg", "mpeg"]),
        ];
    }
}
