using Idm.Domain;

namespace Idm.Domain.Grabber;

/// <summary>Where grabbed files are placed.</summary>
public enum GrabberSaveMode
{
    /// <summary>Each file goes to the folder of its category.</summary>
    ByCategory,

    /// <summary>Every file goes to one category folder.</summary>
    SingleCategoryFolder,

    /// <summary>Rebuild the site's relative folders.</summary>
    RelativeTree,
}

/// <summary>
/// Whether a saved project may be started. The scheduler leaves a project alone while its wizard is open or a pass is running.
/// </summary>
public enum GrabberRunState
{
    /// <summary>The project is closed.</summary>
    Closed,

    /// <summary>A wizard step is open. The scheduler does not start a project in this state.</summary>
    WizardOpen,

    /// <summary>
    /// A pass is in progress.
    /// This is the running state: the scheduler does not start a project while it is exploring.
    /// </summary>
    Exploring,

    /// <summary>The project is open on its main action and stopped.</summary>
    OpenAndStopped,
}

/// <summary>
/// Sign-in name for a grabber project, plus an optional vault identifier.
/// The password itself is never a member of this type.
/// </summary>
public sealed record GrabberLogin
{
    /// <summary>
    /// Stores a user name and, when the password lives in the vault, the identifier of that secret.
    /// </summary>
    public GrabberLogin(string userName, string? secretRefId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        if (secretRefId is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(secretRefId);
        }

        UserName = userName;
        SecretRefId = secretRefId;
    }

    /// <summary>Account name sent when the site asks who is signing in.</summary>
    public string UserName { get; }

    /// <summary>Vault identifier for the password. The password text is not stored here.</summary>
    public string? SecretRefId { get; }
}

/// <summary>
/// A site-grabber project: the four wizard steps as data, plus identity and <see cref="RunState"/>.
/// This type does not fetch pages.
/// </summary>
public sealed record GrabberProject
{
    /// <summary>
    /// Stores a project. <paramref name="name"/> is the project's unique name among saved projects.
    /// </summary>
    public GrabberProject(
        Guid id,
        string name,
        string description,
        string startPage,
        IReadOnlyList<string> exitPages,
        GrabberSaveMode saveMode,
        bool convertLinks,
        bool overwriteExisting,
        IReadOnlyList<string> pageFilters,
        IReadOnlyList<string> fileFilters,
        int currentSiteDepth,
        int otherSitesDepth,
        GrabberLogin? login = null,
        string? template = null,
        DateTimeOffset? startAt = null,
        DateTimeOffset? stopAt = null,
        GrabberRunState runState = GrabberRunState.Closed,
        long? minimumFileBytes = null,
        long? maximumFileBytes = null,
        bool exploreJavaScript = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(description);
        ArgumentException.ThrowIfNullOrWhiteSpace(startPage);
        if (template is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(template);
        }

        if (!Enum.IsDefined(saveMode))
        {
            throw new ArgumentOutOfRangeException(nameof(saveMode), saveMode, "Save mode is not defined.");
        }

        if (!Enum.IsDefined(runState))
        {
            throw new ArgumentOutOfRangeException(nameof(runState), runState, "Run state is not defined.");
        }

        if (currentSiteDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(currentSiteDepth), currentSiteDepth, "Depth cannot be negative.");
        }

        if (otherSitesDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(otherSitesDepth), otherSitesDepth, "Depth cannot be negative.");
        }

        if (minimumFileBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumFileBytes), minimumFileBytes, "Minimum file size cannot be negative.");
        }

        if (maximumFileBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumFileBytes), maximumFileBytes, "Maximum file size cannot be negative.");
        }

        if (minimumFileBytes > maximumFileBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumFileBytes), minimumFileBytes, "Minimum file size cannot exceed the maximum.");
        }

        Id = id;
        Name = name;
        Description = description;
        StartPage = startPage;
        Login = login;
        ExitPages = ListCopies.Strings(exitPages, nameof(exitPages));
        Template = template;
        SaveMode = saveMode;
        ConvertLinks = convertLinks;
        OverwriteExisting = overwriteExisting;
        PageFilters = ListCopies.Strings(pageFilters, nameof(pageFilters));
        FileFilters = ListCopies.Strings(fileFilters, nameof(fileFilters));
        MinimumFileBytes = minimumFileBytes;
        MaximumFileBytes = maximumFileBytes;
        CurrentSiteDepth = currentSiteDepth;
        OtherSitesDepth = otherSitesDepth;
        ExploreJavaScript = exploreJavaScript;
        StartAt = startAt;
        StopAt = stopAt;
        RunState = runState;
    }

    /// <summary>Identity of this project.</summary>
    public Guid Id { get; }

    /// <summary>Unique project name.</summary>
    public string Name { get; }

    /// <summary>Notes stored with the project.</summary>
    public string Description { get; }

    /// <summary>Step 1. First page, stored as text and not contacted.</summary>
    public string StartPage { get; }

    /// <summary>Step 1. Optional sign-in. Absent when the site does not ask for one.</summary>
    public GrabberLogin? Login { get; }

    /// <summary>Step 1. Pages that must not be visited.</summary>
    public IReadOnlyList<string> ExitPages { get; }

    /// <summary>Optional template that filled the wizard. Empty when the user started from a blank project.</summary>
    public string? Template { get; }

    /// <summary>Step 2. How saved files are laid out.</summary>
    public GrabberSaveMode SaveMode { get; }

    /// <summary>Step 2. Rewrite links in saved HTML so the copy can be browsed offline.</summary>
    public bool ConvertLinks { get; }

    /// <summary>Step 2. Replace a file that already has the same name.</summary>
    public bool OverwriteExisting { get; }

    /// <summary>Step 3. Page filters. A filter may contain <c>*</c>.</summary>
    public IReadOnlyList<string> PageFilters { get; }

    /// <summary>Step 4. File filters. A filter may contain <c>*</c>.</summary>
    public IReadOnlyList<string> FileFilters { get; }

    /// <summary>Step 4. Smallest file to keep, in bytes. Null means no lower bound.</summary>
    public long? MinimumFileBytes { get; }

    /// <summary>Step 4. Largest file to keep, in bytes. Null means no upper bound.</summary>
    public long? MaximumFileBytes { get; }

    /// <summary>Step 3. How many link levels to follow on the site that contains <see cref="StartPage"/>.</summary>
    public int CurrentSiteDepth { get; }

    /// <summary>Step 3. How many link levels to follow on other sites.</summary>
    public int OtherSitesDepth { get; }

    /// <summary>
    /// Step 3. Ask for links that appear only after a page runs a script.
    /// Off unless this project turns it on. A template does not turn it on.
    /// </summary>
    public bool ExploreJavaScript { get; }

    /// <summary>Optional schedule start.</summary>
    public DateTimeOffset? StartAt { get; }

    /// <summary>Optional schedule stop.</summary>
    public DateTimeOffset? StopAt { get; }

    /// <summary>Whether the scheduler may start this project.</summary>
    public GrabberRunState RunState { get; }
}
