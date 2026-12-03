using Idm.Domain.Downloads;

namespace Idm.Application.Downloads;

/// <summary>
/// Moves a finished temp file into its category folder and releases the download from its segment map.
/// A gap, or a covered end short of a known size, leaves the file, the segments, and the job state untouched.
/// This type does not scan the file and does not open a connection.
/// Completion is published once through <see cref="IDownloadEvents"/>.
/// </summary>
public sealed class DownloadFinalizer
{
    private readonly IDownloadRepository _repository;
    private readonly IDownloadEvents _events;

    /// <summary>
    /// Creates a finalizer that stores the completed job through <paramref name="repository"/>
    /// and publishes that completion through <paramref name="events"/>.
    /// </summary>
    public DownloadFinalizer(IDownloadRepository repository, IDownloadEvents events)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(events);
        _repository = repository;
        _events = events;
    }

    /// <summary>
    /// Moves <paramref name="job"/> from its temp path into the category folder when
    /// <paramref name="segments"/> cover the file with no gaps.
    /// </summary>
    /// <param name="virusScanningEnabled">
    /// When true, the published state is <see cref="DownloadState.Scanning"/>.
    /// Otherwise it is <see cref="DownloadState.Completed"/>. This method does not start a virus scanner.
    /// </param>
    /// <returns>
    /// The path the file was moved to, or null when the segments do not cover the file.
    /// A null return does not move the file, delete segment rows, or mark the job completed.
    /// </returns>
    /// <remarks>
    /// Ends are inclusive. Sorted segments must meet exactly: the first start is 0,
    /// each next start is the previous end plus one, and the last end is
    /// <see cref="DownloadJob.TotalBytes"/> minus one when that size is known
    /// (<see cref="DownloadJob.TotalBytes"/> greater than zero).
    /// An existing destination is kept. The moved file is named with <c>_2</c>, then <c>_3</c>,
    /// before the extension (<c>index_2.html</c>).
    /// After a successful move the segment rows are replaced with an empty list,
    /// <see cref="DownloadJob.QueueId"/> is cleared, and completion is published once.
    /// The published state is <see cref="DownloadState.Scanning"/> when
    /// <paramref name="virusScanningEnabled"/> is true, and <see cref="DownloadState.Completed"/> otherwise.
    /// </remarks>
    public string? Finalize(
        DownloadJob job,
        IReadOnlyList<Segment> segments,
        bool virusScanningEnabled = false)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(segments);

        if (!CoversEntireFile(segments, job.TotalBytes))
        {
            return null;
        }

        var destination = MoveToCategoryFolder(job.TempPath, job.FinalPath);

        job.QueueId = null;
        job.FinalPath = destination;
        _events.PublishCompleted(job, destination, virusScanningEnabled);
        _repository.Update(job, []);
        return destination;
    }

    /// <summary>
    /// Inclusive coverage from byte 0. <paramref name="totalBytes"/> of 0 means the size is not known,
    /// so only the gap check applies. A known size requires the last end to be <c>totalBytes - 1</c>.
    /// </summary>
    private static bool CoversEntireFile(IReadOnlyList<Segment> segments, long totalBytes)
    {
        if (segments.Count == 0)
        {
            return false;
        }

        var ordered = new Segment[segments.Count];
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            ArgumentNullException.ThrowIfNull(segment);
            ordered[index] = segment;
        }

        Array.Sort(ordered, static (left, right) => left.Start.CompareTo(right.Start));

        if (ordered[0].Start != 0)
        {
            return false;
        }

        for (var index = 1; index < ordered.Length; index++)
        {
            if (!Meets(ordered[index - 1], ordered[index]))
            {
                return false;
            }
        }

        if (totalBytes > 0 && ordered[^1].End != totalBytes - 1)
        {
            return false;
        }

        return true;
    }

    /// <summary>Next start equals previous end plus one. A one-byte hole fails this check.</summary>
    private static bool Meets(Segment previous, Segment current)
    {
        if (previous.End == long.MaxValue)
        {
            return false;
        }

        return current.Start == previous.End + 1;
    }

    /// <summary>
    /// Moves <paramref name="tempPath"/> into the folder of <paramref name="finalPath"/>.
    /// The destination file is not overwritten.
    /// </summary>
    private static string MoveToCategoryFolder(string tempPath, string finalPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tempPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(finalPath);

        var folder = Path.GetDirectoryName(finalPath);
        if (string.IsNullOrEmpty(folder))
        {
            throw new InvalidOperationException("The finished path has no category folder.");
        }

        Directory.CreateDirectory(folder);
        var destination = UniqueDestination(folder, finalPath);
        File.Move(tempPath, destination, overwrite: false);
        return destination;
    }

    /// <summary>
    /// Returns <paramref name="finalPath"/> when it is free. Otherwise <c>name_2.ext</c>, then <c>name_3.ext</c>.
    /// </summary>
    private static string UniqueDestination(string folder, string finalPath)
    {
        if (!File.Exists(finalPath))
        {
            return finalPath;
        }

        var name = Path.GetFileNameWithoutExtension(finalPath);
        var extension = Path.GetExtension(finalPath);
        for (var number = 2; ; number++)
        {
            var candidate = Path.Combine(folder, $"{name}_{number}{extension}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }
    }
}
