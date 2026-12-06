using System.IO;
using System.Runtime.ExceptionServices;
using Idm.App.ViewModels;
using Idm.Application.Downloads;
using Idm.Application.Grabber;
using Idm.Domain.Downloads;
using Idm.Domain.Grabber;
using Idm.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Idm.App.Tests;

public sealed class GrabberTreeNodesTests : IDisposable
{
    private readonly string _directory;

    public GrabberTreeNodesTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "idm-grabber-tree-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void ReloadingTheSameDatabaseShowsTheGrabberProject()
    {
        var path = DatabasePath();
        var project = Sample();

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
            repository.Save(project);
        }

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
            var root = GrabberTreeNodes.LoadRoot(repository);

            Assert.Equal(TreeNodeKind.GrabberProjects, root.Kind);
            Assert.Equal("مشاريع الجالب", root.Title);
            Assert.Null(root.Id);
            var node = Assert.IsType<GrabberProjectTreeNode>(Assert.Single(root.Children!));
            Assert.Equal(TreeNodeKind.GrabberProject, node.Kind);
            Assert.Equal(project.Id, node.Id);
            Assert.Equal(project.Name, node.Title);
            Assert.Equal(project.StartPage, node.Project.StartPage);
            Assert.Equal(project.RunState, node.Project.RunState);
            Assert.Equal(project.FileFilters, node.Project.FileFilters);
            Assert.Equal(project.Login, node.Project.Login);
        }
    }

    [Fact]
    public void DeletingAGrabberProjectLeavesTheMainListDownload()
    {
        var path = DatabasePath();
        var project = Sample();
        var categoryId = Guid.Parse("12121212-3434-5656-7878-909090909090");
        var job = new DownloadJob(
            Guid.Parse("6f1e0c2a-7b3d-4e5f-9a10-112233445566"),
            "https://example.com/moved.pdf",
            "moved.part",
            @"D:\Downloads\Documents\moved.pdf",
            DownloadProtocol.Https,
            categoryId: categoryId);

        using (var db = new IdmDb(path))
        {
            new SqliteGrabberProjectRepository(db).Save(project);
            new SqliteDownloadRepository(db).Add(job, []);
        }

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository grabber = new SqliteGrabberProjectRepository(db);
            IDownloadRepository downloads = new SqliteDownloadRepository(db);
            var root = GrabberTreeNodes.LoadRoot(grabber);
            var node = Assert.IsType<GrabberProjectTreeNode>(Assert.Single(root.Children!));

            node.DeleteCommand.Execute(null);

            Assert.NotNull(root.Children);
            Assert.Empty(root.Children);
            Assert.Empty(grabber.List());
            var kept = Assert.Single(downloads.List());
            Assert.Equal(job.Id, kept.Id);
            Assert.Equal(categoryId, kept.CategoryId);
            Assert.Equal(@"D:\Downloads\Documents\moved.pdf", kept.FinalPath);
        }

        using (var db = new IdmDb(path))
        {
            Assert.Empty(new SqliteGrabberProjectRepository(db).List());
            var kept = Assert.Single(new SqliteDownloadRepository(db).List());
            Assert.Equal(job.Id, kept.Id);
            Assert.Equal(categoryId, kept.CategoryId);
            Assert.Equal(job.Url, kept.Url);
        }
    }

    [Fact]
    public void OpenReturnsTheLastSetupStepWhenExplorationHasNotStarted()
    {
        var path = DatabasePath();
        var project = Sample(GrabberRunState.WizardOpen);

        using var db = new IdmDb(path);
        IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
        var root = GrabberTreeNodes.LoadRoot(repository);
        var node = GrabberTreeNodes.Save(repository, project, root);

        var session = node.Open();

        Assert.Equal(GrabberSurface.Setup, session.Surface);
        Assert.NotNull(session.Wizard);
        Assert.Equal(GrabberWizard.StepCount, session.Wizard.CurrentStep);
        Assert.Equal(GrabberWizard.StepCount, session.Wizard.ValidatedThrough);
        Assert.Equal(project.Id, session.Wizard.Id);
        Assert.Equal(project.Name, session.Wizard.ProjectName);
        Assert.Equal(project.StartPage, session.Wizard.StartPage);
        Assert.Equal(project.PageFilters, session.Wizard.PageFilters);
        Assert.Equal(project.FileFilters, session.Wizard.FileFilters);
        Assert.Empty(session.Results);
        Assert.Equal(GrabberRunState.WizardOpen, repository.Get(project.Id)!.RunState);
        Assert.Empty(repository.ListResults(project.Id));
    }

    [Fact]
    public void OpenReturnsTheResultsScreenWhenTheProjectHasResults()
    {
        var path = DatabasePath();
        var project = Sample(GrabberRunState.Closed);
        var results = new[] { "https://example.com/a.pdf", "https://example.com/b.jpg" };

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
            repository.Save(project);
            repository.ReplaceResults(project.Id, results);
        }

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
            var node = Assert.IsType<GrabberProjectTreeNode>(
                Assert.Single(GrabberTreeNodes.LoadRoot(repository).Children!));

            node.OpenCommand.Execute(null);

            var session = node.Opened;
            Assert.NotNull(session);
            Assert.Equal(GrabberSurface.Results, session.Surface);
            Assert.Null(session.Wizard);
            Assert.Equal(results, session.Results);
            Assert.Equal(GrabberRunState.Closed, repository.Get(project.Id)!.RunState);
        }
    }

    [Fact]
    public void OpenShowsTheResultsScreenWhenExplorationAlreadyStarted()
    {
        var path = DatabasePath();
        var project = Sample(GrabberRunState.Exploring);

        using var db = new IdmDb(path);
        IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
        var node = GrabberTreeNodes.Save(repository, project, GrabberTreeNodes.LoadRoot(repository));

        var session = node.Open();

        Assert.Equal(GrabberSurface.Results, session.Surface);
        Assert.Null(session.Wizard);
        Assert.Empty(session.Results);
        Assert.Equal(GrabberRunState.Exploring, repository.Get(project.Id)!.RunState);
    }

    [Fact]
    public void ScheduleRecordsTheChoiceWithoutStartingACrawl()
    {
        var path = DatabasePath();
        var project = Sample(GrabberRunState.WizardOpen);
        var start = new DateTimeOffset(2026, 12, 8, 7, 15, 0, TimeSpan.Zero);
        var stop = new DateTimeOffset(2026, 12, 8, 19, 45, 0, TimeSpan.Zero);

        using (var db = new IdmDb(path))
        {
            IGrabberProjectRepository repository = new SqliteGrabberProjectRepository(db);
            IDownloadRepository downloads = new SqliteDownloadRepository(db);
            var node = GrabberTreeNodes.Save(repository, project, GrabberTreeNodes.LoadRoot(repository));

            node.ScheduleCommand.Execute(new GrabberScheduleChoice(start, stop));

            Assert.True(node.IsScheduled);
            Assert.Equal(start, node.Project.StartAt);
            Assert.Equal(stop, node.Project.StopAt);
            Assert.Equal(GrabberRunState.WizardOpen, node.Project.RunState);
            Assert.Empty(downloads.List());
            Assert.Empty(repository.ListResults(project.Id));

            var session = node.Open();
            Assert.Equal(GrabberSurface.Setup, session.Surface);
            Assert.NotNull(session.Wizard);
            Assert.Equal(GrabberWizard.StepCount, session.Wizard.CurrentStep);
        }

        using (var db = new IdmDb(path))
        {
            var loaded = new SqliteGrabberProjectRepository(db).Get(project.Id);
            Assert.NotNull(loaded);
            Assert.Equal(start, loaded.StartAt);
            Assert.Equal(stop, loaded.StopAt);
            Assert.Equal(GrabberRunState.WizardOpen, loaded.RunState);
            Assert.Empty(new SqliteDownloadRepository(db).List());
        }
    }

    [Fact]
    public void MainViewModelShowsTheProjectAfterTheDatabaseIsReopened()
    {
        var path = DatabasePath();
        var project = Sample();

        using (var db = new IdmDb(path))
        {
            new SqliteGrabberProjectRepository(db).Save(project);
        }

        RunOnSta(() =>
        {
            using var db = new IdmDb(path);
            IGrabberProjectRepository grabber = new SqliteGrabberProjectRepository(db);
            var viewModel = new MainViewModel(new SqliteDownloadRepository(db), grabberProjects: grabber);
            var root = Assert.Single(viewModel.Tree, node => node.Kind == TreeNodeKind.GrabberProjects);
            var child = Assert.IsType<GrabberProjectTreeNode>(Assert.Single(root.Children!));
            Assert.Equal(project.Id, child.Id);
            Assert.Equal(project.Name, child.Title);
        });
    }

    private string DatabasePath() => Path.Combine(_directory, "idm.sqlite");

    private static GrabberProject Sample(GrabberRunState runState = GrabberRunState.WizardOpen)
    {
        return new GrabberProject(
            Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            "Docs mirror",
            "Offline copy",
            "https://example.com/start",
            ["https://example.com/logout"],
            GrabberSaveMode.ByCategory,
            convertLinks: true,
            overwriteExisting: false,
            ["*/docs/*"],
            ["*.pdf"],
            currentSiteDepth: 2,
            otherSitesDepth: 0,
            new GrabberLogin("ada", "vault-1"),
            template: "custom",
            startAt: null,
            stopAt: null,
            runState,
            minimumFileBytes: 128,
            maximumFileBytes: 4096);
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(30)))
        {
            throw new TimeoutException("The STA thread did not finish.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
