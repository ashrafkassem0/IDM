using System.Globalization;
using System.Text;
using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Idm.Domain.Settings;
using Idm.Infrastructure.Persistence;
using Idm.Infrastructure.Scanning;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.Infrastructure.Tests.Scanning;

public sealed class AntivirusHookTests : IDisposable
{
    private readonly List<string> _roots = [];

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var root in _roots)
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void CmdExitZeroPassesTheFileAsItsOwnArgumentAndLeavesTheFile()
    {
        var payload = new byte[] { 9, 8, 7, 6 };
        var arranged = Arrange(payload, exitCode: 0);
        try
        {
            var stored = Run(arranged);

            Assert.Equal(payload, File.ReadAllBytes(arranged.FinalPath));
            Assert.Equal(arranged.FinalPath, ReadCapturedArgument(arranged.Root));
            Assert.Equal("Exit code 0", arranged.Job.ScanResult);
            Assert.Equal("Exit code 0", stored.ScanResult);
            Assert.Equal(DownloadState.Completed, arranged.Job.State);
            Assert.Equal(DownloadState.Completed, stored.State);
            Assert.NotEqual(DownloadState.Downloading, arranged.Job.State);
            AssertPassedAsItsOwnArgument(arranged.Hook, arranged.FinalPath, arranged.Job.Url);
        }
        finally
        {
            arranged.Database.Dispose();
        }
    }

    [Fact]
    public void NonZeroExitLeavesTheFileAndDoesNotReturnToDownloading()
    {
        var payload = new byte[] { 4, 5, 6 };
        var arranged = Arrange(payload, exitCode: 1);
        try
        {
            var stored = Run(arranged);

            Assert.Equal(payload, File.ReadAllBytes(arranged.FinalPath));
            Assert.Equal(arranged.FinalPath, ReadCapturedArgument(arranged.Root));
            Assert.Equal("Exit code 1", arranged.Job.ScanResult);
            Assert.Equal("Exit code 1", stored.ScanResult);
            Assert.NotEqual(DownloadState.Downloading, arranged.Job.State);
            Assert.NotEqual(DownloadState.Downloading, stored.State);
            Assert.Equal(DownloadState.Completed, stored.State);
            AssertPassedAsItsOwnArgument(arranged.Hook, arranged.FinalPath, arranged.Job.Url);
        }
        finally
        {
            arranged.Database.Dispose();
        }
    }

    [Fact]
    public void MissingArgumentTemplatePassesThePathAsOneArgumentAndLeavesTheFile()
    {
        var payload = new byte[] { 1, 1, 2 };
        var arranged = Arrange(payload, exitCode: 0, template: null, executable: HostnamePath());
        try
        {
            var stored = Run(arranged);

            Assert.Equal(payload, File.ReadAllBytes(arranged.FinalPath));
            Assert.Equal(DownloadState.Completed, stored.State);
            Assert.NotEqual(DownloadState.Downloading, stored.State);
            Assert.NotNull(arranged.Hook.LastStartInfo);
            Assert.False(arranged.Hook.LastStartInfo.UseShellExecute);
            Assert.Equal(arranged.FinalPath, Assert.Single(arranged.Hook.LastStartInfo.ArgumentList));
            Assert.StartsWith("Exit code ", stored.ScanResult, StringComparison.Ordinal);
            Assert.DoesNotContain(arranged.Job.Url, arranged.Hook.LastStartInfo.ArgumentList);
        }
        finally
        {
            arranged.Database.Dispose();
        }
    }

    private static void AssertPassedAsItsOwnArgument(AntivirusHook hook, string finalPath, string url)
    {
        var start = hook.LastStartInfo;
        Assert.NotNull(start);
        Assert.False(start.UseShellExecute);
        Assert.Equal("/c", start.ArgumentList[0]);
        Assert.Equal(finalPath, Assert.Single(start.ArgumentList, argument => argument == finalPath));
        Assert.DoesNotContain(
            start.ArgumentList,
            argument => argument.Contains(finalPath, StringComparison.Ordinal)
                && !string.Equals(argument, finalPath, StringComparison.Ordinal));
        Assert.DoesNotContain(url, start.ArgumentList);
    }

    private DownloadJob Run(Arranged arranged)
    {
        arranged.Events.PublishCompleted(arranged.Job, arranged.FinalPath, virusScanningEnabled: true);
        var stored = arranged.Repository.GetById(arranged.Job.Id);
        Assert.NotNull(stored);
        return stored.Value.Job;
    }

    private Arranged Arrange(byte[] payload, int exitCode, string? template = "", string? executable = null)
    {
        var root = Directory.CreateTempSubdirectory("idmav" + Guid.NewGuid().ToString("N")).FullName;
        _roots.Add(root);
        var folder = Path.Combine(root, "category folder");
        Directory.CreateDirectory(folder);
        var finalPath = Path.Combine(folder, "scan target.bin");
        File.WriteAllBytes(finalPath, payload);

        var batPath = Path.Combine(root, "record.bat");
        File.WriteAllText(
            batPath,
            "@echo off\r\n>\"%~dp0captured.txt\" echo(%~1\r\nexit /b " + exitCode.ToString(CultureInfo.InvariantCulture) + "\r\n",
            Encoding.ASCII);

        var argumentTemplate = template is null
            ? null
            : template.Length == 0
                ? "/c \"" + batPath + "\" " + AntivirusHook.FileToken
                : template;
        var scanner = executable ?? CmdPath();

        var database = new IdmDb(Path.Combine(root, "idm.sqlite"));
        var settings = new SqliteSettingsStore(database);
        settings.Save(new AppSettings(
            [],
            [],
            [],
            quota: null,
            AppTheme.Light,
            silentMode: false,
            antivirusExecutablePath: scanner,
            antivirusArgumentTemplate: argumentTemplate));
        var repository = new SqliteDownloadRepository(database);
        var job = new DownloadJob(
            Guid.NewGuid(),
            "https://example.com/payload.bin",
            Path.Combine(root, "part.bin"),
            finalPath,
            DownloadProtocol.Https,
            DownloadState.Assembling,
            totalBytes: payload.Length,
            receivedBytes: payload.Length);
        repository.Add(job, []);
        var events = new DownloadEvents(new IgnoringLogger());
        var hook = new AntivirusHook(events, settings, repository);
        return new Arranged(root, finalPath, database, repository, events, job, hook);
    }

    private static string ReadCapturedArgument(string root)
    {
        var captured = File.ReadAllText(Path.Combine(root, "captured.txt")).Trim();
        return captured;
    }

    private static string CmdPath() => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    private static string HostnamePath() => Path.Combine(Environment.SystemDirectory, "hostname.exe");

    private sealed class Arranged(
        string root,
        string finalPath,
        IdmDb database,
        SqliteDownloadRepository repository,
        DownloadEvents events,
        DownloadJob job,
        AntivirusHook hook)
    {
        public string Root { get; } = root;

        public string FinalPath { get; } = finalPath;

        public IdmDb Database { get; } = database;

        public SqliteDownloadRepository Repository { get; } = repository;

        public DownloadEvents Events { get; } = events;

        public DownloadJob Job { get; } = job;

        public AntivirusHook Hook { get; } = hook;
    }

    private sealed class IgnoringLogger : IDownloadEventLogger
    {
        public void LogError(string message, Exception error)
        {
            ArgumentNullException.ThrowIfNull(message);
            ArgumentNullException.ThrowIfNull(error);
        }
    }
}
