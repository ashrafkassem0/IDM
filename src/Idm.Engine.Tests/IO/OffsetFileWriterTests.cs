using Idm.Engine.IO;
using Xunit;

namespace Idm.Engine.Tests.IO;

public class OffsetFileWriterTests
{
    [Fact]
    public async Task KnownLength_WritesPatternAtMiddleOffset()
    {
        var path = Path.GetTempFileName();
        try
        {
            const long totalLength = 64;
            const int offset = 24;
            var pattern = new byte[] { 0xA5, 0x5A, 0x3C, 0xC3, 0x11, 0xEE };

            using var writer = new OffsetFileWriter(path, totalLength);
            await writer.WriteAsync(offset, pattern, CancellationToken.None);
            await writer.FlushAsync(CancellationToken.None);

            using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Assert.Equal(totalLength, reader.Length);

            reader.Position = offset;
            var actual = new byte[pattern.Length];
            reader.ReadExactly(actual);
            Assert.Equal(pattern, actual);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task UnknownLength_FlushMakesWrittenLengthVisible()
    {
        var path = Path.GetTempFileName();
        try
        {
            var storage = new byte[] { 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88 };
            var partial = storage.AsMemory(0, 5);

            using var writer = new OffsetFileWriter(path);
            await writer.WriteAsync(0, partial, CancellationToken.None);
            await writer.FlushAsync(CancellationToken.None);

            using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Assert.Equal(partial.Length, reader.Length);

            var actual = new byte[partial.Length];
            reader.ReadExactly(actual);
            Assert.Equal(partial.ToArray(), actual);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Dispose_CanBeCalledTwice()
    {
        var path = Path.GetTempFileName();
        try
        {
            var writer = new OffsetFileWriter(path, 8);
            await writer.WriteAsync(2, new byte[] { 4, 5 }, CancellationToken.None);
            writer.Dispose();
            writer.Dispose();

            var file = File.ReadAllBytes(path);
            Assert.Equal(8, file.Length);
            Assert.Equal(4, file[2]);
            Assert.Equal(5, file[3]);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
