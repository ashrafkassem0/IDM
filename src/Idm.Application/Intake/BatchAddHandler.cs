using Idm.Application.Downloads;
using Idm.Domain.Categories;
using Idm.Domain.Downloads;
using Idm.Domain.Intake;

namespace Idm.Application.Intake;

/// <summary>
/// One address a batch did not store.
/// The keys are the same resource keys <see cref="AddDownloadHandler"/> returns for a rejected address.
/// </summary>
public sealed class BatchRejectedItem
{
    /// <summary>Stores <paramref name="address"/> and a copy of <paramref name="errorKeys"/>.</summary>
    public BatchRejectedItem(string address, IReadOnlyList<string> errorKeys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentNullException.ThrowIfNull(errorKeys);
        if (errorKeys.Count == 0)
        {
            throw new ArgumentException("A rejected address needs an error key.", nameof(errorKeys));
        }

        var copy = new string[errorKeys.Count];
        for (var index = 0; index < errorKeys.Count; index++)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(errorKeys[index]);
            copy[index] = errorKeys[index];
        }

        Address = address;
        ErrorKeys = copy;
    }

    /// <summary>The address that failed the URL check, with surrounding whitespace removed.</summary>
    public string Address { get; }

    /// <summary>Resource keys. Never empty.</summary>
    public IReadOnlyList<string> ErrorKeys { get; }
}

/// <summary>
/// Jobs stored for a batch, and the addresses the URL check rejected.
/// A rejection does not remove jobs that were already accepted.
/// </summary>
public sealed class BatchAddResult
{
    /// <summary>Stores the outcome of one batch add.</summary>
    public BatchAddResult(
        bool immediateStartRequested,
        IReadOnlyList<DownloadJob> jobs,
        IReadOnlyList<BatchRejectedItem> rejected)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(rejected);
        ImmediateStartRequested = immediateStartRequested;
        Jobs = CopyJobs(jobs);
        Rejected = CopyRejected(rejected);
    }

    /// <summary>
    /// True when the caller passed the single-add immediate-start setting as on.
    /// The batch still does not start a transfer.
    /// </summary>
    public bool ImmediateStartRequested { get; }

    /// <summary>Jobs stored as <see cref="DownloadState.Queued"/>.</summary>
    public IReadOnlyList<DownloadJob> Jobs { get; }

    /// <summary>Addresses that failed the URL check. They were not stored.</summary>
    public IReadOnlyList<BatchRejectedItem> Rejected { get; }

    private static List<DownloadJob> CopyJobs(IReadOnlyList<DownloadJob> jobs)
    {
        var copy = new List<DownloadJob>(jobs.Count);
        for (var index = 0; index < jobs.Count; index++)
        {
            ArgumentNullException.ThrowIfNull(jobs[index]);
            copy.Add(jobs[index]);
        }

        return copy;
    }

    private static BatchRejectedItem[] CopyRejected(IReadOnlyList<BatchRejectedItem> rejected)
    {
        var copy = new BatchRejectedItem[rejected.Count];
        for (var index = 0; index < rejected.Count; index++)
        {
            ArgumentNullException.ThrowIfNull(rejected[index]);
            copy[index] = rejected[index];
        }

        return copy;
    }
}

/// <summary>
/// Adds many addresses to one queue.
/// Each address is checked with <see cref="AddDownloadHandler"/>, which uses <see cref="IntentValidator"/>.
/// A rejected address is listed on the result and does not stop the remaining addresses.
/// Every stored job uses <see cref="IntentSource.Batch"/> and <see cref="DownloadState.Queued"/>.
/// This type does not open a window, a socket, or a file, and it does not start a transfer.
/// </summary>
public sealed class BatchAddHandler
{
    private readonly IDownloadRepository _repository;
    private readonly AddDownloadHandler _adds;

    /// <summary>Stores new jobs through <paramref name="repository"/>.</summary>
    public BatchAddHandler(IDownloadRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
        _adds = new AddDownloadHandler(repository);
    }

