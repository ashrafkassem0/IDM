using Idm.Application.Downloads;
using Idm.Application.Settings;
using Idm.Domain.Downloads;
using Idm.Domain.Settings;
using Idm.Infrastructure.Notifications;
using Xunit;

namespace Idm.Infrastructure.Tests.Notifications;

public sealed class SoundPlayerTests
{
    [Fact]
    public void CompletionWithSoundEnabledCallsThePlayerOnceWhenSilent()
    {
        const string sound = @"C:\Sounds\idm-complete.wav";
        var player = new RecordingPlayer();
        var events = new DownloadEvents(new RecordingDownloadEventLogger());
        _ = new DownloadSoundNotifications(
            events,
            player,
            new FixedSettingsStore(Settings(silentMode: true, completionSoundPath: sound)),
            new RecordingSoundLogger());

        var job = SampleJob(DownloadState.Assembling);
        events.PublishCompleted(job, job.FinalPath);
        events.PublishCompleted(job, job.FinalPath, virusScanningEnabled: true);

        var call = Assert.Single(player.Calls);
        Assert.Equal(sound, call.Path);
        Assert.True(call.Silent);
        Assert.Equal(DownloadState.Completed, job.State);
    }

    [Fact]
    public void MissingSoundFileLeavesACompletedJobUnchanged()
    {
        var soundLog = new RecordingSoundLogger();
        var eventLog = new RecordingDownloadEventLogger();
        var missing = MissingWav();
        var player = new WindowsSoundPlayer(soundLog);
        var events = new DownloadEvents(eventLog);
        var job = SampleJob(DownloadState.Completed);
        _ = new DownloadSoundNotifications(
            events,
            player,
            new FixedSettingsStore(Settings(silentMode: true, completionSoundPath: missing)),
            soundLog);

        player.Play(missing, silent: true);
        events.PublishCompleted(job, job.FinalPath);

        Assert.False(File.Exists(missing));
        Assert.Equal(DownloadState.Completed, job.State);
        Assert.Empty(eventLog.Messages);
        Assert.Equal(2, soundLog.Warnings.Count);
        foreach (var warning in soundLog.Warnings)
        {
            Assert.Contains("not found", warning, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(missing, warning, StringComparison.Ordinal);
            Assert.DoesNotContain("idm-final-path-secret", warning, StringComparison.Ordinal);
            Assert.DoesNotContain(job.Url, warning, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FailureWithSoundEnabledCallsThePlayerOnceWhenSilent()
    {
        const string sound = @"C:\Sounds\idm-failed.wav";
        var player = new RecordingPlayer();
        var events = new DownloadEvents(new RecordingDownloadEventLogger());
        var sounds = new DownloadSoundNotifications(
            events,
            player,
            new FixedSettingsStore(Settings(silentMode: true, failureSoundPath: sound)),
            new RecordingSoundLogger());
        var job = SampleJob(DownloadState.Failed);

        sounds.NotifyFailed(job);

        var call = Assert.Single(player.Calls);
        Assert.Equal(sound, call.Path);
        Assert.True(call.Silent);
        Assert.Equal(DownloadState.Failed, job.State);
    }

    [Fact]
    public void EmptySoundPathsDoNotPlay()
    {
        var player = new RecordingPlayer();
        var events = new DownloadEvents(new RecordingDownloadEventLogger());
        var store = new FixedSettingsStore(Settings(silentMode: true, completionSoundPath: "   ", failureSoundPath: "\t"));
        var sounds = new DownloadSoundNotifications(
            events,
            player,
            store,
            new RecordingSoundLogger());
        var job = SampleJob(DownloadState.Assembling);

        events.PublishCompleted(job, job.FinalPath);
        sounds.NotifyFailed(job);

        Assert.Empty(player.Calls);
        Assert.Equal(DownloadState.Completed, job.State);
        Assert.Equal(string.Empty, store.Load().CompletionSoundPath);
        Assert.Equal(string.Empty, store.Load().FailureSoundPath);
    }

    private static AppSettings Settings(
        bool silentMode,
        string? completionSoundPath = null,
        string? failureSoundPath = null)
    {
        return new AppSettings(
            [],
            [],
            [],
            quota: null,
            AppTheme.Light,
            silentMode,
            completionSoundPath: completionSoundPath,
            failureSoundPath: failureSoundPath);
    }

    private static DownloadJob SampleJob(DownloadState state)
    {
        var id = Guid.NewGuid();
        return new DownloadJob(
            id,
            "https://example.com/file.bin",
            Path.Combine(Path.GetTempPath(), "idm-sound-temp", id.ToString("N"), "part.bin"),
            Path.Combine(Path.GetTempPath(), "idm-final-path-secret", id.ToString("N"), "file.bin"),
            DownloadProtocol.Https,
            state);
    }

    private static string MissingWav()
        => Path.Combine(Path.GetTempPath(), "idm-no-such-sound-" + Guid.NewGuid().ToString("N"), "missing.wav");

    private sealed class FixedSettingsStore : ISettingsStore
    {
        public FixedSettingsStore(AppSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            Settings = settings;
        }

        public AppSettings Settings { get; private set; }

        public AppSettings Load() => Settings;

        public void Save(AppSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            Settings = settings;
        }
    }

    private sealed class RecordingPlayer : ISoundPlayer
    {
        public List<(string Path, bool Silent)> Calls { get; } = [];

        public void Play(string wavPath, bool silent)
        {
            ArgumentNullException.ThrowIfNull(wavPath);
            Calls.Add((wavPath, silent));
        }
    }

    private sealed class RecordingSoundLogger : ISoundLogger
    {
        public List<string> Warnings { get; } = [];

        public void LogWarning(string message)
        {
            ArgumentNullException.ThrowIfNull(message);
            Warnings.Add(message);
        }
    }

    private sealed class RecordingDownloadEventLogger : IDownloadEventLogger
    {
        public List<string> Messages { get; } = [];

        public void LogError(string message, Exception error)
        {
            ArgumentNullException.ThrowIfNull(message);
            ArgumentNullException.ThrowIfNull(error);
            Messages.Add(message);
        }
    }
}
