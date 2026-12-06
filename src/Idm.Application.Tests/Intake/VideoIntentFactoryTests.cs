using Idm.Application.Intake;
using Idm.Domain.Intake;
using Xunit;

namespace Idm.Application.Tests.Intake;

public class VideoIntentFactoryTests
{
    private const string MediaAddress = "https://cdn.example/high.mp4";

    private const string PageAddress = "https://example.com/watch";

    [Fact]
    public void PageAddressIsTheReferrerAndMediaAddressIsTheUrl()
    {
        var intent = VideoIntentFactory.Create(MediaAddress, PageAddress, pageTitle: "Lecture 3");

        Assert.Equal(MediaAddress, intent.Url);
        Assert.Equal(PageAddress, intent.Referrer);
        Assert.NotEqual(intent.Referrer, intent.Url);
        Assert.Equal("Lecture 3", intent.SuggestedFileName);
    }

    [Fact]
    public void SourceIsVideoPanel()
    {
        var intent = VideoIntentFactory.Create(
            "  " + MediaAddress + "  ",
            "  " + PageAddress + "  ");

        Assert.Equal(IntentSource.VideoPanel, intent.Source);
        Assert.Equal(MediaAddress, intent.Url);
        Assert.Equal(PageAddress, intent.Referrer);
        Assert.Null(intent.SuggestedFileName);
        Assert.Null(intent.CookieHeader);
    }

    [Fact]
    public void PageTitleIsTheSuggestedNameWhenTheServerSentNone()
    {
        var missing = VideoIntentFactory.Create(MediaAddress, PageAddress, serverFileName: null, pageTitle: "Lecture 3");
        var blank = VideoIntentFactory.Create(MediaAddress, PageAddress, serverFileName: "   ", pageTitle: "  Lecture 3  ");

        Assert.Equal("Lecture 3", missing.SuggestedFileName);
        Assert.Equal("Lecture 3", blank.SuggestedFileName);
        Assert.Equal(MediaAddress, missing.Url);
        Assert.Equal(PageAddress, missing.Referrer);
        Assert.Equal(IntentSource.VideoPanel, missing.Source);
    }

    [Fact]
    public void ServerFileNameIsTheSuggestedNameWhenTheServerSentOne()
    {
        var intent = VideoIntentFactory.Create(
            MediaAddress,
            PageAddress,
            serverFileName: " clip.mp4 ",
            pageTitle: "Lecture 3");

        Assert.Equal("clip.mp4", intent.SuggestedFileName);
        Assert.Equal(MediaAddress, intent.Url);
        Assert.Equal(PageAddress, intent.Referrer);
        Assert.Equal(IntentSource.VideoPanel, intent.Source);
    }
}
