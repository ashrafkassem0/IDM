using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Idm.Domain.Intake;

namespace Idm.Application.Intake;

/// <summary>
/// Resource keys for a rejected download address.
/// The interface looks these up and does not show the validator's sentence.
/// </summary>
public static class AddDownloadErrors
{
    /// <summary>The address is not absolute.</summary>
    public const string NotAbsolute = "Address.NotAbsolute";

    /// <summary>The address has an empty host.</summary>
    public const string EmptyHost = "Address.EmptyHost";

    /// <summary>The address is not a valid absolute URL.</summary>
    public const string Invalid = "Address.Invalid";

    /// <summary>The scheme is outside http, https, ftp, and mms.</summary>
    public const string SchemeNotAllowed = "Address.SchemeNotAllowed";

    /// <summary>A rejection that does not match a more specific key.</summary>
    public const string Rejected = "Address.Rejected";
}

/// <summary>
/// Where a new download should be stored. This value does not create a file.
/// </summary>
public sealed class DownloadTarget
{
    /// <summary>
    /// Stores the finished path and the category that owns it.
    /// </summary>
    public DownloadTarget(string finalPath, Guid? categoryId, Guid? queueId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(finalPath);
        FinalPath = finalPath;
        CategoryId = categoryId;
        QueueId = queueId;
    }

    /// <summary>Path of the finished file.</summary>
    public string FinalPath { get; }

    /// <summary>Category for the job, when one was chosen.</summary>
    public Guid? CategoryId { get; }

    /// <summary>Queue for the job, when one was chosen.</summary>
    public Guid? QueueId { get; }
}

/// <summary>
/// What the Add URL button should do after the address is checked.
/// A rejected address has no intent and does not describe a dialog.
/// </summary>
public sealed class AddDownloadDecision
{
    private AddDownloadDecision(
        DownloadIntent? intent,
        DownloadDialogVisibility? dialogs,
        IReadOnlyList<string> errorKeys)
    {
        Intent = intent;
        Dialogs = dialogs;
        ErrorKeys = errorKeys;
    }

    /// <summary>True when the address passed <see cref="IntentValidator"/>.</summary>
    public bool Succeeded => Intent is not null;

    /// <summary>The intent with its address trimmed, when <see cref="Succeeded"/> is true.</summary>
    public DownloadIntent? Intent { get; }

    /// <summary>
    /// File-info, progress, and completion dialogs for the silent-mode setting.
    /// Null when the address was rejected.
    /// </summary>
    public DownloadDialogVisibility? Dialogs { get; }

    /// <summary>Resource keys. Empty when <see cref="Succeeded"/> is true.</summary>
    public IReadOnlyList<string> ErrorKeys { get; }

    /// <summary>A valid address and the dialogs the caller may open.</summary>
    public static AddDownloadDecision Accepted(DownloadIntent intent, DownloadDialogVisibility dialogs)
    {
        ArgumentNullException.ThrowIfNull(intent);
        ArgumentNullException.ThrowIfNull(dialogs);
        return new AddDownloadDecision(intent, dialogs, []);
    }

    /// <summary>A rejected address. At least one resource key is required.</summary>
    public static AddDownloadDecision Rejected(IReadOnlyList<string> errorKeys)
    {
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

        return new AddDownloadDecision(null, null, copy);
    }
}

/// <summary>
/// A job created from an intent, or the resource keys that rejected the address.
/// </summary>
public sealed class AddDownloadResult
{
    private AddDownloadResult(DownloadJob? job, IReadOnlyList<string> errorKeys)
    {
        Job = job;
        ErrorKeys = errorKeys;
    }

    /// <summary>True when one job was stored.</summary>
    public bool Succeeded => Job is not null;

    /// <summary>The stored job, when <see cref="Succeeded"/> is true.</summary>
    public DownloadJob? Job { get; }

    /// <summary>Resource keys. Empty when <see cref="Succeeded"/> is true.</summary>
    public IReadOnlyList<string> ErrorKeys { get; }

    /// <summary>One stored job.</summary>
    public static AddDownloadResult Created(DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return new AddDownloadResult(job, []);
    }

    /// <summary>Nothing was stored.</summary>
    public static AddDownloadResult Rejected(IReadOnlyList<string> errorKeys)
    {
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

        return new AddDownloadResult(null, copy);
    }
}

