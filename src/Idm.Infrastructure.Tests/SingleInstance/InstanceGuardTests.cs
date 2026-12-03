using Idm.Infrastructure.SingleInstance;
using Xunit;

namespace Idm.Infrastructure.Tests.SingleInstance;

public class InstanceGuardTests
{
    [Fact]
    public void SecondGuardDoesNotAcquireWhileFirstHoldsTheSameMutex()
    {
        var name = UniqueMutexName();

        using var first = new InstanceGuard(name);
        using var second = new InstanceGuard(name);

        Assert.True(first.TryAcquire());
        Assert.False(second.TryAcquire());
    }

    [Fact]
    public void NewGuardAcquiresAfterPreviousGuardIsDisposed()
    {
        var name = UniqueMutexName();

        using (var first = new InstanceGuard(name))
        {
            Assert.True(first.TryAcquire());
        }

        using var second = new InstanceGuard(name);

        Assert.True(second.TryAcquire());
    }

    [Fact]
    public void AbandonedMutexIsAcquiredWithoutLeakingOwnership()
    {
        var name = UniqueMutexName();
        using var abandoned = AbandonMutex(name);
        using var first = new InstanceGuard(name);
        using var second = new InstanceGuard(name);

        Assert.True(first.TryAcquire());
        Assert.False(second.TryAcquire());
    }

    private static string UniqueMutexName() => $@"Local\Idm.Tests.{Guid.NewGuid():N}";

    private static Mutex AbandonMutex(string name)
    {
        Mutex? mutex = null;
        using var ready = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            mutex = new Mutex(initiallyOwned: true, name);
            ready.Set();
        });

        thread.Start();
        Assert.True(ready.Wait(TimeSpan.FromSeconds(5)));
        thread.Join();

        return mutex ?? throw new InvalidOperationException("Abandoned mutex was not created.");
    }
}
