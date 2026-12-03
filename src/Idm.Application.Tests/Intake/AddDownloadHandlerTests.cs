using System.IO;
using Idm.Application.Downloads;
using Idm.Application.Intake;
using Idm.Domain.Downloads;
using Idm.Domain.Intake;
using Xunit;

namespace Idm.Application.Tests.Intake;

public class AddDownloadHandlerTests
{
    [Fact]
    public void ValidHttpsAddressCreatesOneJob()
    {
        var repository = new MemoryRepository();
        var handler = new AddDownloadHandler(repository);
        var categoryId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var finalPath = Path.Combine(Path.GetTempPath(), "idm-add-url", "a.bin");
        var intent = new DownloadIntent("https://example.com/a.bin", IntentSource.Manual);

        var decision = handler.Evaluate(intent, silentMode: false);
        Assert.True(decision.Succeeded);
        Assert.Empty(repository.List());

        var result = handler.Create(intent, new DownloadTarget(finalPath, categoryId));

        Assert.True(result.Succeeded);
        Assert.Empty(result.ErrorKeys);
        var job = Assert.Single(repository.List());
        Assert.Same(result.Job, job);
        Assert.Equal("https://example.com/a.bin", job.Url);
        Assert.Equal(DownloadProtocol.Https, job.Protocol);
        Assert.Equal(DownloadState.Created, job.State);
        Assert.Equal(categoryId, job.CategoryId);
        Assert.Equal(finalPath, job.FinalPath);
        Assert.Equal(finalPath + ".part", job.TempPath);
        Assert.Null(job.QueueId);
    }

    [Fact]
    public void JavascriptAddressCreatesNoRow()
    {
        var repository = new MemoryRepository();
        var handler = new AddDownloadHandler(repository);
        var intent = new DownloadIntent("javascript:alert(1)", IntentSource.Manual);
        var target = new DownloadTarget(
            Path.Combine(Path.GetTempPath(), "idm-add-url", "rejected.bin"),
            Guid.NewGuid());

        var decision = handler.Evaluate(intent, silentMode: false);
        var result = handler.Create(intent, target);

        Assert.False(decision.Succeeded);
        Assert.Null(decision.Intent);
        Assert.Null(decision.Dialogs);
        Assert.Equal(
            [AddDownloadErrors.SchemeNotAllowed, AddDownloadErrors.EmptyHost],
            decision.ErrorKeys);
        Assert.False(result.Succeeded);
        Assert.Null(result.Job);
        Assert.Equal(decision.ErrorKeys, result.ErrorKeys);
        Assert.Empty(repository.List());
    }

    [Fact]
    public void EvaluateChoosesTheFileInfoDialogOrSilentModeWithoutInserting()
    {
        var repository = new MemoryRepository();
        var handler = new AddDownloadHandler(repository);
        var intent = new DownloadIntent("https://example.com/a.bin", IntentSource.Manual);

        var shown = handler.Evaluate(intent, silentMode: false);
        Assert.True(shown.Succeeded);
        Assert.NotNull(shown.Dialogs);
        Assert.True(shown.Dialogs.ShowFileInfo);

        var hidden = handler.Evaluate(intent, silentMode: true);
        Assert.True(hidden.Succeeded);
        Assert.NotNull(hidden.Dialogs);
        Assert.False(hidden.Dialogs.ShowFileInfo);
        Assert.False(hidden.Dialogs.ShowProgress);
        Assert.False(hidden.Dialogs.ShowCompletion);
        Assert.Empty(repository.List());
    }

    [Fact]
    public void OnlyTheHandlerConstructsAJobFromAnIntent()
    {
        var root = FindProjectRoot("Idm.Application");
        string? constructor = null;
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file))
            {
                continue;
            }

            var source = File.ReadAllText(file);
            if (!source.Contains("new DownloadJob", StringComparison.Ordinal))
            {
                continue;
            }

            Assert.Null(constructor);
            constructor = file;
            Assert.DoesNotContain("Microsoft.Data.Sqlite", source, StringComparison.Ordinal);
            Assert.DoesNotContain("SqliteConnection", source, StringComparison.Ordinal);
            Assert.DoesNotContain("System.Windows", source, StringComparison.Ordinal);
        }

        Assert.NotNull(constructor);
        Assert.EndsWith(
            Path.Combine("Intake", "AddDownloadHandler.cs"),
            constructor,
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBuildOutput(string file)
    {
        return file.Contains(
                $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                StringComparison.OrdinalIgnoreCase)
            || file.Contains(
                $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                StringComparison.OrdinalIgnoreCase);
    }

    private static string FindProjectRoot(string projectName)
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var current = new DirectoryInfo(start);
            while (current is not null)
            {
                var direct = Path.Combine(current.FullName, projectName, projectName + ".csproj");
                if (File.Exists(direct))
                {
                    return Path.Combine(current.FullName, projectName);
                }

                var nested = Path.Combine(current.FullName, "src", projectName, projectName + ".csproj");
                if (File.Exists(nested))
                {
                    return Path.Combine(current.FullName, "src", projectName);
                }

                current = current.Parent;
            }
        }

        throw new InvalidOperationException(projectName + " sources were not found.");
    }

    private sealed class MemoryRepository : IDownloadRepository
    {
        private readonly Dictionary<Guid, DownloadJob> _jobs = [];

        public void Add(DownloadJob job, IReadOnlyList<Segment> segments)
        {
            ArgumentNullException.ThrowIfNull(job);
            ArgumentNullException.ThrowIfNull(segments);
            _jobs.Add(job.Id, job);
        }

        public void Update(DownloadJob job, IReadOnlyList<Segment> segments)
            => throw new NotSupportedException();

        public void Remove(Guid id) => throw new NotSupportedException();

        public (DownloadJob Job, IReadOnlyList<Segment> Segments)? GetById(Guid id)
            => throw new NotSupportedException();

        public IReadOnlyList<DownloadJob> ListByState(DownloadState state)
            => throw new NotSupportedException();

        public IReadOnlyList<DownloadJob> List()
        {
            var jobs = new List<DownloadJob>(_jobs.Count);
            foreach (var job in _jobs.Values)
            {
                jobs.Add(job);
            }

            return jobs;
        }
    }
}
