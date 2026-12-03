using System.Reflection;
using Idm.Domain.Queues;
using Xunit;

namespace Idm.Domain.Tests.Queues;

public class DownloadQueueTests
{
    [Fact]
    public void CreatingAMainQueueWithSyncThrows()
    {
        var id = Guid.NewGuid();

        var fromFactory = Assert.Throws<ArgumentException>(() =>
            DownloadQueue.Main(id, "Main", parallelFiles: 1, mode: QueueMode.Sync));
        var fromConstructor = Assert.Throws<ArgumentException>(() =>
            new DownloadQueue(id, "Main", QueueKind.Main, QueueMode.Sync, parallelFiles: 1));

        Assert.Equal("mode", fromFactory.ParamName);
        Assert.Equal("mode", fromConstructor.ParamName);
    }

    [Fact]
    public void CreatingAMainQueueYieldsDownloadMode()
    {
        var id = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var start = new DateTimeOffset(2026, 12, 3, 8, 0, 0, TimeSpan.Zero);
        var stop = new DateTimeOffset(2026, 12, 3, 18, 0, 0, TimeSpan.Zero);

        var queue = DownloadQueue.Main(
            id,
            "Main",
            parallelFiles: 3,
            startAt: start,
            stopAt: stop,
            onComplete: QueueCompletion.Shutdown);

        Assert.Equal(id, queue.Id);
        Assert.Equal("Main", queue.Name);
        Assert.Equal(QueueKind.Main, queue.Kind);
        Assert.Equal(QueueMode.Download, queue.Mode);
        Assert.Equal(3, queue.ParallelFiles);
        Assert.Equal(start, queue.StartAt);
        Assert.Equal(stop, queue.StopAt);
        Assert.Null(queue.EveryMinutes);
        Assert.Null(queue.MaxAttempts);
        Assert.Equal(QueueCompletion.Shutdown, queue.OnComplete);
        Assert.False(queue.ForceTerminate);

        var viaConstructor = new DownloadQueue(id, "Main", QueueKind.Main, QueueMode.Download, parallelFiles: 3);
        Assert.Equal(QueueMode.Download, viaConstructor.Mode);
        Assert.Equal(QueueKind.Main, viaConstructor.Kind);
    }

    [Fact]
    public void CreatingAnAdditionalQueueAcceptsDownloadOrSync()
    {
        var download = DownloadQueue.Additional(
            Guid.NewGuid(),
            "Extra",
            QueueMode.Download,
            parallelFiles: 2,
            maxAttempts: 5,
            onComplete: QueueCompletion.RunFile);

        var sync = DownloadQueue.Additional(
            Guid.NewGuid(),
            "Mirror",
            QueueMode.Sync,
            parallelFiles: 1,
            everyMinutes: 30,
            onComplete: QueueCompletion.DisconnectModem,
            forceTerminate: true);

        Assert.Equal(QueueKind.Additional, download.Kind);
        Assert.Equal(QueueMode.Download, download.Mode);
        Assert.Equal(5, download.MaxAttempts);
        Assert.Equal(QueueCompletion.RunFile, download.OnComplete);
        Assert.False(download.ForceTerminate);

        Assert.Equal(QueueKind.Additional, sync.Kind);
        Assert.Equal(QueueMode.Sync, sync.Mode);
        Assert.Equal(30, sync.EveryMinutes);
        Assert.Null(sync.MaxAttempts);
        Assert.Equal(QueueCompletion.DisconnectModem, sync.OnComplete);
        Assert.True(sync.ForceTerminate);
    }

    [Fact]
    public void QueueModeCannotBeReplacedAfterConstruction()
    {
        var mode = typeof(DownloadQueue).GetProperty(nameof(DownloadQueue.Mode));
        var kind = typeof(DownloadQueue).GetProperty(nameof(DownloadQueue.Kind));

        Assert.NotNull(mode);
        Assert.NotNull(kind);
        Assert.Null(mode.SetMethod);
        Assert.Null(kind.SetMethod);

        var switches = typeof(DownloadQueue)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(method => method.GetParameters().Any(parameter => parameter.ParameterType == typeof(QueueMode)))
            .Select(method => method.Name)
            .ToArray();

        Assert.Empty(switches);
    }
}
