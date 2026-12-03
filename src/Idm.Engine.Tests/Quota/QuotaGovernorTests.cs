using Idm.Domain.Downloads;
using Idm.Engine.Protocols;
using Idm.Engine.Quota;
using Idm.Engine.Workers;
using Xunit;

namespace Idm.Engine.Tests.Quota;

public class QuotaGovernorTests
{
    [Fact]
    public void TryConsume_StopsAtTheAllowanceAndRefillsWhenTheWindowOpens()
    {
        var origin = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        var clock = new ManualTimeProvider(origin);
        var governor = new QuotaGovernor(1000, TimeSpan.FromMinutes(1), clock);

        var first = governor.TryConsume(600);
        Assert.Equal(600, first.Granted);
        Assert.Equal(400, governor.Remaining);
        Assert.Null(first.NextWindowStart);

        var second = governor.TryConsume(1000);
        Assert.Equal(400, second.Granted);
        Assert.Equal(0, second.Remaining);
        Assert.Equal(origin + TimeSpan.FromMinutes(1), second.NextWindowStart);

        var blocked = governor.TryConsume(1);
        Assert.Equal(0, blocked.Granted);
        Assert.Equal(second.NextWindowStart, blocked.NextWindowStart);
        Assert.Equal(second.NextWindowStart, governor.NextWindowStart);

        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(0, governor.Remaining);
        Assert.Equal(0, governor.TryConsume(1).Granted);

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1000, governor.Remaining);
        Assert.Null(governor.NextWindowStart);

        var restored = governor.TryConsume(1000);
        Assert.Equal(1000, restored.Granted);
        Assert.Equal(0, governor.Remaining);
    }

    [Fact]
    public async Task ExhaustedQuota_LeavesAResumableFileAndRestoresAllowanceWithoutAttempts()
    {
        const int attempts = 4;
        var payload = new byte[4000];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)((index * 13) + 7);
        }

        var origin = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        var clock = new ManualTimeProvider(origin);
        var governor = new QuotaGovernor(1000, TimeSpan.FromMinutes(1), clock);
        var path = Path.GetTempFileName();
        var address = new Uri("https://downloads.example/file.bin");
        var job = new DownloadJob(
            Guid.Parse("11111111-2222-3333-4444-555555555555"),
            address.AbsoluteUri,
            path,
            path + ".final",
            DownloadProtocol.Https,
            DownloadState.Downloading,
            totalBytes: payload.Length,
            receivedBytes: 0,
            attempts: attempts);
        var segment = new Segment(job.Id, 0, payload.Length - 1, received: 0, SegmentState.Active, owner: "worker-1");
        IReadOnlyList<Segment> segments = [segment];
        var progress = new ProgressCapture();
        var client = new MemoryRangeClient(payload);

        try
        {
            var worker = new DownloadWorker();
            var result = await worker
                .DownloadAsync(
                    client,
                    path,
                    address,
                    start: 0,
                    end: payload.Length - 1,
                    progress,
                    CancellationToken.None,
                    governor)
                .WaitAsync(TimeSpan.FromSeconds(5));

            var saved = await File.ReadAllBytesAsync(path);
            var pause = result.ToQuotaPause(job, segments);

            Assert.True(result.StoppedForQuota);
            Assert.Equal(origin + TimeSpan.FromMinutes(1), result.ResumeAt);
            Assert.Equal(1000, saved.Length);
            Assert.True(saved.Length < payload.Length);
            Assert.Equal(payload.AsSpan(0, saved.Length).ToArray(), saved);
            Assert.Equal(saved.LongLength, progress.Last.Received);
            Assert.Equal(payload.LongLength, progress.Last.Total);
            Assert.Equal(DownloadState.Paused, pause.State);
            Assert.Equal(QuotaPauseReason.Quota, pause.Reason);
            Assert.Equal(result.ResumeAt, pause.ResumeAt);
            Assert.Equal(attempts, pause.Attempts);
            Assert.Equal(attempts, job.Attempts);
            Assert.Equal(DownloadState.Downloading, job.State);
            Assert.Equal(0, job.ReceivedBytes);
            Assert.Same(segment, Assert.Single(pause.Segments));
            Assert.Equal(0, segment.Received);
            Assert.Equal(SegmentState.Active, segment.State);
            Assert.Equal("worker-1", segment.Owner);
            Assert.Equal(0, governor.Remaining);

            clock.Advance(TimeSpan.FromMinutes(1));

            Assert.Equal(1000, governor.Remaining);
            Assert.Null(governor.NextWindowStart);
            Assert.Equal(1000, governor.TryConsume(1000).Granted);
            Assert.Equal(attempts, job.Attempts);
            Assert.Equal(0, segment.Received);
            Assert.Equal(SegmentState.Active, segment.State);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class ProgressCapture : IProgress<DownloadProgress>
    {
        public DownloadProgress Last { get; private set; }

        public void Report(DownloadProgress value)
        {
            Last = value;
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public ManualTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow()
        {
            return _utcNow;
        }

        public void Advance(TimeSpan by)
        {
            if (by < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(by), by, "The clock only moves forward.");
            }

            _utcNow += by;
        }
    }

    private sealed class MemoryRangeClient : IProtocolClient
    {
        private readonly byte[] _body;

        public MemoryRangeClient(byte[] body)
        {
            ArgumentNullException.ThrowIfNull(body);
            _body = body;
        }

        public Task<ProtocolReadResult> ReadRangeAsync(
            Uri address,
            long start,
            long? end,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(address);
            cancellationToken.ThrowIfCancellationRequested();

            if (start < 0 || start > _body.LongLength)
            {
                throw new ArgumentOutOfRangeException(nameof(start), start, "Start is outside the payload.");
            }

            var index = (int)start;
            var lastExclusive = end is long inclusive ? (int)inclusive + 1 : _body.Length;
            if (lastExclusive < index)
            {
                lastExclusive = index;
            }

            if (lastExclusive > _body.Length)
            {
                lastExclusive = _body.Length;
            }

            var stream = new MemoryStream(_body, index, lastExclusive - index, writable: false);
            return Task.FromResult(new ProtocolReadResult(stream, 200, stream));
        }
    }
}
