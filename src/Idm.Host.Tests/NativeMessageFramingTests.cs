using System.Buffers.Binary;
using System.Text;
using Xunit;

namespace Idm.Host.Tests;

public class NativeMessageFramingTests
{
    [Fact]
    public void ReadKnownLengthReturnsFields()
    {
        const string json = """{"url":"https://example.com/a.bin","source":"BrowserClick","suggestedFileName":"a.bin"}""";
        var body = Encoding.UTF8.GetBytes(json);
        var knownLength = body.Length;
        var frame = new byte[4 + knownLength + 9];
        BinaryPrimitives.WriteInt32LittleEndian(frame, knownLength);
        body.CopyTo(frame, 4);
        Array.Fill(frame, (byte)0xFF, 4 + knownLength, 9);

        using var input = new MemoryStream(frame, writable: false);
        var read = NativeMessageFraming.Read(input);

        Assert.True(read.Succeeded, read.Error);
        var message = read.Message;
        Assert.NotNull(message);
        Assert.Equal(knownLength, message.Length);
        Assert.Equal(4 + knownLength, input.Position);
        Assert.Equal("https://example.com/a.bin", message.Fields["url"]);
        Assert.Equal("BrowserClick", message.Fields["source"]);
        Assert.Equal("a.bin", message.Fields["suggestedFileName"]);
        Assert.Equal(3, message.Fields.Count);
    }
}
