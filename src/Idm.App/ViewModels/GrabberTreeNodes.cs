using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Idm.App.Resources;
using Idm.Application.Grabber;
using Idm.Domain.Grabber;

namespace Idm.App.ViewModels;

/// <summary>Where opening a saved grabber project lands.</summary>
public enum GrabberSurface
{
    /// <summary>The last setup step. Exploration has not started and there are no results.</summary>
    Setup,

    /// <summary>The results screen. Exploration has started or result addresses are stored.</summary>
    Results,
}

/// <summary>
/// The schedule written by the grabber tree.
/// Times are stored on the project. This choice does not start a crawl.
/// </summary>
public sealed record GrabberScheduleChoice(DateTimeOffset? StartAt, DateTimeOffset? StopAt);

/// <summary>
/// What <see cref="GrabberProjectTreeNode.Open"/> shows.
/// A setup session holds the wizard on the last setup step.
/// A results session holds the stored addresses and does not open the wizard.
/// </summary>
public sealed class GrabberOpenSession
{
    private GrabberOpenSession(GrabberSurface surface, GrabberWizard? wizard, IReadOnlyList<string> results)
    {
        Surface = surface;
        Wizard = wizard;
        Results = results;
    }

    /// <summary>Setup or results.</summary>
    public GrabberSurface Surface { get; }

    /// <summary>The wizard on the last setup step. Null on the results screen.</summary>
    public GrabberWizard? Wizard { get; }

    /// <summary>Stored result addresses. Empty on the setup step.</summary>
    public IReadOnlyList<string> Results { get; }

    /// <summary>
    /// Chooses the screen for <paramref name="project"/>.
    /// No results and a closed or wizard-open project return the last setup step.
    /// Stored results, or a project already exploring or stopped on its main action, return the results screen.
    /// </summary>
    public static GrabberOpenSession Create(
        GrabberProject project,
        IReadOnlyList<string> results,
        IEnumerable<string>? otherProjectNames = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(results);
        if (GrabberTreeNodes.ExplorationHasNotStarted(project, results.Count))
        {
            return new GrabberOpenSession(
                GrabberSurface.Setup,
                GrabberWizard.Reopen(project, otherProjectNames),
                []);
        }

        return new GrabberOpenSession(GrabberSurface.Results, wizard: null, CopyResults(results));
    }

    private static IReadOnlyList<string> CopyResults(IReadOnlyList<string> results)
    {
        var copy = new string[results.Count];
        for (var index = 0; index < results.Count; index++)
        {
            var url = results[index];
            if (string.IsNullOrWhiteSpace(url))
            {
                throw new ArgumentException("A result address is missing.", nameof(results));
            }

            copy[index] = url;
        }

        return copy;
    }
}

/// <summary>
/// Builds the grabber folder and the project rows under it.
/// Save, open, schedule, and delete go through <see cref="IGrabberProjectRepository"/>.
/// None of them starts a crawl or removes a download job.
/// </summary>
public static class GrabberTreeNodes
{
    /// <summary>
    /// True when the project has no stored results and its run state is closed or wizard-open.
    /// Exploring and open-and-stopped count as exploration already started.
    /// </summary>
    public static bool ExplorationHasNotStarted(GrabberProject project, int resultCount)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (resultCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(resultCount), resultCount, "Result count cannot be negative.");
        }

        return resultCount == 0
            && project.RunState is GrabberRunState.Closed or GrabberRunState.WizardOpen;
    }

    /// <summary>
    /// A grabber folder filled from <paramref name="repository"/>.
    /// The folder title is the same text the main tree uses.
    /// </summary>
    public static TreeNodeViewModel LoadRoot(IGrabberProjectRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var root = new TreeNodeViewModel(
            UiText.Get("Tree.GrabberProjects"),
            TreeNodeKind.GrabberProjects,
            id: null,
            allowChildren: true);
        Attach(root, repository);
        return root;
    }

    /// <summary>
    /// Adds each stored project under the grabber folder already present in <paramref name="tree"/>.
    /// </summary>
    public static void AttachTo(ObservableCollection<TreeNodeViewModel> tree, IGrabberProjectRepository repository)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(repository);
        foreach (var node in tree)
        {
            if (node.Kind != TreeNodeKind.GrabberProjects)
            {
                continue;
            }

            Attach(node, repository);
            return;
        }

        throw new ArgumentException("The tree has no grabber folder.", nameof(tree));
    }

    /// <summary>
    /// Writes <paramref name="project"/> and shows it under <paramref name="grabberRoot"/>.
    /// An existing row with the same id is replaced so a renamed project keeps one node.
    /// </summary>
    public static GrabberProjectTreeNode Save(
        IGrabberProjectRepository repository,
        GrabberProject project,
        TreeNodeViewModel grabberRoot)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(project);
        var children = RequireChildren(grabberRoot);
        repository.Save(project);
        for (var index = 0; index < children.Count; index++)
        {
            if (children[index] is GrabberProjectTreeNode existing && existing.Id == project.Id)
            {
                var replacement = new GrabberProjectTreeNode(project, repository, children);
                children[index] = replacement;
                return replacement;
            }
        }

        var node = new GrabberProjectTreeNode(project, repository, children);
        children.Add(node);
        return node;
    }

    private static void Attach(TreeNodeViewModel grabberRoot, IGrabberProjectRepository repository)
    {
        var children = RequireChildren(grabberRoot);
        foreach (var project in repository.List())
        {
            children.Add(new GrabberProjectTreeNode(project, repository, children));
        }
    }

    private static ObservableCollection<TreeNodeViewModel> RequireChildren(TreeNodeViewModel grabberRoot)
    {
        ArgumentNullException.ThrowIfNull(grabberRoot);
        if (grabberRoot.Kind != TreeNodeKind.GrabberProjects || grabberRoot.Children is null)
        {
            throw new ArgumentException("The node is not the grabber folder.", nameof(grabberRoot));
        }

        return grabberRoot.Children;
    }
}

