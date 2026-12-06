using System.Globalization;
using System.IO;
using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Idm.Domain.Secrets;
using Microsoft.Data.Sqlite;

namespace Idm.Infrastructure.Persistence;

/// <summary>
/// SQLite store for <see cref="DownloadJob"/> and <see cref="Segment"/>.
/// Add and Update each run in one transaction: the job row is written, then segment rows are replaced.
/// An exception before commit rolls the transaction back, so a failed write does not leave
/// a segment without its job or a partial segment replacement.
/// Cookies are not stored. <c>SecretRefId</c> is a vault identifier. The password text is not stored.
/// </summary>
public sealed class SqliteDownloadRepository : IDownloadRepository
{
    private readonly IdmDb _database;

    /// <summary>
    /// Creates a repository on an already opened database.
    /// </summary>
    public SqliteDownloadRepository(IdmDb database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
        EnsureOptionalColumns();
    }

    /// <inheritdoc />
    public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
    {
        Validate(job, segments);
        ExecuteInTransaction(transaction =>
        {
            InsertJob(job, transaction);
            ReplaceSegments(job.Id, segments, transaction);
        });
    }

    /// <inheritdoc />
    public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
    {
        Validate(job, segments);
        ExecuteInTransaction(transaction =>
        {
            UpdateJob(job, transaction);
            ReplaceSegments(job.Id, segments, transaction);
        });
    }

    /// <inheritdoc />
    public (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id)
    {
        var job = ReadJob(id);
        if (job is null)
        {
            return null;
        }

        return (job, ReadSegments(id));
    }

