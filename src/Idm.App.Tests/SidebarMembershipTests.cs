using Idm.App.ViewModels;
using Idm.Domain.Downloads;
using Xunit;

namespace Idm.App.Tests;

public sealed class SidebarMembershipTests
{
    private static readonly Guid Documents = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Music = Guid.Parse("10000000-0000-0000-0000-000000000002");
    private static readonly Guid MainQueue = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly Guid NightQueue = Guid.Parse("20000000-0000-0000-0000-000000000002");

    [Fact]
    public void CountsMatchTheJobsThatBelongToEachNode()
    {
        var jobs = new SidebarJob[]
        {
            new(Documents, MainQueue, DownloadState.Downloading),
            new(Documents, MainQueue, DownloadState.Completed),
            new(Music, NightQueue, DownloadState.Paused),
            new(null, null, DownloadState.Failed),
        };

        Assert.Equal(4, SidebarMembership.Count(TreeNodeKind.All, null, jobs));
        Assert.Equal(2, SidebarMembership.Count(TreeNodeKind.Category, Documents, jobs));
        Assert.Equal(1, SidebarMembership.Count(TreeNodeKind.Category, Music, jobs));
        Assert.Equal(0, SidebarMembership.Count(TreeNodeKind.Category, Guid.NewGuid(), jobs));
        Assert.Equal(3, SidebarMembership.Count(TreeNodeKind.Unfinished, null, jobs));
        Assert.Equal(1, SidebarMembership.Count(TreeNodeKind.Finished, null, jobs));
        Assert.Equal(2, SidebarMembership.Count(TreeNodeKind.Queue, MainQueue, jobs));
        Assert.Equal(1, SidebarMembership.Count(TreeNodeKind.Queue, NightQueue, jobs));
        Assert.Equal(0, SidebarMembership.Count(TreeNodeKind.GrabberProjects, null, jobs));
        Assert.Equal(0, SidebarMembership.Count(TreeNodeKind.GrabberProject, Guid.NewGuid(), jobs));
    }

    [Fact]
    public void CategorySelectionHidesJobsFromOtherCategories()
    {
        var document = new SidebarJob(Documents, MainQueue, DownloadState.Queued);
        var song = new SidebarJob(Music, MainQueue, DownloadState.Queued);
        var unfinished = new SidebarJob(null, NightQueue, DownloadState.Downloading);
        var finished = new SidebarJob(Documents, MainQueue, DownloadState.Completed);

        Assert.True(SidebarMembership.Visible(TreeNodeKind.Category, Documents, document));
        Assert.False(SidebarMembership.Visible(TreeNodeKind.Category, Documents, song));
        Assert.False(SidebarMembership.Visible(TreeNodeKind.Category, Documents, unfinished));
        Assert.True(SidebarMembership.Visible(TreeNodeKind.Category, Documents, finished));

        Assert.True(SidebarMembership.Visible(TreeNodeKind.Unfinished, null, document));
        Assert.False(SidebarMembership.Visible(TreeNodeKind.Unfinished, null, finished));
        Assert.True(SidebarMembership.Visible(TreeNodeKind.Finished, null, finished));
        Assert.False(SidebarMembership.Visible(TreeNodeKind.Finished, null, song));

        Assert.True(SidebarMembership.Visible(TreeNodeKind.Queue, NightQueue, unfinished));
        Assert.False(SidebarMembership.Visible(TreeNodeKind.Queue, NightQueue, document));
        Assert.True(SidebarMembership.Visible(TreeNodeKind.All, null, song));
        Assert.True(SidebarMembership.Visible(TreeNodeKind.GrabberProjects, null, song));
    }

    [Fact]
    public void QueueClockUsesTheQueueStartAndNotASampleHour()
    {
        var morning = new DateTimeOffset(2026, 12, 4, 7, 0, 0, TimeSpan.Zero);
        var twoAm = new DateTimeOffset(2026, 12, 4, 2, 0, 0, TimeSpan.Zero);
        var afternoon = new DateTimeOffset(2026, 12, 4, 14, 5, 0, TimeSpan.Zero);

        var active = QueueScheduleText.Describe(startAt: null, jobCount: 2);
        var scheduled = QueueScheduleText.Describe(morning, jobCount: 1);
        var atTwo = QueueScheduleText.Describe(twoAm, jobCount: 4);

        Assert.Equal("نشطة • 2 ملف الآن", active);
        Assert.DoesNotContain("02:00", active, StringComparison.Ordinal);
        Assert.Equal("مجدولة 07:00 ص", scheduled);
        Assert.DoesNotContain("02:00", scheduled, StringComparison.Ordinal);
        Assert.Equal("مجدولة 02:00 ص", atTwo);
        Assert.Equal("02:05 م", QueueScheduleText.Clock(afternoon));
        Assert.Equal("12:00 ص", QueueScheduleText.Clock(new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal("12:00 م", QueueScheduleText.Clock(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void CategoryGlyphFollowsExtensions()
    {
        Assert.Equal(CategoryGlyph.Package, CategoryGlyph.ForExtensions(["zip"]));
        Assert.Equal(CategoryGlyph.Document, CategoryGlyph.ForExtensions(["pdf"]));
        Assert.Equal(CategoryGlyph.Music, CategoryGlyph.ForExtensions(["mp3"]));
        Assert.Equal(CategoryGlyph.Program, CategoryGlyph.ForExtensions(["exe"]));
        Assert.Equal(CategoryGlyph.Video, CategoryGlyph.ForExtensions(["mkv"]));
        Assert.Equal(CategoryGlyph.Folder, CategoryGlyph.ForExtensions([]));
        Assert.Equal(CategoryGlyph.Folder, CategoryGlyph.ForExtensions(null));
    }
}
