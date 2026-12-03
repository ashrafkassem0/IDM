using Idm.Domain;

namespace Idm.Domain.Categories;

/// <summary>
/// A category of downloads: extensions or an optional site mask, and the folder used for new files.
/// </summary>
public sealed record Category
{
    /// <summary>
    /// Stores a category. <paramref name="siteMask"/> is omitted when the category is not tied to a site.
    /// </summary>
    public Category(
        Guid id,
        string name,
        IReadOnlyList<string> extensions,
        string folder,
        bool rememberLastFolder,
        string? siteMask = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (siteMask is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(siteMask);
        }

        Id = id;
        Name = name;
        Extensions = ListCopies.Strings(extensions, nameof(extensions));
        Folder = folder;
        RememberLastFolder = rememberLastFolder;
        SiteMask = siteMask;
    }

    /// <summary>Identity of this category.</summary>
    public Guid Id { get; }

    /// <summary>Display name.</summary>
    public string Name { get; }

    /// <summary>Extensions that belong in this category, such as <c>zip</c>.</summary>
    public IReadOnlyList<string> Extensions { get; }

    /// <summary>Optional site mask. A mask may contain <c>*</c>.</summary>
    public string? SiteMask { get; }

    /// <summary>Folder used for downloads in this category.</summary>
    public string Folder { get; }

    /// <summary>When set, the last folder chosen for this category becomes its default.</summary>
    public bool RememberLastFolder { get; }
}
