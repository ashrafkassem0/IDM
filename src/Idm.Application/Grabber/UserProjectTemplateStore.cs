using Idm.Application.Settings;
using Idm.Domain.Grabber;

namespace Idm.Application.Grabber;

/// <summary>
/// Saves a grabber template under its name in the settings store.
/// Built-in templates stay on <see cref="ProjectTemplateCatalog"/> and are not written here.
/// This type does not contact a site.
/// </summary>
public sealed class UserProjectTemplateStore
{
    private readonly ISettingsStore _store;

    /// <summary>Reads and writes templates through <paramref name="store"/>.</summary>
    public UserProjectTemplateStore(ISettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Templates the user has saved. Empty until the first save.</summary>
    public IReadOnlyList<ProjectTemplate> Load()
        => _store.Load().UserTemplates;

    /// <summary>
    /// The saved template whose name matches <paramref name="name"/>, ignoring case.
    /// The result is a copy. Null when the user has not saved that name.
    /// </summary>
    public ProjectTemplate? Find(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        foreach (var template in Load())
        {
            if (string.Equals(template.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return template.Copy();
            }
        }

        return null;
    }

    /// <summary>
    /// Stores <paramref name="template"/> under its name.
    /// A saved template with the same name, ignoring case, is replaced.
    /// </summary>
    public void Save(ProjectTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        var settings = _store.Load();
        _store.Save(settings.WithUserTemplate(template));
    }

    /// <summary>
    /// Stores the wizard's current filters, depth, and link-conversion flag under <paramref name="name"/>.
    /// </summary>
    public void SaveCurrent(GrabberWizard wizard, string name)
    {
        ArgumentNullException.ThrowIfNull(wizard);
        Save(wizard.CaptureTemplate(name));
    }
}
