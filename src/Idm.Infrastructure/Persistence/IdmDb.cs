using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Idm.Infrastructure.Persistence;

/// <summary>
/// Opens one SQLite database file, enables foreign keys and WAL, and applies the V1 schema once.
/// </summary>
public sealed class IdmDb : IDisposable
{
    public const int CurrentVersion = 1;

    private const string MigrationResourceName = "Idm.Infrastructure.Persistence.Migrations.V1.sql";

    private readonly SqliteConnection _connection;

    /// <summary>
    /// Opens <paramref name="databasePath"/>, creating the file and its folder when they are missing.
    /// </summary>
    public IdmDb(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };

        _connection = new SqliteConnection(builder.ConnectionString);
        _connection.Open();
        try
        {
            ApplyPragmas();
            Migrate();
        }
        catch
        {
            _connection.Dispose();
            throw;
        }
    }

    /// <summary>The open connection. Foreign keys and WAL are already set.</summary>
    public SqliteConnection Connection => _connection;

    /// <summary>Closes the database connection.</summary>
    public void Dispose() => _connection.Dispose();

    private void ApplyPragmas()
    {
        Execute("PRAGMA foreign_keys = ON;");

        using var command = _connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode = WAL;";
        var mode = command.ExecuteScalar() as string;
        if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"SQLite journal mode is '{mode}', expected wal.");
        }
    }

    private void Migrate()
    {
        if (ReadSchemaVersion() >= CurrentVersion)
        {
            return;
        }

        using var transaction = _connection.BeginTransaction();
        ExecuteScript(LoadMigrationScript(), transaction);
        SetSchemaVersion(CurrentVersion, transaction);
        transaction.Commit();
    }

    private int ReadSchemaVersion()
    {
        var exists = Scalar(
            """
            SELECT COUNT(*)
            FROM sqlite_master
            WHERE type = 'table' AND name = 'SchemaVersion';
            """);
        if (Convert.ToInt32(exists, CultureInfo.InvariantCulture) == 0)
        {
            return 0;
        }

        var version = Scalar("SELECT MAX(Version) FROM SchemaVersion;");
        if (version is null or DBNull)
        {
            return 0;
        }

        return Convert.ToInt32(version, CultureInfo.InvariantCulture);
    }

    private void SetSchemaVersion(int version, SqliteTransaction transaction)
    {
        Execute("DELETE FROM SchemaVersion;", transaction);

        using var insert = _connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = "INSERT INTO SchemaVersion (Version) VALUES ($version);";
        insert.Parameters.Add("$version", SqliteType.Integer).Value = version;
        insert.ExecuteNonQuery();
    }

    private void ExecuteScript(string script, SqliteTransaction transaction)
    {
        foreach (var statement in SplitStatements(script))
        {
            Execute(statement, transaction);
        }
    }

    private void Execute(string sql, SqliteTransaction? transaction = null)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static string LoadMigrationScript()
    {
        var outputPath = Path.Combine(AppContext.BaseDirectory, "Persistence", "Migrations", "V1.sql");
        if (File.Exists(outputPath))
        {
            return File.ReadAllText(outputPath);
        }

        using var stream = typeof(IdmDb).Assembly.GetManifestResourceStream(MigrationResourceName);
        if (stream is null)
        {
            throw new FileNotFoundException(
                "V1 migration script was not found in the output directory or the assembly.",
                outputPath);
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static List<string> SplitStatements(string script)
    {
        var statements = new List<string>();
        var current = new StringBuilder();
        foreach (var rawLine in script.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            current.AppendLine(line);
            if (!trimmed.EndsWith(';'))
            {
                continue;
            }

            var statement = current.ToString().Trim();
            current.Clear();
            if (statement.Length > 1)
            {
                statements.Add(statement);
            }
        }

        var tail = current.ToString().Trim();
        if (tail.Length > 0)
        {
            statements.Add(tail);
        }

        return statements;
    }
}
