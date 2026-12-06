using System.Globalization;
using System.Text.Json;
using Idm.Application.Grabber;
using Idm.Application.Secrets;
using Idm.Domain.Grabber;
using Microsoft.Data.Sqlite;

namespace Idm.Infrastructure.Persistence;

/// <summary>
/// SQLite store for <see cref="GrabberProject"/> in the same database as downloads.
/// Passwords are not stored. A login keeps the user name and the vault identifier only.
/// When a vault is attached, removing the login or the project deletes that secret.
/// Delete removes the project row and does not remove download jobs.
/// </summary>
public sealed class SqliteGrabberProjectRepository : IGrabberProjectRepository
{
    private readonly IdmDb _database;
    private readonly ISecretStore? _secrets;

    /// <summary>
    /// Creates a store on an already opened database.
    /// <paramref name="secrets"/> deletes the vault entry when login data is removed.
    /// </summary>
    public SqliteGrabberProjectRepository(IdmDb database, ISecretStore? secrets = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
        _secrets = secrets;
        EnsureProjectColumns();
    }

    /// <inheritdoc />
    public void Save(GrabberProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var previous = _secrets is null ? null : ReadLoginSecretRefId(project.Id);
        using var transaction = _database.Connection.BeginTransaction();
        EnsureUniqueName(project, transaction);
        Upsert(project, transaction);
        transaction.Commit();
        DeleteReplacedSecret(previous, project.Login?.SecretRefId);
    }

