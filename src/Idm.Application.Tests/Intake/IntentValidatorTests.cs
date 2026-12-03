using Idm.Application.Intake;
using Idm.Domain.Intake;
using Xunit;

namespace Idm.Application.Tests.Intake;

public class IntentValidatorTests
{
    [Theory]
    [InlineData("https://example.com/a.bin")]
    [InlineData("http://example.com/a.bin")]
    [InlineData("HTTP://example.com/a.bin")]
    [InlineData("ftp://files.example/a.zip")]
    [InlineData("FTP://files.example/a.zip")]
    [InlineData("mms://media.example/clip")]
    [InlineData("MMS://media.example/clip")]
    public void ValidateAcceptsHttpHttpsFtpAndMms(string url)
    {
        var result = Validate(url);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Empty(result.Errors);
        var accepted = result.Intent;
        Assert.NotNull(accepted);
        Assert.Equal(url, accepted.Url);
    }

    [Fact]
    public void ValidateAcceptsFtpAddressWithoutMentioningPasv()
    {
        const string url = "ftp://files.example/incoming/payload.bin";
        var result = Validate(url);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Empty(result.Errors);
        var accepted = result.Intent;
        Assert.NotNull(accepted);
        Assert.Equal(url, accepted.Url);

        var resultText = string.Concat(result, "\n", string.Join("\n", result.Errors));
        Assert.DoesNotContain("PASV", resultText, StringComparison.Ordinal);
        Assert.All(result.Errors, error => Assert.DoesNotContain("PASV", error, StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateTrimsSurroundingWhitespaceBeforeAccepting()
    {
        const string padded = "  ftp://files.example/a.zip  ";
        var intent = new DownloadIntent(
            padded,
            IntentSource.Manual,
            cookieHeader: "session=keep");

        var result = IntentValidator.Validate(intent);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Empty(result.Errors);
        Assert.Equal(padded, intent.Url);

        var accepted = result.Intent;
        Assert.NotNull(accepted);
        Assert.Equal("ftp://files.example/a.zip", accepted.Url);
        Assert.Equal(IntentSource.Manual, accepted.Source);
        Assert.Equal("session=keep", accepted.CookieHeader);
        Assert.DoesNotContain("session=keep", accepted.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("javascript:alert(1)", "javascript", true)]
    [InlineData("JavaScript:alert(1)", "javascript", true)]
    [InlineData("data:text/plain,hi", "data", true)]
    [InlineData("file:///C:/a.bin", "file", true)]
    [InlineData("file://server/share/a.bin", "file", false)]
    [InlineData("mailto:user@example.com", "mailto", false)]
    public void ValidateRejectsSchemesOutsideTheContract(string url, string scheme, bool emptyHost)
    {
        var result = Validate(url);

        Assert.False(result.Succeeded);
        Assert.Null(result.Intent);
        if (emptyHost)
        {
            Assert.Equal<string>(
                [
                    $"Scheme '{scheme}' is not an accepted download scheme.",
                    "The address host is empty.",
                ],
                result.Errors);
            return;
        }

        var error = Assert.Single(result.Errors);
        Assert.Equal($"Scheme '{scheme}' is not an accepted download scheme.", error);
    }

    [Theory]
    [InlineData("https:///no-host")]
    [InlineData("ftp:///a.zip")]
    [InlineData("mms:///clip")]
    public void ValidateRejectsEmptyHost(string url)
    {
        var result = Validate(url);

        Assert.False(result.Succeeded);
        Assert.Null(result.Intent);
        var error = Assert.Single(result.Errors);
        Assert.Equal("The address host is empty.", error);
    }

    [Theory]
    [InlineData("/relative/path")]
    [InlineData("example.com/a.bin")]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateRejectsRelativeAddresses(string url)
    {
        var result = Validate(url);

        Assert.False(result.Succeeded);
        Assert.Null(result.Intent);
        var error = Assert.Single(result.Errors);
        Assert.Equal("The address is not absolute.", error);
    }

    [Fact]
    public void ValidateRejectsMalformedAbsoluteAddressWithoutThrowing()
    {
        var result = Validate("https://ex ample.com/a.bin");

        Assert.False(result.Succeeded);
        Assert.Null(result.Intent);
        var error = Assert.Single(result.Errors);
        Assert.Equal("The address is not a valid absolute URL.", error);
    }

    private static IntentValidationResult Validate(string url)
    {
        return IntentValidator.Validate(new DownloadIntent(url, IntentSource.Manual));
    }
}
