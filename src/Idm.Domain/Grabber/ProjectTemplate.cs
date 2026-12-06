using System.Diagnostics.CodeAnalysis;
using Idm.Domain;

namespace Idm.Domain.Grabber;

/// <summary>
/// Filters and depth a grabber wizard can start from.
/// Images, audio, and video fill a limited depth on the current site and zero on other sites.
/// The full-site template leaves the depth empty until the user sets it.
/// A value returned by <see cref="ProjectTemplateCatalog"/> is a copy: changing its depth does not change the catalog.
/// This type does not contact a site.
/// </summary>
public sealed class ProjectTemplate
{
    /// <summary>
    /// Stores one template. <paramref name="requiresExplicitDepth"/> is set for the full-site template,
    /// which starts without a depth until <see cref="ChangeDepth"/> is called.
    /// Every other template stores both depths.
    /// </summary>
    public ProjectTemplate(
        string name,
        IReadOnlyList<string> pageFilters,
        IReadOnlyList<string> fileFilters,
        int? currentSiteDepth,
        int? otherSitesDepth,
        bool convertLinks,
        bool requiresExplicitDepth = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (currentSiteDepth is null != otherSitesDepth is null)
        {
            throw new ArgumentException(
                "Current site depth and other sites depth are set together.",
                nameof(currentSiteDepth));
        }

        if (!requiresExplicitDepth && currentSiteDepth is null)
        {
            throw new ArgumentException("The template needs a depth for the current site.", nameof(currentSiteDepth));
        }

        if (currentSiteDepth is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(currentSiteDepth), currentSiteDepth, "Depth cannot be negative.");
        }

        if (otherSitesDepth is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(otherSitesDepth), otherSitesDepth, "Depth cannot be negative.");
        }

        Name = name.Trim();
        PageFilters = ListCopies.Strings(pageFilters, nameof(pageFilters));
        FileFilters = ListCopies.Strings(fileFilters, nameof(fileFilters));
        CurrentSiteDepth = currentSiteDepth;
        OtherSitesDepth = otherSitesDepth;
        ConvertLinks = convertLinks;
        RequiresExplicitDepth = requiresExplicitDepth;
    }

    /// <summary>Name stored with the template. Built-in names are <see cref="ProjectTemplateCatalog"/>.</summary>
    public string Name { get; }

    /// <summary>Page filters. A filter may contain <c>*</c>. Empty when every page within the depth is allowed.</summary>
    public IReadOnlyList<string> PageFilters { get; }

    /// <summary>File filters. A filter may contain <c>*</c>.</summary>
    public IReadOnlyList<string> FileFilters { get; }

    /// <summary>
    /// Link levels on the site that contains the start page.
    /// Null when <see cref="RequiresExplicitDepth"/> is set and the user has not chosen a depth yet.
    /// </summary>
    public int? CurrentSiteDepth { get; private set; }

    /// <summary>
    /// Link levels on other sites.
    /// Null when <see cref="RequiresExplicitDepth"/> is set and the user has not chosen a depth yet.
    /// </summary>
    public int? OtherSitesDepth { get; private set; }

    /// <summary>Rewrite links in saved HTML. Off for templates that do not save pages.</summary>
    public bool ConvertLinks { get; }

    /// <summary>
    /// True for the full-site template. The catalog copy has no depth until the user sets one on that copy.
    /// </summary>
    public bool RequiresExplicitDepth { get; }

    /// <summary>
    /// JavaScript exploration. Every template leaves this off, including a template the user saved.
    /// A project can turn the option on separately.
    /// </summary>
    public bool ExploreJavaScript => false;

    /// <summary>
    /// Sets both depths on this instance.
    /// A catalog template is a different instance, so this does not change the catalog.
    /// </summary>
    public void ChangeDepth(int currentSiteDepth, int otherSitesDepth)
    {
        if (currentSiteDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(currentSiteDepth), currentSiteDepth, "Depth cannot be negative.");
        }

        if (otherSitesDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(otherSitesDepth), otherSitesDepth, "Depth cannot be negative.");
        }

        CurrentSiteDepth = currentSiteDepth;
        OtherSitesDepth = otherSitesDepth;
    }

    /// <summary>A new template with the same name, filters, depth, and flags.</summary>
    public ProjectTemplate Copy()
        => new(
            Name,
            PageFilters,
            FileFilters,
            CurrentSiteDepth,
            OtherSitesDepth,
            ConvertLinks,
            RequiresExplicitDepth);

    /// <summary>
    /// Copies <paramref name="templates"/> so a later <see cref="ChangeDepth"/> on an input does not change the result.
    /// Names are unique, ignoring case. A null list is empty.
    /// </summary>
    public static IReadOnlyList<ProjectTemplate> Snapshot(IReadOnlyList<ProjectTemplate>? templates)
    {
        if (templates is null || templates.Count == 0)
        {
            return [];
        }

        var copy = new ProjectTemplate[templates.Count];
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < templates.Count; index++)
        {
            var template = templates[index] ?? throw new ArgumentException("A user template is missing.", nameof(templates));
            var snapshot = template.Copy();
            if (!names.Add(snapshot.Name))
            {
                throw new ArgumentException(
                    $"A user template named '{snapshot.Name}' is already in the list.",
                    nameof(templates));
            }

            copy[index] = snapshot;
        }

        return Array.AsReadOnly(copy);
    }
}

