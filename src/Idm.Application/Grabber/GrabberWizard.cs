using System.Diagnostics.CodeAnalysis;
using Idm.Domain.Grabber;

namespace Idm.Application.Grabber;

/// <summary>
/// Four-step site grabber wizard.
/// Each step is checked before <see cref="Next"/> moves on.
/// <see cref="Back"/> keeps the last valid values, and a failed check leaves them in place.
/// This type does not open a socket, fetch a page, or write a file.
/// </summary>
public sealed class GrabberWizard
{
    /// <summary>Number of wizard steps.</summary>
    public const int StepCount = 4;

    /// <summary>
    /// Template name that saves pictures and does not save pages.
    /// Passing this name turns HTML link conversion off.
    /// The other built-in templates are <see cref="ProjectTemplateCatalog"/>.
    /// </summary>
    public const string ImagesTemplate = "images";

    private static readonly IReadOnlyList<string> EmptyStrings = [];

    private readonly HashSet<string> _existingNames;

    /// <summary>
    /// Starts a wizard on step 1.
    /// </summary>
    /// <param name="existingProjectNames">
    /// Names already saved. A new project cannot reuse one of them.
    /// The comparison ignores case and surrounding spaces.
    /// </param>
    /// <param name="id">Identity of the project this wizard edits. A new id is chosen when this is omitted.</param>
    public GrabberWizard(IEnumerable<string>? existingProjectNames = null, Guid? id = null)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Project id is empty.", nameof(id));
        }

        Id = id ?? Guid.NewGuid();
        _existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (existingProjectNames is null)
        {
            return;
        }

        foreach (var existing in existingProjectNames)
        {
            if (string.IsNullOrWhiteSpace(existing))
            {
                throw new ArgumentException("An existing project name is missing.", nameof(existingProjectNames));
            }

            _existingNames.Add(existing.Trim());
        }
    }

    /// <summary>Identity assigned to the project this wizard produces.</summary>
    public Guid Id { get; }

    /// <summary>The step on screen. The first step is 1.</summary>
    public int CurrentStep { get; private set; } = 1;

    /// <summary>Highest step whose values passed validation. Zero until step 1 is accepted.</summary>
    public int ValidatedThrough { get; private set; }

    /// <summary>Step 1. Unique project name. Null until that step is accepted.</summary>
    public string? ProjectName { get; private set; }

    /// <summary>Notes stored with the project. Empty until the caller supplies some.</summary>
    public string Description { get; private set; } = string.Empty;

    /// <summary>Step 1. Start page, with <c>http</c> added when the address had no scheme. Null until that step is accepted.</summary>
    public string? StartPage { get; private set; }

    /// <summary>Step 1. Optional sign-in. The password is not stored.</summary>
    public GrabberLogin? Login { get; private set; }

    /// <summary>Step 1. Pages that must not be visited.</summary>
    public IReadOnlyList<string> ExitPages { get; private set; } = EmptyStrings;

    /// <summary>Step 2. Template that filled this wizard. Null for a blank project.</summary>
    public string? Template { get; private set; }

    /// <summary>Step 2. How saved files are laid out.</summary>
    public GrabberSaveMode SaveMode { get; private set; } = GrabberSaveMode.ByCategory;

    /// <summary>Step 2. Rewrite links in saved HTML. Forced off for <see cref="ImagesTemplate"/>.</summary>
    public bool ConvertLinks { get; private set; }

    /// <summary>Step 2. Replace a file that already has the same name.</summary>
    public bool OverwriteExisting { get; private set; }

    /// <summary>Step 3. Page filters. A filter may contain <c>*</c>.</summary>
    public IReadOnlyList<string> PageFilters { get; private set; } = EmptyStrings;

    /// <summary>Step 3. How many link levels to follow on the site that contains <see cref="StartPage"/>.</summary>
    public int CurrentSiteDepth { get; private set; }

    /// <summary>Step 3. How many link levels to follow on other sites.</summary>
    public int OtherSitesDepth { get; private set; }

    /// <summary>
    /// Step 3. Ask for links that appear only after a page runs a script.
    /// A new wizard leaves this off. Applying a template does not turn it on.
    /// </summary>
    public bool ExploreJavaScript { get; private set; }

    /// <summary>Step 4. File filters. A filter may contain <c>*</c>.</summary>
    public IReadOnlyList<string> FileFilters { get; private set; } = EmptyStrings;

    /// <summary>Step 4. Smallest file to keep, in bytes. Null means no lower bound.</summary>
    public long? MinimumFileBytes { get; private set; }

    /// <summary>Step 4. Largest file to keep, in bytes. Null means no upper bound.</summary>
    public long? MaximumFileBytes { get; private set; }

    /// <summary>
    /// True when <paramref name="template"/> is <see cref="ImagesTemplate"/>.
    /// That template does not save pages, so HTML link conversion stays off.
    /// </summary>
    public static bool IsImagesTemplate(string? template)
    {
        return !string.IsNullOrWhiteSpace(template)
            && string.Equals(template.Trim(), ImagesTemplate, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Stores step 1 when the name is unique and the addresses are http, https, or ftp.
    /// An address with no scheme is stored as http. A failed check keeps the previous valid step.
    /// </summary>
    public GrabberWizardResult SubmitStart(
        string name,
        string startPage,
        GrabberLogin? login = null,
        IReadOnlyList<string>? exitPages = null,
        string description = "")
    {
        var blocked = RejectUnlessCurrent(1);
        if (blocked is not null)
        {
            return blocked;
        }

        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(startPage);
        ArgumentNullException.ThrowIfNull(description);

        var errors = new List<string>();
        TryReadName(name, errors, out var trimmedName);
        TryNormalizeStartPage(startPage, errors, out var normalizedStart);
        TryNormalizeExitPages(exitPages, errors, out var normalizedExits);
        if (errors.Count > 0)
        {
            return GrabberWizardResult.Failure(errors.ToArray());
        }

        ProjectName = trimmedName;
        Description = description;
        StartPage = normalizedStart;
        Login = login;
        ExitPages = normalizedExits;
        MarkValid(1);
        return GrabberWizardResult.Success();
    }

    /// <summary>
    /// Fills filters and depth from <paramref name="template"/>.
    /// The images template turns HTML link conversion off. Audio and video do the same.
    /// The full-site template leaves the wizard depth unchanged until that copy has a depth.
    /// Templates leave JavaScript exploration as it is. None of them turn it on.
    /// Nothing is fetched.
    /// </summary>
    public void UseTemplate(ProjectTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        var storedTemplate = NormalizeTemplate(template.Name);
        Template = storedTemplate;
        ConvertLinks = DisablesLinkConversion(storedTemplate) ? false : template.ConvertLinks;
        PageFilters = template.PageFilters;
        FileFilters = template.FileFilters;
        if (template.CurrentSiteDepth is int current && template.OtherSitesDepth is int other)
        {
            CurrentSiteDepth = current;
            OtherSitesDepth = other;
        }
    }

    /// <summary>
    /// Copies the current filters, depth, and link-conversion flag under <paramref name="name"/>.
    /// The built-in catalog is not changed.
    /// </summary>
    public ProjectTemplate CaptureTemplate(string name)
        => new(
            name,
            PageFilters,
            FileFilters,
            CurrentSiteDepth,
            OtherSitesDepth,
            ConvertLinks);

    /// <summary>
    /// Stores step 2. <see cref="ImagesTemplate"/> turns HTML link conversion off
    /// because that template does not save pages. Audio and video do the same.
    /// </summary>
    public GrabberWizardResult SubmitSave(
        GrabberSaveMode saveMode,
        bool convertLinks,
        bool overwriteExisting,
        string? template = null)
    {
        var blocked = RejectUnlessCurrent(2);
        if (blocked is not null)
        {
            return blocked;
        }

        if (!Enum.IsDefined(saveMode))
        {
            return GrabberWizardResult.Failure("Save mode is not defined.");
        }

        var storedTemplate = NormalizeTemplate(template);
        SaveMode = saveMode;
        ConvertLinks = DisablesLinkConversion(storedTemplate) ? false : convertLinks;
        OverwriteExisting = overwriteExisting;
        Template = storedTemplate;
        MarkValid(2);
        return GrabberWizardResult.Success();
    }

    /// <summary>
    /// Stores step 3: page filters and how deep the crawl may follow links.
    /// Nothing is fetched.
    /// </summary>
    public GrabberWizardResult SubmitPages(
        IReadOnlyList<string>? pageFilters,
        int currentSiteDepth,
        int otherSitesDepth)
    {
        var blocked = RejectUnlessCurrent(3);
        if (blocked is not null)
        {
            return blocked;
        }

        var errors = new List<string>();
        if (currentSiteDepth < 0)
        {
            errors.Add("Current site depth cannot be negative.");
        }

        if (otherSitesDepth < 0)
        {
            errors.Add("Other sites depth cannot be negative.");
        }

        TryCopyEntries(pageFilters, "A page filter is missing.", errors, out var filters);
        if (errors.Count > 0)
        {
            return GrabberWizardResult.Failure(errors.ToArray());
        }

        PageFilters = filters;
        CurrentSiteDepth = currentSiteDepth;
        OtherSitesDepth = otherSitesDepth;
        MarkValid(3);
        return GrabberWizardResult.Success();
    }

    /// <summary>
    /// Stores step 4: file filters and the optional size bounds.
    /// Nothing is fetched.
    /// </summary>
    public GrabberWizardResult SubmitFiles(
        IReadOnlyList<string>? fileFilters,
        long? minimumFileBytes,
        long? maximumFileBytes)
    {
        var blocked = RejectUnlessCurrent(4);
        if (blocked is not null)
        {
            return blocked;
        }

        var errors = new List<string>();
        if (minimumFileBytes < 0)
        {
            errors.Add("Minimum file size cannot be negative.");
        }

        if (maximumFileBytes < 0)
        {
            errors.Add("Maximum file size cannot be negative.");
        }

        if (minimumFileBytes > maximumFileBytes)
        {
            errors.Add("Minimum file size cannot exceed the maximum.");
        }

        TryCopyEntries(fileFilters, "A file filter is missing.", errors, out var filters);
        if (errors.Count > 0)
        {
            return GrabberWizardResult.Failure(errors.ToArray());
        }

        FileFilters = filters;
        MinimumFileBytes = minimumFileBytes;
        MaximumFileBytes = maximumFileBytes;
        MarkValid(4);
        return GrabberWizardResult.Success();
    }

    /// <summary>
    /// Moves to the next step when the current one has already passed validation.
    /// </summary>
    public GrabberWizardResult Next()
    {
        if (ValidatedThrough < CurrentStep)
        {
            return GrabberWizardResult.Failure("The current step is not valid yet.");
        }

        if (CurrentStep >= StepCount)
        {
            return GrabberWizardResult.Failure("The wizard is already on the last step.");
        }

        CurrentStep++;
        return GrabberWizardResult.Success();
    }

    /// <summary>
    /// Returns to the previous step. Valid names, addresses, and later steps stay stored.
    /// </summary>
    public void Back()
    {
        if (CurrentStep > 1)
        {
            CurrentStep--;
        }
    }

    /// <summary>
    /// Builds the project after every step has passed. The run state is
    /// <see cref="GrabberRunState.WizardOpen"/> while this wizard is in use.
    /// </summary>
    public bool TryCreateProject([NotNullWhen(true)] out GrabberProject? project)
    {
        var name = ProjectName;
        var startPage = StartPage;
        if (ValidatedThrough < StepCount || name is null || startPage is null)
        {
            project = null;
            return false;
        }

        project = new GrabberProject(
            Id,
            name,
            Description,
            startPage,
            ExitPages,
            SaveMode,
            ConvertLinks,
            OverwriteExisting,
            PageFilters,
            FileFilters,
            CurrentSiteDepth,
            OtherSitesDepth,
            Login,
            Template,
            startAt: null,
            stopAt: null,
            GrabberRunState.WizardOpen,
            MinimumFileBytes,
            MaximumFileBytes,
            ExploreJavaScript);
        return true;
    }

    /// <summary>
    /// Opens a saved project on the last setup step.
    /// The four stored steps are kept. Nothing is fetched and no file is written.
    /// <paramref name="otherProjectNames"/> may include this project's name; that name stays editable.
    /// </summary>
    public static GrabberWizard Reopen(GrabberProject project, IEnumerable<string>? otherProjectNames = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        var wizard = new GrabberWizard(NamesExceptThisProject(project.Name, otherProjectNames), project.Id);
        wizard.ProjectName = project.Name;
        wizard.Description = project.Description;
        wizard.StartPage = project.StartPage;
        wizard.Login = project.Login;
        wizard.ExitPages = project.ExitPages;
        wizard.Template = project.Template;
        wizard.SaveMode = project.SaveMode;
        wizard.ConvertLinks = project.ConvertLinks;
        wizard.OverwriteExisting = project.OverwriteExisting;
        wizard.PageFilters = project.PageFilters;
        wizard.FileFilters = project.FileFilters;
        wizard.CurrentSiteDepth = project.CurrentSiteDepth;
        wizard.OtherSitesDepth = project.OtherSitesDepth;
        wizard.ExploreJavaScript = project.ExploreJavaScript;
        wizard.MinimumFileBytes = project.MinimumFileBytes;
        wizard.MaximumFileBytes = project.MaximumFileBytes;
        wizard.CurrentStep = StepCount;
        wizard.ValidatedThrough = StepCount;
        return wizard;
    }

    private static IEnumerable<string>? NamesExceptThisProject(string projectName, IEnumerable<string>? names)
    {
        if (names is null)
        {
            return null;
        }

        var kept = new List<string>();
        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("An existing project name is missing.", "otherProjectNames");
            }

            if (string.Equals(name.Trim(), projectName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            kept.Add(name);
        }

        return kept;
    }

    private GrabberWizardResult? RejectUnlessCurrent(int step)
    {
        if (CurrentStep == step)
        {
            return null;
        }

        return GrabberWizardResult.Failure($"Step {step} is not the current step.");
    }

    private void MarkValid(int step)
    {
        if (ValidatedThrough < step)
        {
            ValidatedThrough = step;
        }
    }

    private bool TryReadName(string name, List<string> errors, out string trimmed)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            trimmed = string.Empty;
            errors.Add("The project name is required.");
            return false;
        }

        trimmed = name.Trim();
        if (_existingNames.Contains(trimmed))
        {
            errors.Add($"A project named '{trimmed}' already exists.");
            return false;
        }

        return true;
    }

    private static string? NormalizeTemplate(string? template)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return null;
        }

        var trimmed = template.Trim();
        if (ProjectTemplateCatalog.TryLoad(trimmed, out var known))
        {
            return known.Name;
        }

        return IsImagesTemplate(trimmed) ? ImagesTemplate : trimmed;
    }

    /// <summary>
    /// Pictures, audio, and video do not save HTML pages, so link conversion stays off.
    /// The images name is checked on its own so that rule does not depend on the catalog flag.
    /// </summary>
    private static bool DisablesLinkConversion(string? template)
    {
        if (IsImagesTemplate(template))
        {
            return true;
        }

        return template is not null
            && ProjectTemplateCatalog.TryLoad(template, out var known)
            && !known.RequiresExplicitDepth
            && !known.ConvertLinks;
    }

    private static bool TryNormalizeStartPage(string startPage, List<string> errors, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(startPage))
        {
            normalized = string.Empty;
            errors.Add("The start page is required.");
            return false;
        }

        if (!TryNormalizeAddress(startPage, out normalized))
        {
            errors.Add("The start page is not a valid http, https, or ftp address.");
            return false;
        }

        return true;
    }

    private static bool TryNormalizeExitPages(
        IReadOnlyList<string>? pages,
        List<string> errors,
        out IReadOnlyList<string> copy)
    {
        if (pages is null || pages.Count == 0)
        {
            copy = EmptyStrings;
            return true;
        }

        var buffer = new List<string>(pages.Count);
        var failed = false;
        foreach (var page in pages)
        {
            if (string.IsNullOrWhiteSpace(page))
            {
                errors.Add("An exit page is missing.");
                failed = true;
                continue;
            }

            if (!TryNormalizeAddress(page, out var normalized))
            {
                errors.Add($"Exit page '{page.Trim()}' is not a valid http, https, or ftp address.");
                failed = true;
                continue;
            }

            buffer.Add(normalized);
        }

        if (failed)
        {
            copy = EmptyStrings;
            return false;
        }

        copy = Array.AsReadOnly(buffer.ToArray());
        return true;
    }

    private static bool TryCopyEntries(
        IReadOnlyList<string>? values,
        string missingMessage,
        List<string> errors,
        out IReadOnlyList<string> copy)
    {
        if (values is null || values.Count == 0)
        {
            copy = EmptyStrings;
            return true;
        }

        var buffer = new string[values.Count];
        for (var index = 0; index < values.Count; index++)
        {
            var value = values[index];
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add(missingMessage);
                copy = EmptyStrings;
                return false;
            }

            buffer[index] = value;
        }

        copy = Array.AsReadOnly(buffer);
        return true;
    }

    /// <summary>
    /// An address with no scheme is http. http, https, and ftp are the grabber schemes.
    /// The text is not requested.
    /// </summary>
    private static bool TryNormalizeAddress(string address, out string normalized)
    {
        var text = address.Trim();
        if (!HasScheme(text))
        {
            text = "http://" + text;
        }

        if (Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && !string.IsNullOrEmpty(uri.Host)
            && IsGrabberScheme(uri.Scheme))
        {
            normalized = text;
            return true;
        }

        normalized = string.Empty;
        return false;
    }

    private static bool HasScheme(string value)
    {
        var separator = value.IndexOf("://", StringComparison.Ordinal);
        if (separator <= 0)
        {
            return false;
        }

        for (var index = 0; index < separator; index++)
        {
            var character = value[index];
            if (index == 0)
            {
                if (!char.IsAsciiLetter(character))
                {
                    return false;
                }

                continue;
            }

            if (!char.IsAsciiLetter(character) && character is not ('+' or '.' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsGrabberScheme(string scheme)
    {
        return scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("ftp", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Outcome of one wizard check. Failure is a list of errors, not an exception.
/// </summary>
public sealed class GrabberWizardResult
{
    private static readonly IReadOnlyList<string> NoErrors = [];

    private GrabberWizardResult(bool succeeded, IReadOnlyList<string> errors)
    {
        Succeeded = succeeded;
        Errors = errors;
    }

    /// <summary>True when the step was stored or the move was allowed.</summary>
    public bool Succeeded { get; }

    /// <summary>Empty on success. One or more messages when the step was rejected.</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>A check that stored the step or moved on.</summary>
    public static GrabberWizardResult Success()
    {
        return new GrabberWizardResult(succeeded: true, NoErrors);
    }

    /// <summary>A rejected check. At least one error is required.</summary>
    public static GrabberWizardResult Failure(params string[] errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Length == 0)
        {
            throw new ArgumentException("A failed validation needs at least one error.", nameof(errors));
        }

        var copy = new string[errors.Length];
        for (var index = 0; index < errors.Length; index++)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(errors[index]);
            copy[index] = errors[index];
        }

        return new GrabberWizardResult(succeeded: false, Array.AsReadOnly(copy));
    }
}