    /// <inheritdoc />
    public IReadOnlyList<DownloadJob> ListByState(DownloadState state)
    {
        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "State is not a defined download state.");
        }

        using var command = CreateCommand();
        command.CommandText =
            """
            SELECT Id, State, Url, TempPath, FinalPath, TotalBytes, ReceivedBytes,
                   QueueId, Attempts, Protocol, ETag, LastModified, CategoryId, SecretRefId, ScanResult
            FROM Downloads
            WHERE State = $state
            ORDER BY Id;
            """;
        AddText(command, "$state", FormatEnum(state));
        return ReadJobs(command);
    }

    /// <inheritdoc />
    public IReadOnlyList<DownloadJob> List()
    {
        using var command = CreateCommand();
        command.CommandText =
            """
            SELECT Id, State, Url, TempPath, FinalPath, TotalBytes, ReceivedBytes,
                   QueueId, Attempts, Protocol, ETag, LastModified, CategoryId, SecretRefId, ScanResult
            FROM Downloads
            ORDER BY Id;
            """;
        return ReadJobs(command);
    }

    /// <inheritdoc />
    public void Remove(Guid id)
    {
        ExecuteInTransaction(transaction =>
        {
            using var command = CreateCommand(transaction);
            command.CommandText = "DELETE FROM Downloads WHERE Id = $id;";
            AddText(command, "$id", FormatGuid(id));
            command.ExecuteNonQuery();
        });
    }

    /// <summary>
    /// Commits only after <paramref name="write"/> returns.
    /// Disposing an uncommitted transaction rolls every write in it back.
    /// </summary>
    private void ExecuteInTransaction(Action<SqliteTransaction> write)
    {
        using var transaction = _database.Connection.BeginTransaction();
        write(transaction);
        transaction.Commit();
    }

    private void InsertJob(DownloadJob job, SqliteTransaction transaction)
    {
        using var command = CreateCommand(transaction);
        command.CommandText =
            """
            INSERT INTO Downloads (
                Id, State, Url, TempPath, FinalPath, TotalBytes, ReceivedBytes,
                QueueId, Attempts, Protocol, ETag, LastModified, CategoryId, SecretRefId, ScanResult)
            VALUES (
                $id, $state, $url, $tempPath, $finalPath, $totalBytes, $receivedBytes,
                $queueId, $attempts, $protocol, $etag, $lastModified, $categoryId, $secretRefId, $scanResult);
            """;
        BindJob(command, job);
        command.ExecuteNonQuery();
    }

    private void UpdateJob(DownloadJob job, SqliteTransaction transaction)
    {
        using var command = CreateCommand(transaction);
        command.CommandText =
            """
            UPDATE Downloads
            SET State = $state,
                Url = $url,
                TempPath = $tempPath,
                FinalPath = $finalPath,
                TotalBytes = $totalBytes,
                ReceivedBytes = $receivedBytes,
                QueueId = $queueId,
                Attempts = $attempts,
                Protocol = $protocol,
                ETag = $etag,
                LastModified = $lastModified,
                CategoryId = $categoryId,
                SecretRefId = $secretRefId,
                ScanResult = $scanResult
            WHERE Id = $id;
            """;
        BindJob(command, job);
        var updated = command.ExecuteNonQuery();
        if (updated != 1)
        {
            throw new InvalidOperationException($"Download '{FormatGuid(job.Id)}' was not found.");
        }
    }

    private void ReplaceSegments(Guid downloadId, IReadOnlyList<Segment> segments, SqliteTransaction transaction)
    {
        using (var delete = CreateCommand(transaction))
        {
            delete.CommandText = "DELETE FROM Segments WHERE DownloadId = $id;";
            AddText(delete, "$id", FormatGuid(downloadId));
            delete.ExecuteNonQuery();
        }

        foreach (var segment in segments)
        {
            using var insert = CreateCommand(transaction);
            insert.CommandText =
                """
                INSERT INTO Segments (DownloadId, Start, "End", Received, State, Owner)
                VALUES ($downloadId, $start, $end, $received, $state, $owner);
                """;
            AddText(insert, "$downloadId", FormatGuid(segment.DownloadId));
            AddInteger(insert, "$start", segment.Start);
            AddInteger(insert, "$end", segment.End);
            AddInteger(insert, "$received", segment.Received);
            AddText(insert, "$state", FormatEnum(segment.State));
            AddText(insert, "$owner", segment.Owner);
            insert.ExecuteNonQuery();
        }
    }

    private DownloadJob? ReadJob(Guid id)
    {
        using var command = CreateCommand();
        command.CommandText =
            """
            SELECT Id, State, Url, TempPath, FinalPath, TotalBytes, ReceivedBytes,
                   QueueId, Attempts, Protocol, ETag, LastModified, CategoryId, SecretRefId, ScanResult
            FROM Downloads
            WHERE Id = $id;
            """;
        AddText(command, "$id", FormatGuid(id));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadJob(reader) : null;
    }

    private List<Segment> ReadSegments(Guid downloadId)
    {
        using var command = CreateCommand();
        command.CommandText =
            """
            SELECT DownloadId, Start, "End", Received, State, Owner
            FROM Segments
            WHERE DownloadId = $id
            ORDER BY Start;
            """;
        AddText(command, "$id", FormatGuid(downloadId));
        using var reader = command.ExecuteReader();
        var segments = new List<Segment>();
        while (reader.Read())
        {
            segments.Add(ReadSegment(reader));
        }

        return segments;
    }

    private static List<DownloadJob> ReadJobs(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var jobs = new List<DownloadJob>();
        while (reader.Read())
        {
            jobs.Add(ReadJob(reader));
        }

        return jobs;
    }

    private static void BindJob(SqliteCommand command, DownloadJob job)
    {
        AddText(command, "$id", FormatGuid(job.Id));
        AddText(command, "$state", FormatEnum(job.State));
        AddText(command, "$url", job.Url);
        AddText(command, "$tempPath", job.TempPath);
        AddText(command, "$finalPath", job.FinalPath);
        AddInteger(command, "$totalBytes", job.TotalBytes);
        AddInteger(command, "$receivedBytes", job.ReceivedBytes);
        AddText(command, "$queueId", job.QueueId is Guid queueId ? FormatGuid(queueId) : null);
        AddInteger(command, "$attempts", job.Attempts);
        AddText(command, "$protocol", FormatEnum(job.Protocol));
        AddText(command, "$etag", job.ETag);
        AddText(command, "$lastModified", FormatTimestamp(job.LastModified));
        AddText(command, "$categoryId", job.CategoryId is Guid categoryId ? FormatGuid(categoryId) : null);
        AddText(command, "$secretRefId", job.SecretRefId);
        AddText(command, "$scanResult", job.ScanResult);
    }

    private static DownloadJob ReadJob(SqliteDataReader reader)
    {
        return new DownloadJob(
            id: ReadGuid(reader, 0),
            url: reader.GetString(2),
            tempPath: reader.GetString(3),
            finalPath: reader.GetString(4),
            protocol: ParseEnum<DownloadProtocol>(reader.GetString(9)),
            state: ParseEnum<DownloadState>(reader.GetString(1)),
            totalBytes: reader.GetInt64(5),
            receivedBytes: reader.GetInt64(6),
            queueId: ReadNullableGuid(reader, 7),
            attempts: reader.GetInt32(8),
            etag: ReadNullableString(reader, 10),
            lastModified: ReadTimestamp(reader, 11),
            categoryId: ReadNullableGuid(reader, 12),
            secretRefId: ReadNullableString(reader, 13),
            scanResult: ReadNullableString(reader, 14));
    }

    private static Segment ReadSegment(SqliteDataReader reader)
    {
        return new Segment(
            ReadGuid(reader, 0),
            reader.GetInt64(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            ParseEnum<SegmentState>(reader.GetString(4)),
            ReadNullableString(reader, 5));
    }

    /// <summary>
    /// Adds columns introduced after the first schema file.
    /// A database already at schema version 1 does not run that file again.
    /// </summary>
    private void EnsureOptionalColumns()
    {
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var command = CreateCommand())
        {
            command.CommandText = "PRAGMA table_info(Downloads);";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                present.Add(reader.GetString(1));
            }
        }

        EnsureColumn(present, "SecretRefId", "ALTER TABLE Downloads ADD COLUMN SecretRefId TEXT NULL;");
        EnsureColumn(present, "ScanResult", "ALTER TABLE Downloads ADD COLUMN ScanResult TEXT NULL;");
    }

    private void EnsureColumn(HashSet<string> present, string name, string sql)
    {
        if (present.Contains(name))
        {
            return;
        }

        using var alter = CreateCommand();
        alter.CommandText = sql;
        alter.ExecuteNonQuery();
    }

    private SqliteCommand CreateCommand(SqliteTransaction? transaction = null)
    {
        var command = _database.Connection.CreateCommand();
        command.Transaction = transaction;
        return command;
    }

    private static void Validate(DownloadJob job, IReadOnlyList<Segment> segments)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(segments);
        if (!Enum.IsDefined(job.State))
        {
            throw new ArgumentOutOfRangeException(nameof(job), job.State, "State is not a defined download state.");
        }

        if (!Enum.IsDefined(job.Protocol))
        {
            throw new ArgumentOutOfRangeException(nameof(job), job.Protocol, "Protocol is not a defined download protocol.");
        }

        if (job.SecretRefId is not null && !SecretId.IsValid(job.SecretRefId))
        {
            throw new ArgumentException("The vault identifier is not valid.", nameof(job));
        }

        foreach (var segment in segments)
        {
            ArgumentNullException.ThrowIfNull(segment);
            if (segment.DownloadId != job.Id)
            {
                throw new ArgumentException("Every segment must belong to the download.", nameof(segments));
            }

            if (!Enum.IsDefined(segment.State))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(segments),
                    segment.State,
                    "Segment state is not defined.");
            }
        }
    }

    private static void AddText(SqliteCommand command, string name, string? value)
    {
        command.Parameters.Add(name, SqliteType.Text).Value = value is null ? DBNull.Value : value;
    }

    private static void AddInteger(SqliteCommand command, string name, long value)
    {
        command.Parameters.Add(name, SqliteType.Integer).Value = value;
    }

    private static string FormatGuid(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    private static string FormatEnum<TEnum>(TEnum value)
        where TEnum : struct, Enum
        => Enum.GetName(value)
           ?? throw new ArgumentOutOfRangeException(nameof(value), value, "Value is not defined.");

    private static string? FormatTimestamp(DateTimeOffset? value)
        => value?.ToString("o", CultureInfo.InvariantCulture);

    private static Guid ReadGuid(SqliteDataReader reader, int ordinal)
        => Guid.ParseExact(reader.GetString(ordinal), "D");

    private static Guid? ReadNullableGuid(SqliteDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? null : Guid.ParseExact(reader.GetString(ordinal), "D");

    private static string? ReadNullableString(SqliteDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static DateTimeOffset? ReadTimestamp(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        return DateTimeOffset.Parse(
            reader.GetString(ordinal),
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind);
    }

    private static TEnum ParseEnum<TEnum>(string value)
        where TEnum : struct, Enum
    {
        if (!Enum.TryParse(value, ignoreCase: false, out TEnum parsed) || !Enum.IsDefined(parsed))
        {
            throw new InvalidDataException($"Unexpected {typeof(TEnum).Name} value '{value}'.");
        }

        return parsed;
    }
}