/// <summary>
/// The only entry that creates a <see cref="DownloadJob"/> from a <see cref="DownloadIntent"/>.
/// The address is checked with <see cref="IntentValidator"/> before a row is inserted.
/// A rejected address returns resource keys and does not call <see cref="IDownloadRepository.Add"/>.
/// This type does not open a window, a socket, or a file, and it does not talk to SQLite itself.
/// </summary>
public sealed class AddDownloadHandler
{
    private const string NotAbsoluteError = "The address is not absolute.";

    private const string EmptyHostError = "The address host is empty.";

    private const string InvalidAddressError = "The address is not a valid absolute URL.";

    private const string SchemePrefix = "Scheme '";

    private const string SchemeSuffix = "' is not an accepted download scheme.";

    private readonly IDownloadRepository _repository;

    /// <summary>
    /// Stores new jobs through <paramref name="repository"/>.
    /// </summary>
    public AddDownloadHandler(IDownloadRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    /// <summary>
    /// Checks <paramref name="intent"/> and chooses the file-info dialog or silent mode.
    /// Nothing is inserted. The caller opens the dialog or calls <see cref="Create"/>.
    /// </summary>
    public AddDownloadDecision Evaluate(DownloadIntent intent, bool silentMode)
    {
        ArgumentNullException.ThrowIfNull(intent);
        var validation = IntentValidator.Validate(intent);
        if (!validation.Succeeded || validation.Intent is null)
        {
            return AddDownloadDecision.Rejected(Map(validation.Errors));
        }

        return AddDownloadDecision.Accepted(validation.Intent, SilentModePolicy.Decide(silentMode));
    }

    /// <summary>
    /// Creates one job from <paramref name="intent"/> and stores it.
    /// A rejected address returns error keys and leaves the repository unchanged.
    /// </summary>
    public AddDownloadResult Create(DownloadIntent intent, DownloadTarget target)
    {
        ArgumentNullException.ThrowIfNull(intent);
        ArgumentNullException.ThrowIfNull(target);
        var validation = IntentValidator.Validate(intent);
        if (!validation.Succeeded || validation.Intent is null)
        {
            return AddDownloadResult.Rejected(Map(validation.Errors));
        }

        var accepted = validation.Intent;
        var job = new DownloadJob(
            Guid.NewGuid(),
            accepted.Url,
            tempPath: target.FinalPath + ".part",
            finalPath: target.FinalPath,
            protocol: ProtocolOf(accepted.Url),
            queueId: target.QueueId,
            categoryId: target.CategoryId);
        _repository.Add(job, []);
        return AddDownloadResult.Created(job);
    }

    private static string[] Map(IReadOnlyList<string> errors)
    {
        if (errors.Count == 0)
        {
            return [AddDownloadErrors.Rejected];
        }

        var keys = new string[errors.Count];
        for (var index = 0; index < errors.Count; index++)
        {
            keys[index] = KeyOf(errors[index]);
        }

        return keys;
    }

    private static string KeyOf(string error)
    {
        if (error == NotAbsoluteError)
        {
            return AddDownloadErrors.NotAbsolute;
        }

        if (error == EmptyHostError)
        {
            return AddDownloadErrors.EmptyHost;
        }

        if (error == InvalidAddressError)
        {
            return AddDownloadErrors.Invalid;
        }

        if (error.StartsWith(SchemePrefix, StringComparison.Ordinal)
            && error.EndsWith(SchemeSuffix, StringComparison.Ordinal)
            && error.Length > SchemePrefix.Length + SchemeSuffix.Length)
        {
            return AddDownloadErrors.SchemeNotAllowed;
        }

        return AddDownloadErrors.Rejected;
    }

    private static DownloadProtocol ProtocolOf(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
        {
            return DownloadProtocol.Http;
        }

        if (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            return DownloadProtocol.Https;
        }

        if (uri.Scheme.Equals("ftp", StringComparison.OrdinalIgnoreCase))
        {
            return DownloadProtocol.Ftp;
        }

        if (uri.Scheme.Equals("mms", StringComparison.OrdinalIgnoreCase))
        {
            return DownloadProtocol.Mms;
        }

        return DownloadProtocol.Http;
    }
}
