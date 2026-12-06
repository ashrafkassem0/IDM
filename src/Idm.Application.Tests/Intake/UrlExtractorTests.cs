using System.Text;
using Idm.Application.Intake;
using Xunit;

namespace Idm.Application.Tests.Intake;

public class UrlExtractorTests
{
    [Fact]
    public void AFileWithTwoUrlsAndExtraTextReturnsExactlyThoseTwoUrls()
    {
        var path = Path.Combine(Path.GetTempPath(), "idm-import-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            File.WriteAllText(
                path,
                """
                ملاحظات www.example.com/plain.bin
                https://example.com/a.bin.
                ثم ftp://files.example/b.zip للاستخدام.
                javascript:alert(1) file:///C:/temp/c.bin data:text/plain,hi mailto:user@example.com
                """,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var read = UrlExtractor.ReadFile(path);

            Assert.True(read.Succeeded);
            Assert.Equal(
                ["https://example.com/a.bin", "ftp://files.example/b.zip"],
                read.Urls);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void ExtractKeepsHttpHttpsFtpAndMmsAndDropsOtherSchemes()
    {
        const string text =
            "http://example.com/a.bin HTTPS://example.com/b.bin ftp://files.example/c.zip " +
            "mms://media.example/d.wmv javascript:alert(1) file:///C:/e.bin " +
            "data:text/plain,hi mailto:user@example.com ftps://files.example/f.bin";

        var urls = UrlExtractor.Extract(text);

        Assert.Equal(
            [
                "http://example.com/a.bin",
                "HTTPS://example.com/b.bin",
                "ftp://files.example/c.zip",
                "mms://media.example/d.wmv",
            ],
            urls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no links here")]
    public void TextWithoutAnAcceptedUrlReturnsNothing(string? text)
    {
        Assert.Empty(UrlExtractor.Extract(text));
    }

    [Fact]
    public void AMissingFileIsAReadFailureWithNoUrls()
    {
        var path = Path.Combine(Path.GetTempPath(), "idm-import-missing-" + Guid.NewGuid().ToString("N") + ".txt");

        var read = UrlExtractor.ReadFile(path);

        Assert.False(read.Succeeded);
        Assert.Empty(read.Urls);
    }

    [Fact]
    public void InvalidUtf8IsAReadFailureWithNoUrls()
    {
        var path = Path.Combine(Path.GetTempPath(), "idm-import-bad-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            File.WriteAllBytes(path, "https://example.com/a.bin "u8.ToArray().Concat([(byte)0xFF]).ToArray());

            var read = UrlExtractor.ReadFile(path);

            Assert.False(read.Succeeded);
            Assert.Empty(read.Urls);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