    /// <inheritdoc />
    public GrabberProject? Get(Guid id)
    {
        using var command = CreateCommand();
        command.CommandText =
            """
            SELECT Id, Name, Description, StartPage, LoginUserName, LoginSecretRefId,
                   ExitPages, Template, SaveMode, ConvertLinks, OverwriteExisting,
                   PageFilters, FileFilters, MinimumFileBytes, MaximumFileBytes,
                   CurrentSiteDepth, OtherSitesDepth, StartAt, StopAt, RunState,
                   ExploreJavaScript
            FROM GrabberProjects
            WHERE Id = $id;
            """;
        AddText(command, "$id", FormatGuid(id));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadProject(reader) : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<GrabberProject> List()
    {
        using var command = CreateCommand();
        command.CommandText =
            """
            SELECT Id, Name, Description, StartPage, LoginUserName, LoginSecretRefId,
                   ExitPages, Template, SaveMode, ConvertLinks, OverwriteExisting,
                   PageFilters, FileFilters, MinimumFileBytes, MaximumFileBytes,
                   CurrentSiteDepth, OtherSitesDepth, StartAt, StopAt, RunState,
                   ExploreJavaScript
            FROM GrabberProjects
            ORDER BY Name COLLATE NOCASE, Id;
            """;
        using var reader = command.ExecuteReader();
        var projects = new List<GrabberProject>();
        while (reader.Read())
        {
            projects.Add(ReadProject(reader));
        }

        return projects;
    }

    /// <inheritdoc />
    public void Delete(Guid id)
    {
        var previous = _secrets is null ? null : ReadLoginSecretRefId(id);
        using var command = CreateCommand();
        command.CommandText = "DELETE FROM GrabberProjects WHERE Id = $id;";
        AddText(command, "$id", FormatGuid(id));
        command.ExecuteNonQuery();
        if (previous is not null)
        {
            _secrets?.Delete(previous);
        }
    }

    /// <inheritdoc />
    public void Schedule(Guid id, DateTimeOffset? startAt, DateTimeOffset? stopAt)
    {
        if (startAt > stopAt)
        {
            throw new ArgumentException("The schedule start is after the stop.", nameof(startAt));
        }

        using var command = CreateCommand();
        command.CommandText =
            """
            UPDATE GrabberProjects
            SET StartAt = $startAt,
                StopAt = $stopAt
            WHERE Id = $id;
            """;
        AddText(command, "$id", FormatGuid(id));
        AddText(command, "$startAt", FormatTimestamp(startAt));
        AddText(command, "$stopAt", FormatTimestamp(stopAt));
        if (command.ExecuteNonQuery() != 1)
        {
            throw new InvalidOperationException($"Grabber project '{FormatGuid(id)}' was not found.");
        }
    }

    /// <inheritdoc />
    public void ReplaceResults(Guid id, IReadOnlyList<string> urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        var copy = new string[urls.Count];
        for (var index = 0; index < urls.Count; index++)
        {
            var url = urls[index];
            if (string.IsNullOrWhiteSpace(url))
            {
                throw new ArgumentException("A result address is missing.", nameof(urls));
            }

            copy[index] = url;
        }

        using var command = CreateCommand();
        command.CommandText =
            """
            UPDATE GrabberProjects
            SET ResultsJson = $results
            WHERE Id = $id;
            """;
        AddText(command, "$id", FormatGuid(id));
        AddText(command, "$results", JsonSerializer.Serialize(copy));
        if (command.ExecuteNonQuery() != 1)
        {
            throw new InvalidOperationException($"Grabber project '{FormatGuid(id)}' was not found.");
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ListResults(Guid id)
    {
        using var command = CreateCommand();
        command.CommandText = "SELECT ResultsJson FROM GrabberProjects WHERE Id = $id;";
        AddText(command, "$id", FormatGuid(id));
        var value = command.ExecuteScalar();
        if (value is not string json)
        {
            throw new InvalidOperationException($"Grabber project '{FormatGuid(id)}' was not found.");
        }

        return ReadJsonList(json, "ResultsJson");
    }

    private void EnsureProjectColumns()
    {
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var command = CreateCommand())
        {
            command.CommandText = "PRAGMA table_info(GrabberProjects);";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                present.Add(reader.GetString(1));
            }
        }

        AddColumnIfMissing(
            present,
            "MinimumFileBytes",
            "ALTER TABLE GrabberProjects ADD COLUMN MinimumFileBytes INTEGER NULL;");
        AddColumnIfMissing(
            present,
            "MaximumFileBytes",
            "ALTER TABLE GrabberProjects ADD COLUMN MaximumFileBytes INTEGER NULL;");
        AddColumnIfMissing(
            present,
            "ResultsJson",
            "ALTER TABLE GrabberProjects ADD COLUMN ResultsJson TEXT NOT NULL DEFAULT '[]';");
        AddColumnIfMissing(
            present,
            "ExploreJavaScript",
            "ALTER TABLE GrabberProjects ADD COLUMN ExploreJavaScript INTEGER NOT NULL DEFAULT 0;");
    }

    private void AddColumnIfMissing(HashSet<string> present, string name, string sql)
    {
        if (present.Contains(name))
        {
            return;
        }

        using var command = CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private void EnsureUniqueName(GrabberProject project, SqliteTransaction transaction)
    {
        using var command = CreateCommand(transaction);
        command.CommandText = "SELECT Id, Name FROM GrabberProjects;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var id = ReadGuid(reader, 0);
            var name = reader.GetString(1);
            if (id != project.Id
                && string.Equals(name.Trim(), project.Name.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"A project named '{project.Name}' already exists.");
            }
        }
    }

    private void Upsert(GrabberProject project, SqliteTransaction transaction)
    {
        using var command = CreateCommand(transaction);
        command.CommandText =
            """
            INSERT INTO GrabberProjects (
                Id, Name, Description, StartPage, LoginUserName, LoginSecretRefId,
                ExitPages, Template, SaveMode, ConvertLinks, OverwriteExisting,
                PageFilters, FileFilters, MinimumFileBytes, MaximumFileBytes,
                CurrentSiteDepth, OtherSitesDepth, ExploreJavaScript, StartAt, StopAt, RunState, ResultsJson)
            VALUES (
                $id, $name, $description, $startPage, $loginUserName, $loginSecretRefId,
                $exitPages, $template, $saveMode, $convertLinks, $overwriteExisting,
                $pageFilters, $fileFilters, $minimumFileBytes, $maximumFileBytes,
                $currentSiteDepth, $otherSitesDepth, $exploreJavaScript, $startAt, $stopAt, $runState, '[]')
            ON CONFLICT (Id) DO UPDATE SET
                Name = excluded.Name,
                Description = excluded.Description,
                StartPage = excluded.StartPage,
                LoginUserName = excluded.LoginUserName,
                LoginSecretRefId = excluded.LoginSecretRefId,
                ExitPages = excluded.ExitPages,
                Template = excluded.Template,
                SaveMode = excluded.SaveMode,
                ConvertLinks = excluded.ConvertLinks,
                OverwriteExisting = excluded.OverwriteExisting,
                PageFilters = excluded.PageFilters,
                FileFilters = excluded.FileFilters,
                MinimumFileBytes = excluded.MinimumFileBytes,
                MaximumFileBytes = excluded.MaximumFileBytes,
                CurrentSiteDepth = excluded.CurrentSiteDepth,
                OtherSitesDepth = excluded.OtherSitesDepth,
                ExploreJavaScript = excluded.ExploreJavaScript,
                StartAt = excluded.StartAt,
                StopAt = excluded.StopAt,
                RunState = excluded.RunState;
            """;
        BindProject(command, project);
        command.ExecuteNonQuery();
    }

    private static void BindProject(SqliteCommand command, GrabberProject project)
    {
        AddText(command, "$id", FormatGuid(project.Id));
        AddText(command, "$name", project.Name);
        AddText(command, "$description", project.Description);
        AddText(command, "$startPage", project.StartPage);
        AddText(command, "$loginUserName", project.Login?.UserName);
        AddText(command, "$loginSecretRefId", project.Login?.SecretRefId);
        AddText(command, "$exitPages", JsonSerializer.Serialize(project.ExitPages));
        AddText(command, "$template", project.Template);
        AddText(command, "$saveMode", FormatEnum(project.SaveMode));
        AddInteger(command, "$convertLinks", project.ConvertLinks ? 1 : 0);
        AddInteger(command, "$overwriteExisting", project.OverwriteExisting ? 1 : 0);
        AddText(command, "$pageFilters", JsonSerializer.Serialize(project.PageFilters));
        AddText(command, "$fileFilters", JsonSerializer.Serialize(project.FileFilters));
        AddNullableInteger(command, "$minimumFileBytes", project.MinimumFileBytes);
        AddNullableInteger(command, "$maximumFileBytes", project.MaximumFileBytes);
        AddInteger(command, "$currentSiteDepth", project.CurrentSiteDepth);
        AddInteger(command, "$otherSitesDepth", project.OtherSitesDepth);
        AddInteger(command, "$exploreJavaScript", project.ExploreJavaScript ? 1 : 0);
        AddText(command, "$startAt", FormatTimestamp(project.StartAt));
        AddText(command, "$stopAt", FormatTimestamp(project.StopAt));
        AddText(command, "$runState", FormatEnum(project.RunState));
    }

    private static GrabberProject ReadProject(SqliteDataReader reader)
    {
        return new GrabberProject(
            ReadGuid(reader, 0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            ReadJsonList(reader.GetString(6), "ExitPages"),
            ParseEnum<GrabberSaveMode>(reader.GetString(8)),
            ReadFlag(reader, 9, "ConvertLinks"),
            ReadFlag(reader, 10, "OverwriteExisting"),
            ReadJsonList(reader.GetString(11), "PageFilters"),
            ReadJsonList(reader.GetString(12), "FileFilters"),
            reader.GetInt32(15),
            reader.GetInt32(16),
            ReadLogin(reader),
            ReadTemplate(reader),
            ReadTimestamp(reader, 17),
            ReadTimestamp(reader, 18),
            ParseEnum<GrabberRunState>(reader.GetString(19)),
            ReadNullableInt64(reader, 13),
            ReadNullableInt64(reader, 14),
            ReadFlag(reader, 20, "ExploreJavaScript"));
    }

    private static GrabberLogin? ReadLogin(SqliteDataReader reader)
    {
        var userName = ReadNullableString(reader, 4);
        var secretRefId = ReadNullableString(reader, 5);
        if (userName is null)
        {
            if (secretRefId is not null)
            {
                throw new InvalidDataException("A login secret is stored without a user name.");
            }

            return null;
        }

        return new GrabberLogin(userName, secretRefId);
    }

    private static string? ReadTemplate(SqliteDataReader reader)
    {
        var template = ReadNullableString(reader, 7);
        if (template is not null && string.IsNullOrWhiteSpace(template))
        {
            throw new InvalidDataException("Template is blank.");
        }

        return template;
    }

    private static IReadOnlyList<string> ReadJsonList(string json, string column)
    {
        try
        {
            var values = JsonSerializer.Deserialize<string[]>(json);
            if (values is null)
            {
                throw new InvalidDataException($"{column} is empty.");
            }

            foreach (var value in values)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    throw new InvalidDataException($"{column} contains a blank entry.");
                }
            }

            return values;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{column} is not a JSON list.", exception);
        }
    }

