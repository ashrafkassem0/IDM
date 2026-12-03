using Idm.Engine.Connections;
using Xunit;

namespace Idm.Engine.Tests.Connections;

public class HostConnectionLimiterTests
{
    [Fact]
    public void ExceptionOfOneAllowsTheFirstRentAndDeniesTheSecond()
    {
        var limiter = new HostConnectionLimiter(
            8,
            [new HostConnectionException("ftp.example.com", 1)]);

        Assert.True(limiter.CanRent("ftp.example.com", 0));
        Assert.False(limiter.CanRent("ftp.example.com", 1));
        Assert.False(limiter.CanRent("FTP.EXAMPLE.COM", 1));
        Assert.Equal(1, limiter.MaxConnectionsFor("ftp.example.com"));

        var created = 0;
        using var pool = new ConnectionPool<Probe>(_ =>
        {
            created++;
            return new Probe();
        }, maxPerKey: 8, limiter);
        var key = new ConnectionKey("ftp", "ftp.example.com", 21);
        var first = pool.Rent(key);

        Assert.Throws<InvalidOperationException>(() => pool.Rent(new ConnectionKey("ftp", "ftp.example.com", 990)));
        Assert.Equal(1, created);
        Assert.False(first.IsDisposed);

        pool.Return(key, first);
        Assert.Throws<InvalidOperationException>(() => pool.Rent(new ConnectionKey("ftp", "FTP.example.com", 990)));
        var reused = pool.Rent(key);
        Assert.Same(first, reused);
        Assert.Equal(1, created);
    }

    [Fact]
    public void LiteralExceptionBeatsAWildcardForTheSameHost()
    {
        var limiter = new HostConnectionLimiter(
            8,
            [
                new HostConnectionException("*.example.com", 2),
                new HostConnectionException("ftp.example.com", 1),
            ]);

        Assert.Equal(1, limiter.MaxConnectionsFor("ftp.example.com"));
        Assert.Equal(1, limiter.MaxConnectionsFor("FTP.Example.COM"));
        Assert.False(limiter.CanRent("ftp.example.com", 1));
        Assert.True(limiter.CanRent("files.example.com", 1));
        Assert.False(limiter.CanRent("files.example.com", 2));
        Assert.Equal(2, limiter.MaxConnectionsFor("files.example.com"));

        var created = 0;
        using var pool = new ConnectionPool<Probe>(_ =>
        {
            created++;
            return new Probe();
        }, maxPerKey: 8, limiter);
        pool.Rent(new ConnectionKey("ftp", "ftp.example.com", 21));
        Assert.Throws<InvalidOperationException>(() => pool.Rent(new ConnectionKey("ftp", "ftp.example.com", 990)));
        Assert.Equal(1, created);

        pool.Rent(new ConnectionKey("https", "files.example.com", 443));
        pool.Rent(new ConnectionKey("https", "files.example.com", 8443));
        Assert.Throws<InvalidOperationException>(() => pool.Rent(new ConnectionKey("https", "files.example.com", 9443)));
        Assert.Equal(3, created);
    }

    [Fact]
    public void LiteralBeatsALongerWildcard()
    {
        var limiter = new HostConnectionLimiter(
            8,
            [
                new HostConnectionException("*ftp.example.com*", 4),
                new HostConnectionException("ftp.example.com", 1),
            ]);

        Assert.Equal(1, limiter.MaxConnectionsFor("ftp.example.com"));
        Assert.Equal(4, limiter.MaxConnectionsFor("xftp.example.com.y"));
        Assert.False(limiter.CanRent("ftp.example.com", 1));
        Assert.True(limiter.CanRent("xftp.example.com.y", 3));
    }

    [Fact]
    public void LongerWildcardBeatsAShorterOne()
    {
        var limiter = new HostConnectionLimiter(
            8,
            [
                new HostConnectionException("*.example.com", 4),
                new HostConnectionException("*.cdn.example.com", 2),
            ]);

        Assert.Equal(2, limiter.MaxConnectionsFor("a.cdn.example.com"));
        Assert.False(limiter.CanRent("a.cdn.example.com", 2));
        Assert.Equal(4, limiter.MaxConnectionsFor("ftp.example.com"));
        Assert.True(limiter.CanRent("ftp.example.com", 3));
    }

    [Fact]
    public void HostWithoutAnExceptionUsesTheGlobalLimit()
    {
        var limiter = new HostConnectionLimiter(
            8,
            [new HostConnectionException("ftp.example.com", 1)]);

        Assert.Equal(8, limiter.MaxConnectionsFor("cdn.example"));
        Assert.True(limiter.CanRent("cdn.example", 7));
        Assert.False(limiter.CanRent("cdn.example", 8));
        Assert.Equal(8, limiter.MaxConnectionsFor("CDN.EXAMPLE"));

        var created = 0;
        using var pool = new ConnectionPool<Probe>(_ =>
        {
            created++;
            return new Probe();
        }, maxPerKey: 100, limiter);
        var key = new ConnectionKey("https", "cdn.example", 443);
        for (var index = 0; index < 8; index++)
        {
            pool.Rent(key);
        }

        Assert.Throws<InvalidOperationException>(() => pool.Rent(key));
        Assert.Equal(8, created);
    }

    private sealed class Probe : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}
