using Idm.App.Resources;
using Idm.Domain.Queues;

namespace Idm.App.ViewModels;

/// <summary>
/// Queue glyph derived from <see cref="DownloadQueue.Kind"/>, <see cref="DownloadQueue.Mode"/>, and <see cref="DownloadQueue.StartAt"/>.
/// Yellow is download mode, green is sync mode, three files is the main queue, two files is an additional queue,
/// and a clock means <see cref="DownloadQueue.StartAt"/> is set. This value is not stored.
/// </summary>
public readonly record struct QueueIcon(bool IsYellow, bool IsGreen, bool ThreeFiles, bool TwoFiles, bool HasClock)
{
    /// <summary>No queue, so every flag is off.</summary>
    public static QueueIcon None => default;

    /// <summary>
    /// Derives the glyph from <paramref name="queue"/>.
    /// </summary>
    public static QueueIcon From(DownloadQueue queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        return new QueueIcon(
            IsYellow: queue.Mode == QueueMode.Download,
            IsGreen: queue.Mode == QueueMode.Sync,
            ThreeFiles: queue.Kind == QueueKind.Main,
            TwoFiles: queue.Kind == QueueKind.Additional,
            HasClock: queue.StartAt is not null);
    }

    /// <summary>Text form of the flags, in color, file count, then clock order.</summary>
    public string Description
    {
        get
        {
            var parts = new List<string>(4);
            if (IsYellow)
            {
                parts.Add(UiText.Get("QueueIcon.Yellow"));
            }

            if (IsGreen)
            {
                parts.Add(UiText.Get("QueueIcon.Green"));
            }

            if (ThreeFiles)
            {
                parts.Add(UiText.Get("QueueIcon.ThreeFiles"));
            }

            if (TwoFiles)
            {
                parts.Add(UiText.Get("QueueIcon.TwoFiles"));
            }

            if (HasClock)
            {
                parts.Add(UiText.Get("QueueIcon.Clock"));
            }

            return string.Join(UiText.Get("QueueIcon.Separator"), parts);
        }
    }
}
