using Idm.Domain.Downloads;
using Xunit;

namespace Idm.Domain.Tests.Downloads;

public class DownloadJobTests
{
    [Fact]
    public void NewJobStartsCreatedAndStoresItsFields()
    {
        var id = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var queueId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var categoryId = Guid.Parse("99999999-8888-7777-6666-555555555555");
        var modified = new DateTimeOffset(2026, 12, 3, 11, 0, 0, TimeSpan.Zero);

        var job = new DownloadJob(
            id,
            "https://example.com/file.bin",
            "temp/file.bin.part",
            "done/file.bin",
            DownloadProtocol.Https,
            totalBytes: 100,
            receivedBytes: 40,
            queueId: queueId,
            attempts: 2,
            etag: "\"v1\"",
            lastModified: modified,
            categoryId: categoryId);

        Assert.Equal(id, job.Id);
        Assert.Equal(DownloadState.Created, job.State);
        Assert.Equal("https://example.com/file.bin", job.Url);
        Assert.Equal("temp/file.bin.part", job.TempPath);
        Assert.Equal("done/file.bin", job.FinalPath);
        Assert.Equal(100, job.TotalBytes);
        Assert.Equal(40, job.ReceivedBytes);
        Assert.Equal(queueId, job.QueueId);
        Assert.Equal(categoryId, job.CategoryId);
        Assert.Equal(2, job.Attempts);
        Assert.Equal(DownloadProtocol.Https, job.Protocol);
        Assert.Equal("\"v1\"", job.ETag);
        Assert.Equal(modified, job.LastModified);
        Assert.Null(job.SecretRefId);
        Assert.Null(job.ScanResult);

        var uncategorized = new DownloadJob(
            Guid.NewGuid(),
            "https://example.com/plain.bin",
            "plain.part",
            "plain.bin",
            DownloadProtocol.Http);
        Assert.Null(uncategorized.CategoryId);
        Assert.Null(uncategorized.QueueId);
        Assert.Null(uncategorized.SecretRefId);
    }

    [Fact]
    public void SecretRefIdAcceptsAVaultIdentifierOnly()
    {
        var job = new DownloadJob(
            Guid.NewGuid(),
            "https://example.com/file.bin",
            "file.part",
            "file.bin",
            DownloadProtocol.Http);
        var id = new string('a', 32);

        job.SecretRefId = id;
        Assert.Equal(id, job.SecretRefId);

        job.SecretRefId = null;
        Assert.Null(job.SecretRefId);

        Assert.Throws<ArgumentException>(() => job.SecretRefId = "vault-secret-text");
        Assert.Throws<ArgumentException>(() => new DownloadJob(
            Guid.NewGuid(),
            "https://example.com/file.bin",
            "file.part",
            "file.bin",
            DownloadProtocol.Http,
            secretRefId: "vault-secret-text"));
    }

    [Fact]
    public void DownloadStateListsEachLifecycleName()
    {
        Assert.Equal(
            [
                nameof(DownloadState.Created),
                nameof(DownloadState.Queued),
                nameof(DownloadState.Resolving),
                nameof(DownloadState.Downloading),
                nameof(DownloadState.Paused),
                nameof(DownloadState.Assembling),
                nameof(DownloadState.Scanning),
                nameof(DownloadState.Completed),
                nameof(DownloadState.Failed),
            ],
            Enum.GetNames<DownloadState>());
    }

    [Fact]
    public void DownloadProtocolListsEachScheme()
    {
        Assert.Equal(
            [
                nameof(DownloadProtocol.Http),
                nameof(DownloadProtocol.Https),
                nameof(DownloadProtocol.Ftp),
                nameof(DownloadProtocol.Mms),
            ],
            Enum.GetNames<DownloadProtocol>());
    }
}