/// <summary>
/// Images, audio, video, and full site. Each lookup returns a copy.
/// Nothing in this catalog contacts a site. User templates are stored with settings, not here.
/// </summary>
public static class ProjectTemplateCatalog
{
    /// <summary>Template that saves pictures and does not save pages.</summary>
    public const string ImagesName = "images";

    /// <summary>Template that saves audio and does not save pages.</summary>
    public const string AudioName = "audio";

    /// <summary>Template that saves video and does not save pages.</summary>
    public const string VideoName = "video";

    /// <summary>Template that saves a site. The user sets the depth on the loaded copy.</summary>
    public const string FullSiteName = "full-site";

    /// <summary>
    /// Link levels the images, audio, and video templates follow on the current site.
    /// Other sites stay at zero. The full-site template does not use this value.
    /// </summary>
    public const int LimitedCurrentSiteDepth = 1;

    private static readonly string[] ImageFiles =
    [
        "*.jpg",
        "*.jpeg",
        "*.png",
        "*.gif",
        "*.bmp",
        "*.webp",
        "*.tif",
        "*.tiff",
        "*.ico",
        "*.svg",
    ];

    private static readonly string[] AudioFiles =
    [
        "*.mp3",
        "*.wav",
        "*.flac",
        "*.aac",
        "*.ogg",
        "*.m4a",
        "*.wma",
    ];

    private static readonly string[] VideoFiles =
    [
        "*.mp4",
        "*.mkv",
        "*.avi",
        "*.mov",
        "*.wmv",
        "*.webm",
        "*.flv",
        "*.mpg",
        "*.mpeg",
    ];

    private static readonly string[] FullSiteFiles =
    [
        "*.html",
        "*.htm",
        "*.css",
        "*.js",
        "*.jpg",
        "*.jpeg",
        "*.png",
        "*.gif",
        "*.svg",
        "*.webp",
        "*.ico",
        "*.woff",
        "*.woff2",
    ];

    private static readonly ProjectTemplate[] Originals =
    [
        new(ImagesName, [], ImageFiles, LimitedCurrentSiteDepth, 0, convertLinks: false),
        new(AudioName, [], AudioFiles, LimitedCurrentSiteDepth, 0, convertLinks: false),
        new(VideoName, [], VideoFiles, LimitedCurrentSiteDepth, 0, convertLinks: false),
        new(
            FullSiteName,
            [],
            FullSiteFiles,
            currentSiteDepth: null,
            otherSitesDepth: null,
            convertLinks: true,
            requiresExplicitDepth: true),
    ];

    /// <summary>The four built-in templates, each a new copy.</summary>
    public static IReadOnlyList<ProjectTemplate> BuiltIn
    {
        get
        {
            var copies = new ProjectTemplate[Originals.Length];
            for (var index = 0; index < Originals.Length; index++)
            {
                copies[index] = Originals[index].Copy();
            }

            return Array.AsReadOnly(copies);
        }
    }

    /// <summary>A copy of the built-in template named <paramref name="name"/>, ignoring case and surrounding spaces.</summary>
    public static ProjectTemplate Load(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!TryLoad(name, out var template))
        {
            throw new ArgumentException($"There is no project template named '{name.Trim()}'.", nameof(name));
        }

        return template;
    }

    /// <summary>
    /// Copies the built-in template named <paramref name="name"/>.
    /// False when the name is missing or not one of the four built-in templates.
    /// </summary>
    public static bool TryLoad(string? name, [NotNullWhen(true)] out ProjectTemplate? template)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            template = null;
            return false;
        }

        var trimmed = name.Trim();
        foreach (var candidate in Originals)
        {
            if (string.Equals(candidate.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                template = candidate.Copy();
                return true;
            }
        }

        template = null;
        return false;
    }
}
