using Idm.Domain.Intake;
using Xunit;

namespace Idm.Cli.Tests;

public class CommandLineParserTests
{
    private const string Example =
        "/n /d \"https://www.internetdownloadmanager.com/path/FileName.zip\" /p \"D:\\Downloads\" /f \"FileName.zip\"";

    [Fact]
    public void FullExampleFillsThePathAndTheFileName()
    {
        AssertPathAndFileName(CommandLineParser.Parse(Example));
        AssertPathAndFileName(CommandLineParser.Parse(
            "/n",
            "/d",
            "https://www.internetdownloadmanager.com/path/FileName.zip",
            "/p",
            @"D:\Downloads",
            "/f",
            "FileName.zip"));
    }

    [Fact]
    public void SilentSwitchWithoutDownloadIsAnError()
    {
        var result = CommandLineParser.Parse("/n");

        Assert.False(result.Succeeded);
        Assert.Null(result.Command);
        Assert.Contains("/n works only together with /d.", result.Errors);
    }

    [Fact]
    public void StartSwitchAloneIsAStartQueueCommand()
    {
        var result = CommandLineParser.Parse("/s");

        Assert.True(result.Succeeded, string.Join(" ", result.Errors));
        Assert.IsType<StartQueueCommand>(result.Command);
        Assert.Empty(result.Errors);
    }

    [Theory]
    [InlineData("/a")]
    [InlineData("/h")]
    [InlineData("/q")]
    [InlineData("/f FileName.zip")]
    [InlineData("/p D:\\Downloads")]
    public void ModifierWithoutDownloadIsAnError(string command)
    {
        var result = CommandLineParser.Parse(command);

        Assert.False(result.Succeeded);
        Assert.Null(result.Command);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void AddSwitchWithDownloadRequestsQueued()
    {
        var result = CommandLineParser.Parse(
            "/n",
            "/a",
            "/d",
            "https://www.internetdownloadmanager.com/path/FileName.zip");

        var command = Assert.IsType<DownloadCommand>(result.Command);
        Assert.True(command.RequestsQueued);
        Assert.True(command.Silent);
        Assert.False(command.ExitAfterSuccess);
        Assert.False(command.HangUpAfterSuccess);
        Assert.Equal(IntentSource.CommandLine, command.Intent.Source);
    }

    [Fact]
    public void ExitAndHangUpFlagsAreRecordedOnTheCommand()
    {
        var result = CommandLineParser.Parse(
            "/d",
            "https://www.internetdownloadmanager.com/path/FileName.zip",
            "/q",
            "/h");

        var command = Assert.IsType<DownloadCommand>(result.Command);
        Assert.True(command.ExitAfterSuccess);
        Assert.True(command.HangUpAfterSuccess);
        Assert.False(command.RequestsQueued);
        Assert.Equal("https://www.internetdownloadmanager.com/path/FileName.zip", command.Url);
        Assert.Equal(command.Url, command.Intent.Url);
    }

    [Fact]
    public void UnknownSwitchIsAnError()
    {
        var result = CommandLineParser.Parse("/x");

        Assert.False(result.Succeeded);
        Assert.Null(result.Command);
        Assert.Contains("Unknown switch /x.", result.Errors);
    }

    [Fact]
    public void AddressWithoutSchemeIsAnError()
    {
        var result = CommandLineParser.Parse("/d", "www.internetdownloadmanager.com/path/FileName.zip");

        Assert.False(result.Succeeded);
        Assert.Null(result.Command);
        Assert.Contains("The address is not absolute.", result.Errors);
    }

    [Fact]
    public void StartSwitchCombinedWithDownloadIsAnError()
    {
        var result = CommandLineParser.Parse("/s", "/d", "https://example.com/a.bin");

        Assert.False(result.Succeeded);
        Assert.Null(result.Command);
    }

    private static void AssertPathAndFileName(CommandLineParseResult result)
    {
        Assert.True(result.Succeeded, string.Join(" ", result.Errors));
        var command = Assert.IsType<DownloadCommand>(result.Command);
        Assert.Equal(@"D:\Downloads", command.LocalPath);
        Assert.Equal("FileName.zip", command.LocalFileName);
        Assert.Equal("https://www.internetdownloadmanager.com/path/FileName.zip", command.Url);
        Assert.Equal(command.Url, command.Intent.Url);
        Assert.Equal(IntentSource.CommandLine, command.Intent.Source);
        Assert.Equal("FileName.zip", command.Intent.SuggestedFileName);
        Assert.True(command.Silent);
        Assert.False(command.RequestsQueued);
        Assert.False(command.ExitAfterSuccess);
        Assert.False(command.HangUpAfterSuccess);
        Assert.Null(command.Intent.Referrer);
        Assert.Null(command.Intent.CookieHeader);
    }
}