    private string? ReadLoginSecretRefId(Guid id)
    {
        using var command = CreateCommand();
        command.CommandText = "SELECT LoginSecretRefId FROM GrabberProjects WHERE Id = $id;";
        AddText(command, "$id", FormatGuid(id));
        var value = command.ExecuteScalar();
        return value is string text && text.Length > 0 ? text : null;
    }

    private void DeleteReplacedSecret(string? previous, string? current)
    {
        if (_secrets is null || string.IsNullOrEmpty(previous))
        {
            return;
        }

        if (string.Equals(previous, current, StringComparison.Ordinal))
        {
            return;
        }

        _secrets.Delete(previous);
    }

    private SqliteCommand CreateCommand(SqliteTransaction? transaction = null)
    {
        var command = _database.Connection.CreateCommand();
        command.Transaction = transaction;
        return command;
    }

    private static void AddText(SqliteCommand command, string name, string? value)
    {
        command.Parameters.Add(name, SqliteType.Text).Value = value is null ? DBNull.Value : value;
    }

    private static void AddInteger(SqliteCommand command, string name, long value)
    {
        command.Parameters.Add(name, SqliteType.Integer).Value = value;
    }

    private static void AddNullableInteger(SqliteCommand command, string name, long? value)
    {
        command.Parameters.Add(name, SqliteType.Integer).Value = value is null ? DBNull.Value : value.Value;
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

    private static string? ReadNullableString(SqliteDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static long? ReadNullableInt64(SqliteDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);

    private static bool ReadFlag(SqliteDataReader reader, int ordinal, string column)
    {
        var value = reader.GetInt64(ordinal);
        return value switch
        {
            0 => false,
            1 => true,
            _ => throw new InvalidDataException($"Unexpected {column} value '{value.ToString(CultureInfo.InvariantCulture)}'."),
        };
    }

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
