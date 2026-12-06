using Idm.Application.Grabber;
using Idm.Domain.Grabber;
using Xunit;

namespace Idm.Application.Tests.Grabber;

public class GrabberWizardTests
{
    [Fact]
    public void DuplicateProjectNameFailsValidation()
    {
        var wizard = new GrabberWizard(["Taken"]);

        var first = wizard.SubmitStart("Taken", "example.com/start");

        Assert.False(first.Succeeded);
        Assert.Equal(["A project named 'Taken' already exists."], first.Errors);
        Assert.Null(wizard.ProjectName);
        Assert.Null(wizard.StartPage);
        Assert.Equal(1, wizard.CurrentStep);
        Assert.False(wizard.Next().Succeeded);
        Assert.Equal(1, wizard.CurrentStep);

        Assert.True(wizard.SubmitStart("Fresh", "example.com/start").Succeeded);

        var again = wizard.SubmitStart(" taken ", "example.com/other");

        Assert.False(again.Succeeded);
        Assert.Equal(["A project named 'taken' already exists."], again.Errors);
        Assert.Equal("Fresh", wizard.ProjectName);
        Assert.Equal("http://example.com/start", wizard.StartPage);
    }

    [Fact]
    public void ImagesTemplateDisablesHtmlLinkConversion()
    {
        var wizard = new GrabberWizard();
        Assert.True(wizard.SubmitStart("Pictures", "photos.example/2024").Succeeded);
        Assert.True(wizard.Next().Succeeded);

        var saved = wizard.SubmitSave(
            GrabberSaveMode.ByCategory,
            convertLinks: true,
            overwriteExisting: false,
            template: " Images ");

        Assert.True(saved.Succeeded);
        Assert.Empty(saved.Errors);
        Assert.Equal(GrabberWizard.ImagesTemplate, wizard.Template);
        Assert.False(wizard.ConvertLinks);
        Assert.Equal(GrabberSaveMode.ByCategory, wizard.SaveMode);
        Assert.False(wizard.OverwriteExisting);

        Assert.True(wizard.Next().Succeeded);
        Assert.True(wizard.SubmitPages([], currentSiteDepth: 1, otherSitesDepth: 0).Succeeded);
        Assert.True(wizard.Next().Succeeded);
        Assert.True(wizard.SubmitFiles([], minimumFileBytes: null, maximumFileBytes: null).Succeeded);

        Assert.True(wizard.TryCreateProject(out var project));
        Assert.NotNull(project);
        Assert.Equal(GrabberWizard.ImagesTemplate, project.Template);
        Assert.False(project.ConvertLinks);
        Assert.Equal(GrabberRunState.WizardOpen, project.RunState);
        Assert.False(project.ExploreJavaScript);
    }

    [Fact]
    public void ImagesTemplateFillsCommonExtensionsWithoutChangingTheCatalog()
    {
        Assert.Equal(GrabberWizard.ImagesTemplate, ProjectTemplateCatalog.ImagesName);

        var wizard = new GrabberWizard();
        var images = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.ImagesName);
        wizard.UseTemplate(images);
        images.ChangeDepth(8, 2);

