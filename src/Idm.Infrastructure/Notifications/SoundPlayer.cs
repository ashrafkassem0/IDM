using System.Runtime.InteropServices;
using Idm.Application.Downloads;
using Idm.Application.Settings;
using Idm.Domain.Downloads;

namespace Idm.Infrastructure.Notifications;

/// <summary>
/// Records a sound-playback warning. The test supplies a fake.
/// The message must not include a download address or a finished file path.
/// </summary>
public interface ISoundLogger
{
    /// <summary>Records <paramref name="message"/>.</summary>
    void LogWarning(string message);
}

/// <summary>
/// Plays one wav file. Tests supply a fake.
/// Silent mode does not stop playback.
/// </summary>
public interface ISoundPlayer
{
    /// <summary>
    /// Plays <paramref name="wavPath"/> once.
    /// An empty path returns without playing.
    /// A missing file, or a playback that Windows rejects, logs a warning and does not throw.
    /// </summary>
    /// <param name="wavPath">Wav file chosen by the user.</param>
    /// <param name="silent">
    /// Silent mode from settings. Playback ignores it. Silent mode hides windows only.
    /// </param>
    void Play(string wavPath, bool silent);
}

/// <summary>
/// Plays a wav through the Windows <c>PlaySound</c> API (<c>winmm</c>).
/// This type does not change a download and does not open a connection.
/// </summary>
public sealed partial class WindowsSoundPlayer : ISoundPlayer
{
    private readonly ISoundLogger _logger;

    /// <summary>Creates a player that logs missing files and rejected playback through <paramref name="logger"/>.</summary>
    public WindowsSoundPlayer(ISoundLogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <inheritdoc />
    public void Play(string wavPath, bool silent)
    {
        ArgumentNullException.ThrowIfNull(wavPath);
        _ = silent;

        if (string.IsNullOrWhiteSpace(wavPath))
        {
            return;
        }

        try
        {
            if (!File.Exists(wavPath))
            {
                _logger.LogWarning($"The sound file was not found: {wavPath}");
                return;
            }

            var outcome = Winmm.PlayOnce(wavPath);
            if (!outcome.Played)
            {
                _logger.LogWarning($"Windows did not play the sound file: {wavPath} (error {outcome.Error}).");
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning($"The sound file could not be played ({exception.GetType().Name}).");
        }
    }

    /// <summary>
    /// <c>PlaySoundW</c>. <c>SND_FILENAME | SND_ASYNC | SND_NODEFAULT</c> plays a file once
    /// and does not substitute the default beep when the file cannot be played.
    /// </summary>
    private static partial class Winmm
    {
        private const uint SndAsync = 0x0001;
        private const uint SndNoDefault = 0x0002;
        private const uint SndFileName = 0x00020000;

        public static PlayOutcome PlayOnce(string path)
        {
            var played = PlaySound(path, IntPtr.Zero, SndFileName | SndAsync | SndNoDefault);
            if (played != 0)
            {
                return new PlayOutcome(played: true, error: 0);
            }

            return new PlayOutcome(played: false, error: Marshal.GetLastPInvokeError());
        }

        [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static partial int PlaySound(string sound, IntPtr module, uint flags);

        public readonly struct PlayOutcome
        {
            public PlayOutcome(bool played, int error)
            {
                Played = played;
                Error = error;
            }

            public bool Played { get; }

            public int Error { get; }
        }
    }
}

/// <summary>
/// Plays the configured completion wav when <see cref="IDownloadEvents"/> publishes completion,
/// and the configured failure wav when <see cref="NotifyFailed"/> is called.
/// This type does not publish completion, does not open a connection, and does not change job state.
/// An empty path plays nothing. Silent mode is forwarded to the player and does not stop playback.
/// </summary>
public sealed class DownloadSoundNotifications
{
    private readonly ISoundPlayer _player;
    private readonly ISettingsStore _settings;
    private readonly ISoundLogger _logger;

    /// <summary>
    /// Subscribes to completion on <paramref name="events"/>.
    /// One published completion invokes <paramref name="player"/> at most once.
    /// </summary>
    public DownloadSoundNotifications(
        IDownloadEvents events,
        ISoundPlayer player,
        ISettingsStore settings,
        ISoundLogger logger)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(logger);
        _player = player;
        _settings = settings;
        _logger = logger;
        events.DownloadCompleted += OnCompleted;
    }

    /// <summary>
    /// Plays the failure wav once when a path is stored.
    /// <paramref name="job"/> is not modified.
    /// </summary>
    public void NotifyFailed(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        PlayStored(job.Id, failure: true);
    }

    private void OnCompleted(object? sender, DownloadCompletedEventArgs args)
    {
        _ = sender;
        PlayStored(args.JobId, failure: false);
    }

    /// <summary>
    /// Loads the wav for this event and plays it when the path is set.
    /// Exceptions are logged. The job state is not written.
    /// </summary>
    private void PlayStored(Guid jobId, bool failure)
    {
        try
        {
            var settings = _settings.Load();
            var path = failure ? settings.FailureSoundPath : settings.CompletionSoundPath;
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            _player.Play(path, settings.SilentMode);
        }
        catch (Exception exception)
        {
            var kind = failure ? "failure" : "completion";
            _logger.LogWarning($"The {kind} sound was not played for job {jobId:D} ({exception.GetType().Name}).");
        }
    }
}
