using Idm.Engine.Connections;
using Xunit;

namespace Idm.Engine.Tests.Connections;

public class ConnectionPoolTests
{
    [Fact]
    public void TwoConsecutiveSegmentsOnOneHostCreateTheClientOnce()
    {
        var created = 0;
        ConnectionKey? factoryKey = null;
        using var pool = new ConnectionPool<SegmentClient>(key =>
        {
            created++;
            factoryKey = key;
            return new SegmentClient();
        }, maxPerKey: 1);
        var key = new ConnectionKey("https", "cdn.example", 443, proxyId: null, secretId: "secret-1");

        // Rent, transfer segment 1, transfer segment 2 on that same instance, then return.
        var client = pool.Rent(key);
        client.TransferSegment();
        SegmentClient? second = null;
        pool.UseForNextSegment(key, client, same =>
        {
            second = same;
            same.TransferSegment();
        });
        pool.Return(key, client);

        Assert.Equal(key, factoryKey);
        Assert.Equal(1, created);
        Assert.Same(client, second);
        Assert.Equal(2, client.SegmentsTransferred);
        Assert.False(client.IsDisposed);

        var reused = pool.Rent(key);
        Assert.Same(client, reused);
        Assert.Equal(1, created);
        Assert.False(client.IsDisposed);
    }

    [Fact]
    public void DiscardThenRentCreatesASecondClient()
    {
        var created = 0;
        using var pool = new ConnectionPool<SegmentClient>(_ =>
        {
            created++;
            return new SegmentClient();
        }, maxPerKey: 1);
        var key = new ConnectionKey("https", "cdn.example", 443);

        var first = pool.Rent(key);
        first.TransferSegment();
        pool.Discard(key, first);
        var second = pool.Rent(key);

        Assert.Equal(2, created);
        Assert.NotSame(first, second);
        Assert.True(first.IsDisposed);
        Assert.False(second.IsDisposed);
        Assert.Equal(1, first.SegmentsTransferred);
    }

    [Fact]
    public void RentThrowsWhenEverySlotForTheKeyIsAlreadyRented()
    {
        var created = 0;
        using var pool = new ConnectionPool<SegmentClient>(_ =>
        {
            created++;
            return new SegmentClient();
        }, maxPerKey: 1);
        var key = new ConnectionKey("http", "files.example", 80);
        var rented = pool.Rent(key);

        Assert.Throws<InvalidOperationException>(() => pool.Rent(key));
        Assert.Equal(1, created);
        Assert.False(rented.IsDisposed);
    }

    [Fact]
    public void HostCaseReusesTheSameClient()
    {
        var created = 0;
        using var pool = new ConnectionPool<SegmentClient>(_ =>
        {
            created++;
            return new SegmentClient();
        }, maxPerKey: 1);
        var lower = new ConnectionKey("https", "cdn.example", 443);
        var upper = new ConnectionKey("HTTPS", "CDN.EXAMPLE", 443);

        var client = pool.Rent(lower);
        pool.Return(lower, client);
        var again = pool.Rent(upper);

        Assert.Same(client, again);
        Assert.Equal(1, created);
    }

    [Fact]
    public void CapIsCountedPerKey()
    {
        var created = 0;
        using var pool = new ConnectionPool<SegmentClient>(_ =>
        {
            created++;
            return new SegmentClient();
        }, maxPerKey: 1);
        var firstKey = new ConnectionKey("https", "a.example", 443);
        var secondKey = new ConnectionKey("https", "b.example", 443);

        var first = pool.Rent(firstKey);
        var second = pool.Rent(secondKey);

        Assert.NotSame(first, second);
        Assert.Equal(2, created);
        Assert.Throws<InvalidOperationException>(() => pool.Rent(firstKey));
        Assert.Equal(2, created);
    }

    private sealed class SegmentClient : IDisposable
    {
        public int SegmentsTransferred { get; private set; }

        public bool IsDisposed { get; private set; }

        public void TransferSegment()
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            SegmentsTransferred++;
        }

        public void Dispose() => IsDisposed = true;
    }
}
