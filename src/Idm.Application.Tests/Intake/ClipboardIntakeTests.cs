using Idm.Application.Intake;
using Idm.Domain.Intake;
using Xunit;

namespace Idm.Application.Tests.Intake;

public class ClipboardIntakeTests
{
    [Fact]
    public void ZipAddressWithZipExtensionReturnsAClipboardIntent()
    {
        var intent = ClipboardIntake.Read("https://example.com/a.zip", ["zip"]);

        Assert.NotNull(intent);
        Assert.Equal("https://example.com/a.zip", intent.Url);
        Assert.Equal(IntentSource.Clipboard, intent.Source);
    }

    [Theory]
    [InlineData("plain text", "zip")]
    [InlineData("https://example.com/a.pdf", "zip")]
    [InlineData("https://example.com/a.zip", "pdf")]
    public void PlainTextOrAnUnwatchedExtensionReturnsNothing(string text, string extension)
    {
        Assert.Null(ClipboardIntake.Read(text, [extension]));
    }

    [Fact]
    public void EmptyCaptureListTurnsTheDecisionOff()
    {
        Assert.Null(ClipboardIntake.Read("https://example.com/a.zip", []));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("file:///C:/temp/a.zip")]
    [InlineData("javascript:alert(1)")]
    [InlineData("notes.zip")]
    [InlineData("https://example.com/folder")]
    public void TextWithoutASupportedWatchedAddressReturnsNothing(string? text)
    {
        Assert.Null(ClipboardIntake.Read(text, ["zip"]));
    }

    [Fact]
    public void ExtensionMatchIgnoresCaseQueryAndALeadingDot()
    {
        var intent = ClipboardIntake.Read("  https://example.com/Archive.ZIP?name=notes.pdf  ", [".Zip"]);

        Assert.NotNull(intent);
        Assert.Equal("https://example.com/Archive.ZIP?name=notes.pdf", intent.Url);
        Assert.Equal(IntentSource.Clipboard, intent.Source);
    }

    [Theory]
    [InlineData("http://example.com/a.zip")]
    [InlineData("ftp://files.example/a.zip")]
    [InlineData("mms://media.example/clip.wmv")]
    public void SupportedSchemesPassWhenTheExtensionIsWatched(string text)
    {
        var extension = text.EndsWith(".wmv", StringComparison.Ordinal) ? "wmv" : "zip";
        var intent = ClipboardIntake.Read(text, [extension]);

        Assert.NotNull(intent);
        Assert.Equal(text, intent.Url);
        Assert.Equal(IntentSource.Clipboard, intent.Source);
    }

    [Fact]
    public void NullExtensionListIsRejected()
    {
        Assert.Throws<ArgumentNullException>(() => ClipboardIntake.Read("https://example.com/a.zip", null!));
    }
}