        Assert.Equal(ProjectTemplateCatalog.ImagesName, wizard.Template);
        Assert.False(wizard.ConvertLinks);
        Assert.Contains("*.jpg", wizard.FileFilters);
        Assert.Contains("*.png", wizard.FileFilters);
        Assert.Contains("*.gif", wizard.FileFilters);
        Assert.DoesNotContain(wizard.FileFilters, filter => filter.Contains("html", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(ProjectTemplateCatalog.LimitedCurrentSiteDepth, wizard.CurrentSiteDepth);
        Assert.Equal(0, wizard.OtherSitesDepth);
        Assert.Equal(ProjectTemplateCatalog.LimitedCurrentSiteDepth, ProjectTemplateCatalog.Load(ProjectTemplateCatalog.ImagesName).CurrentSiteDepth);

        var captured = wizard.CaptureTemplate(" Nightly pictures ");
        Assert.Equal("Nightly pictures", captured.Name);
        Assert.Equal(wizard.FileFilters, captured.FileFilters);
        Assert.False(captured.ConvertLinks);
        Assert.Equal(ProjectTemplateCatalog.LimitedCurrentSiteDepth, captured.CurrentSiteDepth);
    }

    [Theory]
    [InlineData(ProjectTemplateCatalog.AudioName)]
    [InlineData(ProjectTemplateCatalog.VideoName)]
    [InlineData(ProjectTemplateCatalog.ImagesName)]
    public void MediaTemplatesTurnOffHtmlLinkConversion(string name)
    {
        var wizard = WizardOnStep(2);

        var saved = wizard.SubmitSave(
            GrabberSaveMode.ByCategory,
            convertLinks: true,
            overwriteExisting: false,
            template: name);

        Assert.True(saved.Succeeded);
        Assert.False(wizard.ConvertLinks);
        Assert.Equal(name, wizard.Template);
    }

    [Fact]
    public void FullSiteTemplateDoesNotOverwriteDepthTheUserAlreadyChose()
    {
        var wizard = WizardOnStep(3);
        Assert.True(wizard.SubmitPages(["*"], currentSiteDepth: 4, otherSitesDepth: 2).Succeeded);

        wizard.UseTemplate(ProjectTemplateCatalog.Load(ProjectTemplateCatalog.FullSiteName));

        Assert.Equal(ProjectTemplateCatalog.FullSiteName, wizard.Template);
        Assert.True(wizard.ConvertLinks);
        Assert.Equal(4, wizard.CurrentSiteDepth);
        Assert.Equal(2, wizard.OtherSitesDepth);
        Assert.Contains(wizard.FileFilters, filter => filter.Contains("html", StringComparison.OrdinalIgnoreCase));

        var chosen = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.FullSiteName);
        chosen.ChangeDepth(1, 0);
        wizard.UseTemplate(chosen);

        Assert.Equal(1, wizard.CurrentSiteDepth);
        Assert.Equal(0, wizard.OtherSitesDepth);
        var catalog = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.FullSiteName);
        Assert.Null(catalog.CurrentSiteDepth);
        Assert.Null(catalog.OtherSitesDepth);
    }

    [Fact]
    public void GoingBackKeepsValidProjectNameAndStartAddress()
    {
        var wizard = new GrabberWizard();
        var started = wizard.SubmitStart(
            " Gallery ",
            " gallery.example/start ",
            login: new GrabberLogin("ada", "vault-1"),
            exitPages: ["gallery.example/logout"]);

        Assert.True(started.Succeeded);
        Assert.True(wizard.Next().Succeeded);
        Assert.Equal(2, wizard.CurrentStep);

        var editFromLaterStep = wizard.SubmitStart("Other", "other.example");
        Assert.False(editFromLaterStep.Succeeded);

        wizard.Back();

        Assert.Equal(1, wizard.CurrentStep);
        Assert.Equal("Gallery", wizard.ProjectName);
        Assert.Equal("http://gallery.example/start", wizard.StartPage);
        Assert.NotNull(wizard.Login);
        Assert.Equal("ada", wizard.Login.UserName);
        Assert.Equal("vault-1", wizard.Login.SecretRefId);
        Assert.Equal(["http://gallery.example/logout"], wizard.ExitPages);

        wizard.Back();
        Assert.Equal(1, wizard.CurrentStep);
        Assert.Equal("Gallery", wizard.ProjectName);
        Assert.Equal("http://gallery.example/start", wizard.StartPage);

        Assert.True(wizard.Next().Succeeded);
        Assert.True(wizard.SubmitSave(
            GrabberSaveMode.RelativeTree,
            convertLinks: true,
            overwriteExisting: false).Succeeded);
        Assert.True(wizard.Next().Succeeded);
        Assert.True(wizard.SubmitPages(["*/keep/*"], currentSiteDepth: 1, otherSitesDepth: 0).Succeeded);
        Assert.True(wizard.Next().Succeeded);
        Assert.True(wizard.SubmitFiles(["*.html"], minimumFileBytes: null, maximumFileBytes: null).Succeeded);

        Assert.True(wizard.TryCreateProject(out var project));
        Assert.NotNull(project);
        Assert.Equal("Gallery", project.Name);
        Assert.Equal("http://gallery.example/start", project.StartPage);
        Assert.Equal(["http://gallery.example/logout"], project.ExitPages);
        Assert.NotNull(project.Login);
        Assert.Equal("ada", project.Login.UserName);
        Assert.True(project.ConvertLinks);
    }

    [Fact]
    public void StepsThreeAndFourStoreFiltersDepthAndBounds()
    {
        var pages = new List<string> { "*/docs/*", "image*.jpg" };
        var files = new List<string> { "*.pdf", "*.zip" };
        var wizard = new GrabberWizard(id: Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"));

        Assert.True(wizard.SubmitStart("Mirror", "https://example.com/docs").Succeeded);
        Assert.True(wizard.Next().Succeeded);
        Assert.True(wizard.SubmitSave(GrabberSaveMode.RelativeTree, convertLinks: true, overwriteExisting: true).Succeeded);
        Assert.True(wizard.Next().Succeeded);

        Assert.True(wizard.SubmitPages(pages, currentSiteDepth: 2, otherSitesDepth: 0).Succeeded);
        pages.Clear();
        Assert.Equal(["*/docs/*", "image*.jpg"], wizard.PageFilters);
        Assert.Equal(2, wizard.CurrentSiteDepth);
        Assert.Equal(0, wizard.OtherSitesDepth);

        var negativeDepth = wizard.SubmitPages(["*"], currentSiteDepth: -1, otherSitesDepth: 0);
        Assert.False(negativeDepth.Succeeded);
        Assert.Equal(["*/docs/*", "image*.jpg"], wizard.PageFilters);
        Assert.Equal(2, wizard.CurrentSiteDepth);

        Assert.True(wizard.Next().Succeeded);
        Assert.True(wizard.SubmitFiles(files, minimumFileBytes: 32, maximumFileBytes: 2048).Succeeded);
        files[0] = "*.exe";
        Assert.Equal(["*.pdf", "*.zip"], wizard.FileFilters);
        Assert.Equal(32L, wizard.MinimumFileBytes);
        Assert.Equal(2048L, wizard.MaximumFileBytes);

        var reversedBounds = wizard.SubmitFiles(["*.pdf"], minimumFileBytes: 5000, maximumFileBytes: 10);
        Assert.False(reversedBounds.Succeeded);
        Assert.Equal(["*.pdf", "*.zip"], wizard.FileFilters);
        Assert.Equal(32L, wizard.MinimumFileBytes);
        Assert.Equal(2048L, wizard.MaximumFileBytes);

        Assert.True(wizard.TryCreateProject(out var project));
        Assert.NotNull(project);
        Assert.Equal(wizard.Id, project.Id);
        Assert.Equal(["*/docs/*", "image*.jpg"], project.PageFilters);
        Assert.Equal(["*.pdf", "*.zip"], project.FileFilters);
        Assert.Equal(2, project.CurrentSiteDepth);
        Assert.Equal(0, project.OtherSitesDepth);
        Assert.Equal(32L, project.MinimumFileBytes);
        Assert.Equal(2048L, project.MaximumFileBytes);
        Assert.True(project.ConvertLinks);
        Assert.True(project.OverwriteExisting);
        Assert.Equal(GrabberSaveMode.RelativeTree, project.SaveMode);
        Assert.Equal(GrabberRunState.WizardOpen, project.RunState);
        Assert.Null(project.Template);
        Assert.Equal("https://example.com/docs", project.StartPage);
    }

    [Theory]
    [InlineData(GrabberSaveMode.ByCategory)]
    [InlineData(GrabberSaveMode.SingleCategoryFolder)]
    [InlineData(GrabberSaveMode.RelativeTree)]
    public void StepTwoAcceptsEachSaveLayout(GrabberSaveMode saveMode)
    {
        var wizard = WizardOnStep(2);

        var result = wizard.SubmitSave(saveMode, convertLinks: false, overwriteExisting: true);

        Assert.True(result.Succeeded);
        Assert.Equal(saveMode, wizard.SaveMode);
        Assert.True(wizard.OverwriteExisting);
        Assert.False(wizard.ConvertLinks);
    }

    [Fact]
    public void UnknownSaveModeFailsValidation()
    {
        var wizard = WizardOnStep(2);
        Assert.True(wizard.SubmitSave(GrabberSaveMode.SingleCategoryFolder, convertLinks: false, overwriteExisting: false).Succeeded);

        var rejected = wizard.SubmitSave((GrabberSaveMode)99, convertLinks: true, overwriteExisting: true);

        Assert.False(rejected.Succeeded);
        Assert.Equal(["Save mode is not defined."], rejected.Errors);
        Assert.Equal(GrabberSaveMode.SingleCategoryFolder, wizard.SaveMode);
        Assert.False(wizard.ConvertLinks);
        Assert.False(wizard.OverwriteExisting);
    }

    [Fact]
    public void ReopenReturnsTheLastSetupStepWithoutContactingTheStartPage()
    {
        var project = new GrabberProject(
            Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            "Docs",
            "Notes",
            "https://example.com/start",
            ["https://example.com/logout"],
            GrabberSaveMode.RelativeTree,
            convertLinks: true,
            overwriteExisting: false,
            ["*/docs/*"],
            ["*.pdf"],
            currentSiteDepth: 2,
            otherSitesDepth: 1,
            login: new GrabberLogin("ada", "vault-1"),
            template: "custom",
            startAt: null,
            stopAt: null,
            runState: GrabberRunState.Closed,
            minimumFileBytes: 10,
            maximumFileBytes: 20);

        var wizard = GrabberWizard.Reopen(project, [project.Name, "Taken"]);

        Assert.Equal(GrabberWizard.StepCount, wizard.CurrentStep);
        Assert.Equal(GrabberWizard.StepCount, wizard.ValidatedThrough);
        Assert.Equal(project.Id, wizard.Id);
        Assert.Equal("Docs", wizard.ProjectName);
        Assert.Equal("Notes", wizard.Description);
        Assert.Equal("https://example.com/start", wizard.StartPage);
        Assert.NotNull(wizard.Login);
        Assert.Equal("ada", wizard.Login.UserName);
        Assert.Equal("vault-1", wizard.Login.SecretRefId);
        Assert.Equal(["https://example.com/logout"], wizard.ExitPages);
        Assert.Equal("custom", wizard.Template);
        Assert.Equal(GrabberSaveMode.RelativeTree, wizard.SaveMode);
        Assert.True(wizard.ConvertLinks);
        Assert.False(wizard.OverwriteExisting);
        Assert.Equal(["*/docs/*"], wizard.PageFilters);
        Assert.Equal(["*.pdf"], wizard.FileFilters);
        Assert.Equal(2, wizard.CurrentSiteDepth);
        Assert.Equal(1, wizard.OtherSitesDepth);
        Assert.Equal(10L, wizard.MinimumFileBytes);
        Assert.Equal(20L, wizard.MaximumFileBytes);
        Assert.False(wizard.ExploreJavaScript);

        wizard.Back();
        wizard.Back();
        wizard.Back();
        Assert.Equal(1, wizard.CurrentStep);
        Assert.True(wizard.SubmitStart(
            project.Name,
            project.StartPage,
            project.Login,
            project.ExitPages,
            project.Description).Succeeded);
        Assert.False(wizard.SubmitStart("Taken", project.StartPage).Succeeded);
    }

    [Fact]
    public void ApplyingATemplateLeavesJavaScriptOff()
    {
        foreach (var template in ProjectTemplateCatalog.BuiltIn)
        {
            var wizard = new GrabberWizard();
            wizard.UseTemplate(template);

            Assert.False(template.ExploreJavaScript);
            Assert.False(wizard.ExploreJavaScript);
            Assert.False(wizard.CaptureTemplate("saved copy").ExploreJavaScript);
        }
    }

    [Fact]
    public void ReopenKeepsJavaScriptWhenTheProjectTurnedItOn()
    {
        var project = new GrabberProject(
            Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            "Docs",
            "Notes",
            "https://example.com/start",
            [],
            GrabberSaveMode.ByCategory,
            convertLinks: false,
            overwriteExisting: false,
            [],
            [],
            currentSiteDepth: 1,
            otherSitesDepth: 0,
            exploreJavaScript: true);

        var wizard = GrabberWizard.Reopen(project);
        wizard.UseTemplate(ProjectTemplateCatalog.Load(ProjectTemplateCatalog.ImagesName));

        Assert.True(wizard.ExploreJavaScript);
        Assert.False(ProjectTemplateCatalog.Load(ProjectTemplateCatalog.ImagesName).ExploreJavaScript);
        Assert.True(wizard.TryCreateProject(out var created));
        Assert.NotNull(created);
        Assert.True(created.ExploreJavaScript);
    }

    private static GrabberWizard WizardOnStep(int step)
    {
        var wizard = new GrabberWizard();
        if (step == 1)
        {
            return wizard;
        }

        Assert.True(wizard.SubmitStart("Gallery", "example.com/start").Succeeded);
        Assert.True(wizard.Next().Succeeded);
        if (step == 2)
        {
            return wizard;
        }

        Assert.True(wizard.SubmitSave(GrabberSaveMode.ByCategory, convertLinks: true, overwriteExisting: false).Succeeded);
        Assert.True(wizard.Next().Succeeded);
        if (step == 3)
        {
            return wizard;
        }

        Assert.True(wizard.SubmitPages(["*"], currentSiteDepth: 1, otherSitesDepth: 0).Succeeded);
        Assert.True(wizard.Next().Succeeded);
        return wizard;
    }
}
