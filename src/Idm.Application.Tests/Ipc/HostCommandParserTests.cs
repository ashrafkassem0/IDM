using Idm.Application.Ipc;
using Xunit;

namespace Idm.Application.Tests.Ipc;

public class HostCommandParserTests
{
    [Fact]
    public void ParseAcceptsPingJson()
    {
        var result = HostCommandParser.Parse("""{"type":"Ping"}""");

        Assert.True(result.Succeeded, result.Error);
        var command = Assert.IsType<Ping>(result.Command);
        Assert.Equal(Ping.TypeName, command.Type);
    }

    [Fact]
    public void ParseRejectsJsonObjectWithoutTypeField()
    {
        var result = HostCommandParser.Parse("""{"url":"https://example.com/file"}""");

        Assert.False(result.Succeeded);
        Assert.Null(result.Command);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void ParseUnknownTypeIsAFailedResult()
    {
        var result = HostCommandParser.Parse("""{"type":"DeleteEverything"}""");

        Assert.False(result.Succeeded);
        Assert.Null(result.Command);
    }

    [Fact]
    public void ParseMalformedJsonIsAFailedResult()
    {
        var result = HostCommandParser.Parse("{");

        Assert.False(result.Succeeded);
        Assert.Null(result.Command);
    }

    [Fact]
    public void ParseAddDownloadReadsTheUrl()
    {
        var result = HostCommandParser.Parse("""{"type":"AddDownload","url":"https://example.com/a.bin"}""");

        var command = Assert.IsType<AddDownload>(result.Command);
        Assert.Equal("https://example.com/a.bin", command.Url);
        Assert.Equal(AddDownload.TypeName, command.Type);
    }

    [Fact]
    public void ParseStartQueueReadsTheQueueName()
    {
        var result = HostCommandParser.Parse("""{"type":"StartQueue","queueName":"Nightly"}""");

        var command = Assert.IsType<StartQueue>(result.Command);
        Assert.Equal("Nightly", command.QueueName);
        Assert.Equal(StartQueue.TypeName, command.Type);
    }
}
