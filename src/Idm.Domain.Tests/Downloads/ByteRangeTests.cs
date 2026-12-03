using Idm.Domain.Downloads;
using Xunit;

namespace Idm.Domain.Tests.Downloads;

public class ByteRangeTests
{
    [Fact]
    public void EndLessThanStartThrows()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => new ByteRange(8, 7));

        Assert.Equal("end", exception.ParamName);
    }

    [Fact]
    public void EndEqualToStartDoesNotThrow()
    {
        var exception = Record.Exception(() => new ByteRange(8, 8));
        var range = new ByteRange(8, 8);

        Assert.Null(exception);
        Assert.Equal(8, range.Start);
        Assert.Equal(8, range.End);
    }
}
