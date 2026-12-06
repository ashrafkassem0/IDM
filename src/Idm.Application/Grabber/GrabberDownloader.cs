using Idm.Application.Intake;
using Idm.Domain.Categories;
using Idm.Domain.Grabber;

namespace Idm.Application.Grabber;

/// <summary>
/// Starts one grabbed file.
/// A test supplies a starter that fails without contacting the network.
/// The grabber calls this from <see cref="GrabberDownloader"/> and does not open a socket itself.
/// </summary>
public interface IGrabberFileStarter
{
    /// <summary>
    /// Tries to start <paramref name="file"/>.
    /// True means the start was accepted. False is one failed attempt.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="file"/> is null.</exception>
    bool TryStart(GrabberDownloadFile file);
}

/// <summary>
/// One file the project worker may start.
/// <see cref="Attempts"/> belongs to the grabber project. It is not <c>DownloadJob.Attempts</c>.
/// This value does not open a socket or write a file.
/// </summary>
public sealed class GrabberDownloadFile
{
    /// <summary>
    /// Stores a file that belongs to <paramref name="projectId"/>.
    /// <paramref name="url"/> is trimmed. The address is not contacted.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="url"/> is missing.</exception>
    public GrabberDownloadFile(Guid projectId, string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ProjectId = projectId;
        Url = url.Trim();
    }

    /// <summary>Project that owns this file.</summary>
    public Guid ProjectId { get; }

    /// <summary>Address to start, with surrounding whitespace removed.</summary>
    public string Url { get; }

    /// <summary>How many times this project has tried to start the file. Two is the stop.</summary>
    public int Attempts { get; private set; }

    /// <summary>True after two starts failed. The project keeps the file and does not try a third time.</summary>
    public bool Failed { get; private set; }

    /// <summary>True when a start was accepted. A started file is not tried again.</summary>
    public bool Started { get; private set; }

    /// <summary>Counts one start attempt on this project file.</summary>
    internal void CountAttempt()
    {
        Attempts++;
    }

    /// <summary>Records that the project has stopped trying to start this file.</summary>
    internal void MarkFailed()
    {
        Failed = true;
    }

    /// <summary>Records that the project accepted a start for this file.</summary>
    internal void MarkStarted()
    {
        Started = true;
    }
}

/// <summary>
/// Project worker that starts grabbed files.
/// Each file is started at most twice. After two failures the file is marked failed inside the project
/// and the next file is started.
/// <see cref="AddSelectionToMainList"/> sends the selection to <see cref="BatchAddHandler"/>
/// so those items become queued jobs on the main list and follow that queue's thirty-second retry.
/// This type does not call that retry, does not wait, and does not start the queue.
/// It also does not move a finished file. <see cref="Idm.Application.Downloads.DownloadFinalizer"/> already moves a temp file
/// into the category folder of the job's final path, keeping an existing name with a <c>_2</c> then <c>_3</c> suffix.
/// Jobs added here already carry that category path.
/// </summary>
public sealed class GrabberDownloader
{
    /// <summary>Start attempts allowed for one file inside the project.</summary>
    public const int MaxStartAttempts = 2;

    private readonly IGrabberFileStarter _starter;
    private readonly BatchAddHandler _batchAdds;

    /// <summary>
    /// Stores the starter used by the project loop and the batch handler used only by
    /// <see cref="AddSelectionToMainList"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="starter"/> or <paramref name="batchAdds"/> is null.</exception>
    public GrabberDownloader(IGrabberFileStarter starter, BatchAddHandler batchAdds)
    {
        ArgumentNullException.ThrowIfNull(starter);
        ArgumentNullException.ThrowIfNull(batchAdds);
        _starter = starter;
        _batchAdds = batchAdds;
    }

    /// <summary>
    /// Tries to start each file in <paramref name="files"/> at most <see cref="MaxStartAttempts"/> times.
    /// A failed start counts once. After the second failure the file is marked <see cref="GrabberDownloadFile.Failed"/>
    /// and the loop continues with the next file.
    /// A file already started or already failed is left unchanged.
    /// This method does not call <see cref="BatchAddHandler"/> and does not apply the main queue's retry.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="project"/>, <paramref name="files"/>, or a file is null.</exception>
    /// <exception cref="ArgumentException">A file belongs to a different project.</exception>
    public void Start(GrabberProject project, IReadOnlyList<GrabberDownloadFile> files)
    {
        ArgumentNullException.ThrowIfNull(project);
        var pending = CopyProjectFiles(project, files);
        for (var index = 0; index < pending.Length; index++)
        {
            StartOne(pending[index]);
        }
    }

    /// <summary>
    /// Sends <paramref name="selection"/> to <see cref="BatchAddHandler"/> for the main list.
    /// Accepted addresses become queued <c>DownloadJob</c> rows and inherit the main queue's retry.
    /// Grabber attempt counts are not changed, and the starter is not called.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="project"/>, <paramref name="selection"/>, <paramref name="categories"/>, or a file is null.
    /// </exception>
    /// <exception cref="ArgumentException">A file belongs to a different project, or the batch has no General category.</exception>
    public BatchAddResult AddSelectionToMainList(
        GrabberProject project,
        IReadOnlyList<GrabberDownloadFile> selection,
        Guid? queueId,
        IReadOnlyList<Category> categories,
        bool startImmediately)
    {
        ArgumentNullException.ThrowIfNull(project);
        var files = CopyProjectFiles(project, selection);
        var addresses = new string[files.Length];
        for (var index = 0; index < files.Length; index++)
        {
            addresses[index] = files[index].Url;
        }

        return _batchAdds.Add(addresses, queueId, categories, startImmediately);
    }

    /// <summary>
    /// Starts one file until it is accepted or two attempts have failed.
    /// Does not read the batch handler.
    /// </summary>
    private void StartOne(GrabberDownloadFile file)
    {
        if (file.Started || file.Failed)
        {
            return;
        }

        while (file.Attempts < MaxStartAttempts)
        {
            file.CountAttempt();
            if (TryStart(file))
            {
                file.MarkStarted();
                return;
            }
        }

        file.MarkFailed();
    }

    /// <summary>
    /// One failed start, including a thrown starter, is a false result so the project can try the other files.
    /// Argument errors are not treated as a failed download.
    /// </summary>
    private bool TryStart(GrabberDownloadFile file)
    {
        try
        {
            return _starter.TryStart(file);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not ArgumentException)
        {
            return false;
        }
    }

    private static GrabberDownloadFile[] CopyProjectFiles(
        GrabberProject project,
        IReadOnlyList<GrabberDownloadFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var copy = new GrabberDownloadFile[files.Count];
        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index];
            ArgumentNullException.ThrowIfNull(file);
            if (file.ProjectId != project.Id)
            {
                throw new ArgumentException("The file is not in this project.", nameof(files));
            }

            copy[index] = file;
        }

        return copy;
    }
}
