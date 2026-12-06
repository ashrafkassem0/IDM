using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Idm.Application.Downloads;
using Idm.Application.Grabber;
using Idm.Application.Secrets;
using Idm.Domain.Downloads;
using Idm.Domain.Grabber;
using Idm.Infrastructure.Persistence;
using Idm.Infrastructure.Secrets;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.Infrastructure.Tests.Secrets;

public sealed class DpapiSecretStoreTests : IDisposable
{
    private const string SecretText = "N7m-site-proxy-vault-sentinel";

    private readonly string _root;
    private readonly string _blobs;
    private readonly string _database;

    public DpapiSecretStoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "idm-vault-" + Guid.NewGuid().ToString("N"));
        _blobs = Path.Combine(_root, "blobs");
        _database = Path.Combine(_root, "idm.sqlite");
        Directory.CreateDirectory(_blobs);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void RoundtripOnWindowsReturnsTheSameText()
    {
        var logger = new RecordingLogger();
        ISecretStore store = new DpapiSecretStore(_blobs, logger);

        var id = store.Save(SecretText);

        Assert.Equal(SecretText, store.Read(id));
        Assert.Empty(logger.Messages);
        var blob = File.ReadAllBytes(Path.Combine(_blobs, id + ".bin"));
        Assert.False(ContainsBytes(blob, Encoding.UTF8.GetBytes(SecretText)));
    }

    [Fact]
    public void DownloadsRowOmitsTheSecretText()
    {
        var logger = new RecordingLogger();
        ISecretStore store = new DpapiSecretStore(_blobs, logger);
        var job = Job();

        string id;
        using (var db = new IdmDb(_database))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            var login = new DownloadLogin(store, repository);
            id = login.Remember(job, [], SecretText);

            Assert.Equal(SecretText, store.Read(id));
            Assert.Equal(id, repository.GetById(job.Id)!.Value.Job.SecretRefId);

            var dump = DumpDownloadsRow(db, job.Id);
            Assert.Contains(id, dump, StringComparison.Ordinal);
            Assert.DoesNotContain(SecretText, dump, StringComparison.Ordinal);
            Assert.DoesNotContain("password", DumpColumnNames(db), StringComparison.OrdinalIgnoreCase);
            Checkpoint(db);
        }

        Assert.Empty(logger.Messages);
        AssertDatabaseOmitsSecretAndContains(id);
    }

    [Fact]
    public void DeletingLoginDataDeletesTheSecret()
    {
        var logger = new RecordingLogger();
        ISecretStore store = new DpapiSecretStore(_blobs, logger);
        var job = Job();
        string id;

        using (var db = new IdmDb(_database))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            var login = new DownloadLogin(store, repository);
            id = login.Remember(job, [], SecretText);
            login.Forget(job, []);

            Assert.Null(job.SecretRefId);
            Assert.Null(repository.GetById(job.Id)!.Value.Job.SecretRefId);
            var dump = DumpDownloadsRow(db, job.Id);
            Assert.DoesNotContain(SecretText, dump, StringComparison.Ordinal);
            Assert.DoesNotContain(id, dump, StringComparison.Ordinal);
            Checkpoint(db);
        }

        Assert.False(File.Exists(Path.Combine(_blobs, id + ".bin")));
        var error = Assert.Throws<SecretStoreException>(() => store.Read(id));
        Assert.Equal(SecretStoreException.ReadFailedMessage, error.Message);
        Assert.DoesNotContain(SecretText, error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(logger.Messages, message => message.Contains(SecretText, StringComparison.Ordinal));
        AssertDatabaseOmitsSecret();
    }

    [Fact]
    public void ClearingGrabberLoginDeletesTheSecret()
    {
        var logger = new RecordingLogger();
        ISecretStore store = new DpapiSecretStore(_blobs, logger);
        var id = store.Save(SecretText);

        using (var db = new IdmDb(_database))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db, store);
            repository.Save(Project(new GrabberLogin("ada", id)));
            repository.Save(Project(login: null));

            var stored = repository.Get(ProjectId);
            Assert.NotNull(stored);
            Assert.Null(stored.Login);
            Checkpoint(db);
        }

        Assert.False(File.Exists(Path.Combine(_blobs, id + ".bin")));
        var error = Assert.Throws<SecretStoreException>(() => store.Read(id));
        Assert.Equal(SecretStoreException.ReadFailedMessage, error.Message);
        Assert.DoesNotContain(SecretText, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(logger.Messages, message => message.Contains(SecretText, StringComparison.Ordinal));
        AssertDatabaseOmitsSecret();
    }

    [Fact]
    public void ProtectionFailureIsAUserMessageAndWritesNoSecret()
    {
        var logger = new RecordingLogger();
        ISecretStore store = new DpapiSecretStore(
            _blobs,
            logger,
            _ => throw new CryptographicException("The vault rejected the call."),
            _ => throw new CryptographicException("The vault rejected the call."));
        var job = Job();

        using (var db = new IdmDb(_database))
        {
            IDownloadRepository repository = new SqliteDownloadRepository(db);
            repository.Add(job, []);
            var login = new DownloadLogin(store, repository);

            var error = Assert.Throws<SecretStoreException>(() => login.Remember(job, [], SecretText));

            Assert.Equal(SecretStoreException.SaveFailedMessage, error.Message);
            Assert.DoesNotContain(SecretText, error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(SecretText, error.ToString(), StringComparison.Ordinal);
            Assert.Null(job.SecretRefId);
            Assert.Null(repository.GetById(job.Id)!.Value.Job.SecretRefId);
            var dump = DumpDownloadsRow(db, job.Id);
            Assert.DoesNotContain(SecretText, dump, StringComparison.Ordinal);
            Checkpoint(db);
        }

        var logged = Assert.Single(logger.Messages);
        Assert.Equal(SecretStoreException.SaveFailedMessage, logged);
        Assert.DoesNotContain(SecretText, logged, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_blobs));
        AssertDatabaseOmitsSecret();
    }

    private static Guid ProjectId => Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    private static DownloadJob Job()
    {
        return new DownloadJob(
            Guid.Parse("6f1e0c2a-7b3d-4e5f-9a10-112233445566"),
            "https://example.com/archive.bin",
            "archive.bin.part",
            "archive.bin",
            DownloadProtocol.Https);
    }

    private static GrabberProject Project(GrabberLogin? login)
    {
        return new GrabberProject(
            ProjectId,
            "Docs",
            "Offline copy",
            "https://example.com/start",
            ["https://example.com/logout"],
            GrabberSaveMode.ByCategory,
            convertLinks: false,
            overwriteExisting: false,
            ["*"],
            ["*.bin"],
            currentSiteDepth: 1,
            otherSitesDepth: 0,
            login: login);
    }

    private static string DumpDownloadsRow(IdmDb db, Guid id)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = "SELECT * FROM Downloads WHERE Id = $id;";
        command.Parameters.Add("$id", SqliteType.Text).Value = id.ToString("D", CultureInfo.InvariantCulture);
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        var dump = new StringBuilder();
        for (var ordinal = 0; ordinal < reader.FieldCount; ordinal++)
        {
            dump.Append(reader.GetName(ordinal));
            dump.Append('=');
            if (!reader.IsDBNull(ordinal))
            {
                dump.Append(reader.GetValue(ordinal));
            }

            dump.Append('\n');
        }

        Assert.False(reader.Read());
        return dump.ToString();
    }

    private static string DumpColumnNames(IdmDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('Downloads');";
        using var reader = command.ExecuteReader();
        var names = new StringBuilder();
        while (reader.Read())
        {
            names.Append(reader.GetString(0));
            names.Append('\n');
        }

        return names.ToString();
    }

    private static void Checkpoint(IdmDb db)
    {
        using var command = db.Connection.CreateCommand();
        command.CommandText = "PRAGMA wal_checkpoint(FULL);";
        command.ExecuteNonQuery();
    }

    private void AssertDatabaseOmitsSecretAndContains(string id)
    {
        Assert.True(ScanDatabase(id));
    }

    private void AssertDatabaseOmitsSecret()
    {
        _ = ScanDatabase(id: null);
    }

    private bool ScanDatabase(string? id)
    {
        SqliteConnection.ClearAllPools();
        var foundId = false;
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _database + suffix;
            if (!File.Exists(path))
            {
                continue;
            }

            var bytes = File.ReadAllBytes(path);
            Assert.DoesNotContain(SecretText, Encoding.Latin1.GetString(bytes), StringComparison.Ordinal);
            Assert.False(ContainsBytes(bytes, Encoding.Unicode.GetBytes(SecretText)));
            if (id is not null && ContainsBytes(bytes, Encoding.UTF8.GetBytes(id)))
            {
                foundId = true;
            }
        }

        return foundId;
    }

    private static bool ContainsBytes(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length)
        {
            return false;
        }

        for (var index = 0; index <= haystack.Length - needle.Length; index++)
        {
            if (haystack.AsSpan(index, needle.Length).SequenceEqual(needle))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class RecordingLogger : ISecretLogger
    {
        public List<string> Messages { get; } = [];

        public void Report(string message)
        {
            Messages.Add(message);
        }
    }
}