/// <summary>
/// One saved project under the grabber folder.
/// Open returns the last setup step or the results screen.
/// Schedule records start and stop without starting a crawl.
/// Delete removes this project only.
/// </summary>
public sealed class GrabberProjectTreeNode : TreeNodeViewModel
{
    private readonly IGrabberProjectRepository _repository;
    private readonly ObservableCollection<TreeNodeViewModel> _siblings;

    /// <summary>Creates a leaf for <paramref name="project"/>.</summary>
    public GrabberProjectTreeNode(
        GrabberProject project,
        IGrabberProjectRepository repository,
        ObservableCollection<TreeNodeViewModel> siblings)
        : base(project.Name, TreeNodeKind.GrabberProject, project.Id)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(siblings);
        Project = project;
        _repository = repository;
        _siblings = siblings;
        OpenCommand = new RelayCommand(() => Open());
        DeleteCommand = new RelayCommand(Delete);
        ScheduleCommand = new RelayCommand<GrabberScheduleChoice>(choice =>
        {
            ArgumentNullException.ThrowIfNull(choice);
            Schedule(choice.StartAt, choice.StopAt);
        });
    }

    /// <summary>The stored project. Schedule replaces it with the same run state and new times.</summary>
    public GrabberProject Project { get; private set; }

    /// <summary>True when a start or a stop is stored.</summary>
    public bool IsScheduled => Project.StartAt is not null || Project.StopAt is not null;

    /// <summary>The session from the last <see cref="Open"/>. Null until then.</summary>
    public GrabberOpenSession? Opened { get; private set; }

    /// <summary>Opens the project on the last logical step.</summary>
    public IRelayCommand OpenCommand { get; }

    /// <summary>Records a schedule choice. The crawl is not started.</summary>
    public IRelayCommand<GrabberScheduleChoice> ScheduleCommand { get; }

    /// <summary>Removes this project from the store and from the grabber folder.</summary>
    public IRelayCommand DeleteCommand { get; }

    /// <summary>
    /// Opens the last setup step when exploration has not started.
    /// Opens the results screen when result addresses are stored or exploration has already started.
    /// The project run state is not changed and nothing is fetched.
    /// </summary>
    public GrabberOpenSession Open()
    {
        var current = _repository.Get(Project.Id)
            ?? throw new InvalidOperationException($"Grabber project '{Project.Id}' was not found.");
        Project = current;
        var results = _repository.ListResults(Project.Id);
        var others = new List<string>();
        foreach (var project in _repository.List())
        {
            if (project.Id != Project.Id)
            {
                others.Add(project.Name);
            }
        }

        Opened = GrabberOpenSession.Create(Project, results, others);
        return Opened;
    }

    /// <summary>
    /// Stores <paramref name="startAt"/> and <paramref name="stopAt"/> on this project.
    /// Run state stays as it was. A crawl is not started.
    /// </summary>
    public void Schedule(DateTimeOffset? startAt, DateTimeOffset? stopAt)
    {
        _repository.Schedule(Project.Id, startAt, stopAt);
        Project = new GrabberProject(
            Project.Id,
            Project.Name,
            Project.Description,
            Project.StartPage,
            Project.ExitPages,
            Project.SaveMode,
            Project.ConvertLinks,
            Project.OverwriteExisting,
            Project.PageFilters,
            Project.FileFilters,
            Project.CurrentSiteDepth,
            Project.OtherSitesDepth,
            Project.Login,
            Project.Template,
            startAt,
            stopAt,
            Project.RunState,
            Project.MinimumFileBytes,
            Project.MaximumFileBytes,
            Project.ExploreJavaScript);
    }

    /// <summary>
    /// Removes this project from the store and from the folder.
    /// Download jobs that were added to the main list stay there.
    /// </summary>
    public void Delete()
    {
        _repository.Delete(Project.Id);
        _siblings.Remove(this);
    }
}
