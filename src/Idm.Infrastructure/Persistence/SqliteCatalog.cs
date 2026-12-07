using System.Globalization;
using System.Text.Json;
using Idm.Domain.Categories;
using Idm.Domain.Queues;
using Microsoft.Data.Sqlite;

namespace Idm.Infrastructure.Persistence;

/// <summary>
/// Reads categories and queues from the same database as the downloads.
/// An empty queue table receives one main queue so the scheduler has a list to start.
/// </summary>
public sealed class SqliteCatalog
{
    /// <summary>Identity of the queue inserted when the table is empty.</summary>
    public static readonly Guid DefaultQueueId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly IdmDb _database;

    /// <summary>Creates a catalog on an already opened database.</summary>
    public SqliteCatalog(IdmDb database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <summary>Categories ordered by name. A row with a bad id is skipped.</summary>
    public IReadOnlyList<Category> ListCategories()
    {
        using var command = _database.Connection.CreateCommand();
        command.CommandText =
            """
            SELECT Id, Name, Extensions, SiteMask, Folder, RememberLastFolder
            FROM Categories
            ORDER BY Name;
            """;

        var categories = new List<Category>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (!Guid.TryParse(reader.GetString(0), out var id))
            {
                continue;
            }

            var name = reader.GetString(1);
            var folder = reader.GetString(4);
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(folder))
            {
                continue;
            }

            var siteMask = reader.IsDBNull(3) ? null : reader.GetString(3);
            if (string.IsNullOrWhiteSpace(siteMask))
            {
                siteMask = null;
            }

            categories.Add(new Category(
                id,
                name,
                ReadExtensions(reader.GetString(2)),
                folder,
                reader.GetInt64(5) != 0,
                siteMask));
        }

        return categories;
    }

    /// <summary>Queues in id order. A row that cannot be built is skipped.</summary>
    public IReadOnlyList<DownloadQueue> ListQueues()
    {
        using var command = _database.Connection.CreateCommand();
        command.CommandText =
            """
            SELECT Id, Name, Kind, Mode, StartAt, StopAt, EveryMinutes, ParallelFiles, MaxAttempts, OnComplete, ForceTerminate
            FROM Queues
            ORDER BY Id;
            """;

        var queues = new List<DownloadQueue>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (TryReadQueue(reader) is DownloadQueue queue)
            {
                queues.Add(queue);
            }
        }

        return queues;
    }

    /// <summary>
    /// Inserts the main queue when Queues has no rows.
    /// A queue the user already stored is left alone.
    /// </summary>
    public void SeedQueueIfEmpty()
    {
        using var transaction = _database.Connection.BeginTransaction();
        using var count = _database.Connection.CreateCommand();
        count.Transaction = transaction;
        count.CommandText = "SELECT COUNT(*) FROM Queues;";
        if (Convert.ToInt64(count.ExecuteScalar(), CultureInfo.InvariantCulture) != 0)
        {
            return;
        }

        using var insert = _database.Connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText =
            """
            INSERT INTO Queues
                (Id, Name, Kind, Mode, StartAt, StopAt, EveryMinutes, ParallelFiles, MaxAttempts, OnComplete, ForceTerminate)
            VALUES
                ($id, $name, $kind, $mode, NULL, NULL, NULL, $parallel, NULL, $onComplete, 0);
            """;
        insert.Parameters.Add("$id", SqliteType.Text).Value = DefaultQueueId.ToString("D");
        insert.Parameters.Add("$name", SqliteType.Text).Value = "الرئيسية";
        insert.Parameters.Add("$kind", SqliteType.Text).Value = nameof(QueueKind.Main);
        insert.Parameters.Add("$mode", SqliteType.Text).Value = nameof(QueueMode.Download);
        insert.Parameters.Add("$parallel", SqliteType.Integer).Value = 3L;
        insert.Parameters.Add("$onComplete", SqliteType.Text).Value = nameof(QueueCompletion.None);
        insert.ExecuteNonQuery();
        transaction.Commit();
    }

    private static DownloadQueue? TryReadQueue(SqliteDataReader reader)
    {
        if (!Guid.TryParse(reader.GetString(0), out var id))
        {
            return null;
        }

        var name = reader.GetString(1);
        if (string.IsNullOrWhiteSpace(name)
            || !Enum.TryParse<QueueKind>(reader.GetString(2), out var kind)
            || !Enum.TryParse<QueueMode>(reader.GetString(3), out var mode)
            || !Enum.TryParse<QueueCompletion>(reader.GetString(9), out var onComplete))
        {
            return null;
        }

        try
        {
            return new DownloadQueue(
                id,
                name,
                kind,
                mode,
                reader.GetInt32(7),
                ReadTime(reader, 4),
                ReadTime(reader, 5),
                reader.IsDBNull(6) ? null : reader.GetInt32(6),
                reader.IsDBNull(8) ? null : reader.GetInt32(8),
                onComplete,
                reader.GetInt64(10) != 0);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static DateTimeOffset? ReadTime(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            reader.GetString(ordinal),
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var value)
            ? value
            : null;
    }

    private static List<string> ReadExtensions(string json)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<string[]>(json);
            if (parsed is null)
            {
                return [];
            }

            var extensions = new List<string>(parsed.Length);
            foreach (var extension in parsed)
            {
                if (!string.IsNullOrWhiteSpace(extension))
                {
                    extensions.Add(extension);
                }
            }

            return extensions;
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
