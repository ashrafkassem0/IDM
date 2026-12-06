using System.Text.Json;
using System.Text.Json.Serialization;
using Idm.Application.Settings;
using Idm.Domain.Grabber;
using Idm.Domain.Settings;
using Microsoft.Data.Sqlite;

namespace Idm.Infrastructure.Persistence;

/// <summary>
/// Stores each product setting as one JSON value in the Settings table.
/// A missing or corrupt value returns that key's default and leaves every other row unchanged.
/// Cookies and passwords are not stored.
/// </summary>
public sealed class SqliteSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private readonly IdmDb _database;

    /// <summary>Creates a store on an already opened database.</summary>
    public SqliteSettingsStore(IdmDb database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <inheritdoc />
    public AppSettings Load()
    {
        var rows = ReadRows();
        return new AppSettings(
            ReadStringList(rows, SettingsKeys.CaptureExtensions),
            ReadStringList(rows, SettingsKeys.SitesNoAutoStart),
            ReadConnectionExceptions(rows),
            ReadQuota(rows),
            ReadTheme(rows),
            ReadSilentMode(rows),
            ReadConnectionTimeout(rows),
            ReadGlobalConnectionLimit(rows),
            ReadSoundPath(rows, SettingsKeys.CompletionSound),
            ReadSoundPath(rows, SettingsKeys.FailureSound),
            ReadCaptureKey(rows, SettingsKeys.ForceCaptureKey, AppSettings.DefaultForceCaptureKey),
            ReadCaptureKey(rows, SettingsKeys.PreventCaptureKey, AppSettings.DefaultPreventCaptureKey),
            ReadUserTemplates(rows),
            ReadStringList(rows, SettingsKeys.ProxyBypass),
            ReadOptionalText(rows, SettingsKeys.ProxyScript),
            ReadOptionalText(rows, SettingsKeys.SystemProxy),
            ReadSchemeProxies(rows),
            ReadOptionalText(rows, SettingsKeys.AntivirusExecutable),
            ReadOptionalText(rows, SettingsKeys.AntivirusArguments));
    }

    /// <inheritdoc />
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        using var transaction = _database.Connection.BeginTransaction();
        Write(SettingsKeys.CaptureExtensions, JsonSerializer.Serialize(settings.CaptureExtensions, JsonOptions), transaction);
        Write(SettingsKeys.SitesNoAutoStart, JsonSerializer.Serialize(settings.SiteExceptions, JsonOptions), transaction);
        Write(SettingsKeys.ConnectionExceptions, JsonSerializer.Serialize(settings.ConnectionExceptions, JsonOptions), transaction);
        Write(SettingsKeys.ConnectionTimeout, JsonSerializer.Serialize(settings.ConnectionTimeout, JsonOptions), transaction);
        Write(SettingsKeys.GlobalConnectionLimit, JsonSerializer.Serialize(settings.GlobalConnectionLimit, JsonOptions), transaction);
        Write(SettingsKeys.Quota, JsonSerializer.Serialize(settings.Quota, JsonOptions), transaction);
        Write(SettingsKeys.SilentMode, JsonSerializer.Serialize(settings.SilentMode, JsonOptions), transaction);
        Write(SettingsKeys.Theme, JsonSerializer.Serialize(settings.Theme, JsonOptions), transaction);
        Write(SettingsKeys.CompletionSound, JsonSerializer.Serialize(settings.CompletionSoundPath, JsonOptions), transaction);
        Write(SettingsKeys.FailureSound, JsonSerializer.Serialize(settings.FailureSoundPath, JsonOptions), transaction);
        Write(SettingsKeys.ForceCaptureKey, JsonSerializer.Serialize(settings.ForceCaptureKey, JsonOptions), transaction);
        Write(SettingsKeys.PreventCaptureKey, JsonSerializer.Serialize(settings.PreventCaptureKey, JsonOptions), transaction);
        Write(SettingsKeys.UserProjectTemplates, JsonSerializer.Serialize(settings.UserTemplates, JsonOptions), transaction);
        Write(SettingsKeys.ProxyBypass, JsonSerializer.Serialize(settings.ProxyBypass, JsonOptions), transaction);
        Write(SettingsKeys.ProxyScript, JsonSerializer.Serialize(settings.ProxyScript, JsonOptions), transaction);
        Write(SettingsKeys.SystemProxy, JsonSerializer.Serialize(settings.SystemProxy, JsonOptions), transaction);
        Write(SettingsKeys.SchemeProxies, JsonSerializer.Serialize(settings.SchemeProxies, JsonOptions), transaction);
        Write(SettingsKeys.AntivirusExecutable, JsonSerializer.Serialize(settings.AntivirusExecutablePath, JsonOptions), transaction);
        Write(SettingsKeys.AntivirusArguments, JsonSerializer.Serialize(settings.AntivirusArgumentTemplate, JsonOptions), transaction);
        transaction.Commit();
    }

    private Dictionary<string, string> ReadRows()
    {
        using var command = _database.Connection.CreateCommand();
        command.CommandText =
            """
            SELECT "Key", "Value"
            FROM Settings;
            """;

        using var reader = command.ExecuteReader();
        var rows = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.Read())
        {
            if (reader.IsDBNull(0))
            {
                continue;
            }

            var key = reader.GetString(0);
            rows[key] = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
        }

        return rows;
    }

    private void Write(string key, string json, SqliteTransaction transaction)
    {
        using var command = _database.Connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO Settings ("Key", "Value")
            VALUES ($key, $value)
            ON CONFLICT ("Key") DO UPDATE SET "Value" = excluded."Value";
            """;
        command.Parameters.Add("$key", SqliteType.Text).Value = key;
        command.Parameters.Add("$value", SqliteType.Text).Value = json;
        command.ExecuteNonQuery();
    }

    private static IReadOnlyList<string> ReadStringList(IReadOnlyDictionary<string, string> rows, string key)
    {
        if (!TryRead(rows, key, out string[]? values) || values is null || HasBlank(values))
        {
            return [];
        }

        return values;
    }

    private static IReadOnlyList<ProjectTemplate> ReadUserTemplates(IReadOnlyDictionary<string, string> rows)
    {
        if (!TryRead(rows, SettingsKeys.UserProjectTemplates, out List<ProjectTemplate>? values) || values is null)
        {
            return [];
        }

        try
        {
            return ProjectTemplate.Snapshot(values);
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            return [];
        }
    }

    private static IReadOnlyList<SchemeProxy> ReadSchemeProxies(IReadOnlyDictionary<string, string> rows)
    {
        if (!TryRead(rows, SettingsKeys.SchemeProxies, out List<SchemeProxy>? values) || values is null || HasNull(values))
        {
            return [];
        }

        return values;
    }

    private static IReadOnlyList<HostConnectionLimit> ReadConnectionExceptions(IReadOnlyDictionary<string, string> rows)
    {
        if (!TryRead(rows, SettingsKeys.ConnectionExceptions, out List<HostConnectionLimit>? values) || values is null)
        {
            return [];
        }

        return values;
    }

    private static Quota? ReadQuota(IReadOnlyDictionary<string, string> rows)
    {
        if (!rows.TryGetValue(SettingsKeys.Quota, out var json))
        {
            return null;
        }

        if (!TryRead(json, out Quota? quota))
        {
            return null;
        }

        return quota;
    }

    private static AppTheme ReadTheme(IReadOnlyDictionary<string, string> rows)
    {
        if (!TryRead(rows, SettingsKeys.Theme, out AppTheme theme) || !Enum.IsDefined(theme))
        {
            return AppTheme.Light;
        }

        return theme;
    }

    private static string ReadCaptureKey(IReadOnlyDictionary<string, string> rows, string key, string fallback)
    {
        if (!TryRead(rows, key, out string? value) || string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        return value.Trim();
    }

    private static string ReadOptionalText(IReadOnlyDictionary<string, string> rows, string key)
    {
        if (!TryRead(rows, key, out string? value) || string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return value.Trim();
    }

    private static string ReadSoundPath(IReadOnlyDictionary<string, string> rows, string key)
    {
        if (!TryRead(rows, key, out string? path) || string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        return path.Trim();
    }

    private static bool ReadSilentMode(IReadOnlyDictionary<string, string> rows)
    {
        if (!TryRead(rows, SettingsKeys.SilentMode, out bool silentMode))
        {
            return false;
        }

        return silentMode;
    }

    private static TimeSpan ReadConnectionTimeout(IReadOnlyDictionary<string, string> rows)
    {
        if (!TryRead(rows, SettingsKeys.ConnectionTimeout, out TimeSpan timeout) || timeout <= TimeSpan.Zero)
        {
            return AppSettings.DefaultConnectionTimeout;
        }

        return timeout;
    }

    private static int ReadGlobalConnectionLimit(IReadOnlyDictionary<string, string> rows)
    {
        if (!TryRead(rows, SettingsKeys.GlobalConnectionLimit, out int limit) || limit < 1)
        {
            return AppSettings.DefaultGlobalConnectionLimit;
        }

        return limit;
    }

    private static bool TryRead<T>(IReadOnlyDictionary<string, string> rows, string key, out T? value)
    {
        value = default;
        return rows.TryGetValue(key, out var json) && TryRead(json, out value);
    }

    private static bool TryRead<T>(string json, out T? value)
    {
        try
        {
            value = JsonSerializer.Deserialize<T>(json, JsonOptions);
            return true;
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            value = default;
            return false;
        }
    }

    private static bool HasNull(List<SchemeProxy> values)
    {
        foreach (var value in values)
        {
            if (value is null)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasBlank(string[] values)
    {
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUnreadable(Exception exception)
        => exception is JsonException
            or ArgumentException
            or FormatException
            or InvalidOperationException
            or NotSupportedException
            or OverflowException;
}
