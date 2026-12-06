using Idm.Domain.Grabber;
using Idm.Domain.Settings;
using Xunit;

namespace Idm.Domain.Tests.Grabber;

public class ProjectTemplateTests
{
    [Fact]
    public void ImagesTemplateSetsCommonExtensionsAndOmitsHtml()
    {
        var images = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.ImagesName);

        Assert.Equal(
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
            ],
            images.FileFilters);
        Assert.DoesNotContain(images.FileFilters, NamesHtml);
        Assert.DoesNotContain(images.PageFilters, NamesHtml);
        Assert.False(images.ConvertLinks);
        Assert.False(images.RequiresExplicitDepth);
        Assert.False(images.ExploreJavaScript);
        Assert.Equal(ProjectTemplateCatalog.LimitedCurrentSiteDepth, images.CurrentSiteDepth);
        Assert.Equal(0, images.OtherSitesDepth);
    }

    [Fact]
    public void LoadingATemplateThenChangingDepthLeavesTheCatalogUnchanged()
    {
        var loaded = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.ImagesName);
        var again = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.ImagesName);
        Assert.NotSame(loaded, again);

        var depthBefore = loaded.CurrentSiteDepth;
        var otherBefore = loaded.OtherSitesDepth;
        loaded.ChangeDepth(depthBefore!.Value + 7, otherBefore!.Value + 3);

        Assert.Equal(depthBefore + 7, loaded.CurrentSiteDepth);
        Assert.Equal(otherBefore + 3, loaded.OtherSitesDepth);

        var catalog = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.ImagesName);
        Assert.Equal(depthBefore, catalog.CurrentSiteDepth);
        Assert.Equal(otherBefore, catalog.OtherSitesDepth);
        Assert.Equal(loaded.FileFilters, catalog.FileFilters);
        Assert.NotSame(loaded.FileFilters, catalog.FileFilters);
        Assert.DoesNotContain(catalog.FileFilters, NamesHtml);

        var listed = Assert.Single(
            ProjectTemplateCatalog.BuiltIn,
            template => template.Name == ProjectTemplateCatalog.ImagesName);
        listed.ChangeDepth(0, 5);

        var afterListMutation = Assert.Single(
            ProjectTemplateCatalog.BuiltIn,
            template => template.Name == ProjectTemplateCatalog.ImagesName);
        Assert.Equal(depthBefore, afterListMutation.CurrentSiteDepth);
        Assert.Equal(otherBefore, afterListMutation.OtherSitesDepth);
    }

    [Fact]
    public void MediaTemplatesLimitCurrentSiteAndLeaveOtherSitesAtZero()
    {
        Assert.Equal(
            [
                ProjectTemplateCatalog.ImagesName,
                ProjectTemplateCatalog.AudioName,
                ProjectTemplateCatalog.VideoName,
                ProjectTemplateCatalog.FullSiteName,
            ],
            ProjectTemplateCatalog.BuiltIn.Select(template => template.Name).ToArray());

        var audio = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.AudioName);
        Assert.Contains("*.mp3", audio.FileFilters);
        Assert.DoesNotContain(audio.FileFilters, NamesHtml);
        Assert.Equal(ProjectTemplateCatalog.LimitedCurrentSiteDepth, audio.CurrentSiteDepth);
        Assert.Equal(0, audio.OtherSitesDepth);
        Assert.False(audio.ConvertLinks);

        var video = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.VideoName);
        Assert.Contains("*.mp4", video.FileFilters);
        Assert.DoesNotContain(video.FileFilters, NamesHtml);
        Assert.Equal(ProjectTemplateCatalog.LimitedCurrentSiteDepth, video.CurrentSiteDepth);
        Assert.Equal(0, video.OtherSitesDepth);
        Assert.False(video.ConvertLinks);
    }

    [Fact]
    public void FullSiteTemplateLeavesDepthUnsetUntilTheUserChooses()
    {
        var site = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.FullSiteName);

        Assert.True(site.RequiresExplicitDepth);
        Assert.True(site.ConvertLinks);
        Assert.Null(site.CurrentSiteDepth);
        Assert.Null(site.OtherSitesDepth);
        Assert.Contains(site.FileFilters, NamesHtml);

        site.ChangeDepth(6, 2);

        Assert.Equal(6, site.CurrentSiteDepth);
        Assert.Equal(2, site.OtherSitesDepth);
        var catalog = ProjectTemplateCatalog.Load(ProjectTemplateCatalog.FullSiteName);
        Assert.Null(catalog.CurrentSiteDepth);
        Assert.Null(catalog.OtherSitesDepth);
    }

    [Fact]
    public void WithUserTemplateStoresANamedCopy()
    {
        var template = new ProjectTemplate(
            " Holiday photos ",
            ["*/gallery/*"],
            ["*.jpg", "*.png"],
            currentSiteDepth: 2,
            otherSitesDepth: 0,
            convertLinks: false);
        var settings = new AppSettings([], [], [], quota: null, AppTheme.Light, silentMode: false)
            .WithUserTemplate(template);

        template.ChangeDepth(9, 4);

        var stored = Assert.Single(settings.UserTemplates);
        Assert.Equal("Holiday photos", stored.Name);
        Assert.Equal(["*/gallery/*"], stored.PageFilters);
        Assert.Equal(["*.jpg", "*.png"], stored.FileFilters);
        Assert.Equal(2, stored.CurrentSiteDepth);
        Assert.Equal(0, stored.OtherSitesDepth);
        Assert.False(stored.ConvertLinks);

        var replaced = settings.WithUserTemplate(new ProjectTemplate(
            "holiday photos",
            ["*/gallery/*"],
            ["*.gif"],
            currentSiteDepth: 3,
            otherSitesDepth: 0,
            convertLinks: false));
        var only = Assert.Single(replaced.UserTemplates);
        Assert.Equal("holiday photos", only.Name);
        Assert.Equal(3, only.CurrentSiteDepth);
        Assert.Equal(["*.gif"], only.FileFilters);
        Assert.Equal(2, stored.CurrentSiteDepth);
    }

    [Fact]
    public void TemplatesLeaveJavaScriptOff()
    {
        Assert.All(ProjectTemplateCatalog.BuiltIn, template => Assert.False(template.ExploreJavaScript));

        var custom = new ProjectTemplate(
            " Holiday photos ",
            ["*/gallery/*"],
            ["*.jpg"],
            currentSiteDepth: 1,
            otherSitesDepth: 0,
            convertLinks: false);
        Assert.False(custom.ExploreJavaScript);
        Assert.False(custom.Copy().ExploreJavaScript);
    }

    private static bool NamesHtml(string filter)
        => filter.Contains("html", StringComparison.OrdinalIgnoreCase)
            || filter.Contains(".htm", StringComparison.OrdinalIgnoreCase)
            || filter.Equals("htm", StringComparison.OrdinalIgnoreCase);
}