    /// <summary>
    /// Checks every address and stores the accepted ones in <paramref name="queueId"/>.
    /// <paramref name="startImmediately"/> is the single-add setting that would start a transfer.
    /// A batch ignores that setting and leaves each new job queued.
    /// Blank lines are skipped. A rejected address stays on <see cref="BatchAddResult.Rejected"/>.
    /// </summary>
    public BatchAddResult Add(
        IReadOnlyList<string> addresses,
        Guid? queueId,
        IReadOnlyList<Category> categories,
        bool startImmediately)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        var categoryList = CopyCategories(categories);
        RequireGeneral(categoryList);

        var jobs = new List<DownloadJob>();
        var rejected = new List<BatchRejectedItem>();
        var usedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var address in addresses)
        {
            ArgumentNullException.ThrowIfNull(address);
            if (string.IsNullOrWhiteSpace(address))
            {
                continue;
            }

            var intent = new DownloadIntent(address.Trim(), IntentSource.Batch);
            var decision = _adds.Evaluate(intent, silentMode: false);
            if (!decision.Succeeded || decision.Intent is null)
            {
                rejected.Add(new BatchRejectedItem(address.Trim(), decision.ErrorKeys));
                continue;
            }

            var created = _adds.Create(
                decision.Intent,
                TargetFor(decision.Intent.Url, queueId, categoryList, usedPaths));
            if (!created.Succeeded || created.Job is null)
            {
                rejected.Add(new BatchRejectedItem(decision.Intent.Url, created.ErrorKeys));
                continue;
            }

            KeepQueued(created.Job);
            jobs.Add(created.Job);
        }

        return new BatchAddResult(startImmediately, jobs, rejected);
    }

    /// <summary>
    /// A new row is <see cref="DownloadState.Created"/>. Queue it and write that state back.
    /// This does not call the coordinator, so the job cannot become <see cref="DownloadState.Downloading"/>.
    /// </summary>
    private void KeepQueued(DownloadJob job)
    {
        if (job.State != DownloadState.Created)
        {
            throw new InvalidOperationException("A new batch job must start as created.");
        }

        job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Queue);
        _repository.Update(job, []);
    }

    private static DownloadTarget TargetFor(
        string url,
        Guid? queueId,
        IReadOnlyList<Category> categories,
        HashSet<string> usedPaths)
    {
        var category = CategoryMatcher.Match(categories, url);
        var finalPath = UniquePath(category.Folder, FileNameOf(url), usedPaths);
        return new DownloadTarget(finalPath, category.Id, queueId);
    }

    private static void RequireGeneral(IReadOnlyList<Category> categories)
    {
        foreach (var category in categories)
        {
            if (category.Name.Equals("General", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        throw new ArgumentException("A batch needs a General category.", nameof(categories));
    }

    private static List<Category> CopyCategories(IReadOnlyList<Category> categories)
    {
        ArgumentNullException.ThrowIfNull(categories);
        var copy = new List<Category>(categories.Count);
        foreach (var category in categories)
        {
            ArgumentNullException.ThrowIfNull(category);
            copy.Add(category);
        }

        return copy;
    }

    private static string UniquePath(string folder, string fileName, HashSet<string> usedPaths)
    {
        var path = Path.Combine(folder, fileName);
        if (usedPaths.Add(path))
        {
            return path;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var index = 2; index < int.MaxValue; index++)
        {
            path = Path.Combine(folder, stem + "-" + index + extension);
            if (usedPaths.Add(path))
            {
                return path;
            }
        }

        throw new InvalidOperationException("A unique file name could not be chosen.");
    }

    private static string FileNameOf(string address)
    {
        var text = address.Trim();
        var end = text.Length;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] is '?' or '#')
            {
                end = index;
                break;
            }
        }

        var start = 0;
        for (var index = 0; index < end; index++)
        {
            if (text[index] is '/' or '\\')
            {
                start = index + 1;
            }
        }

        var name = start < end ? text[start..end] : "";
        return Sanitize(name);
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var characters = name.ToCharArray();
        var changed = false;
        for (var index = 0; index < characters.Length; index++)
        {
            if (Array.IndexOf(invalid, characters[index]) >= 0)
            {
                characters[index] = '_';
                changed = true;
            }
        }

        var sanitized = (changed ? new string(characters) : name).Trim();
        return sanitized.Length == 0 ? "download" : sanitized;
    }
}
