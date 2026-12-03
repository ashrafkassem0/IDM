using System.Diagnostics;
using Idm.Infrastructure.Ipc;
using Idm.Infrastructure.SingleInstance;
using Xunit;

namespace Idm.Infrastructure.Tests.SingleInstance;

public class InstanceStartupTests
{
    [Fact]
    public void ProductionDefaultsStayOnTheRealNamesAndAThreeSecondTimeout()
    {
        Assert.Equal(@"Local\Idm.SingleInstance", InstanceGuard.DefaultName);
        Assert.Equal("Idm.Host", PipeServer.DefaultPipeName);
        Assert.Equal("Idm.Host", PipeClient.DefaultPipeName);
        Assert.Equal(TimeSpan.FromSeconds(3), PipeClient.DefaultTimeout);
        Assert.Equal(TimeSpan.FromSeconds(3), InstanceStartup.DefaultTimeout);

        var client = new PipeClient();
        Assert.Equal(PipeClient.DefaultPipeName, client.PipeName);
        Assert.Equal(TimeSpan.FromSeconds(3), client.Timeout);
    }

    [Fact(Timeout = 20_000)]
    public async Task OwnerHoldsTheLockAndSecondInstancePingReturnsZero()
    {
        var mutexName = UniqueMutexName();
        var pipeName = UniquePipeName();

        await using var owner = new InstanceStartup(mutexName, pipeName);
        var ownerDecision = await owner.DecideAsync();

        Assert.True(ownerDecision.IsPrimary);
        Assert.Null(ownerDecision.ExitCode);

        var reply = await new PipeClient(pipeName).PingAsync();

        Assert.True(reply.Ok);
        Assert.Equal("{\"ok\":true}", reply.Line);

        await using var second = new InstanceStartup(mutexName, pipeName);
        var secondDecision = await second.DecideAsync();

        Assert.False(secondDecision.IsPrimary);
        Assert.Equal(0, secondDecision.ExitCode);
        Assert.Null(secondDecision.Message);
    }

    [Fact(Timeout = 10_000)]
    public async Task ClientWithNoServerReturnsExitCodeTwo()
    {
        var mutexName = UniqueMutexName();
        var pipeName = UniquePipeName();
        var timeout = TimeSpan.FromMilliseconds(400);
        var started = Stopwatch.GetTimestamp();

        await using var client = new InstanceStartup(mutexName, pipeName, timeout);
        var decision = await client.DecideAsync(actAsClient: true);

        var elapsed = Stopwatch.GetElapsedTime(started);

        Assert.Equal(2, decision.ExitCode);
        Assert.False(decision.IsPrimary);
        Assert.Contains("لا تستقبل الأوامر", decision.Message, StringComparison.Ordinal);
        Assert.True(elapsed >= TimeSpan.FromMilliseconds(250), $"Returned in {elapsed} without waiting for the pipe.");
        Assert.True(elapsed < TimeSpan.FromSeconds(3), $"Waited {elapsed}, past the few-second bound.");

        using var guard = new InstanceGuard(mutexName);
        Assert.True(guard.TryAcquire());
    }

    [Fact(Timeout = 10_000)]
    public async Task HeldLockWithoutAnsweringServerReturnsExitCodeTwo()
    {
        var mutexName = UniqueMutexName();
        var pipeName = UniquePipeName();
        var timeout = TimeSpan.FromMilliseconds(400);

        using var ownerLock = new InstanceGuard(mutexName);
        Assert.True(ownerLock.TryAcquire());

        var started = Stopwatch.GetTimestamp();
        await using var second = new InstanceStartup(mutexName, pipeName, timeout);
        var decision = await second.DecideAsync();
        var elapsed = Stopwatch.GetElapsedTime(started);

        Assert.False(decision.IsPrimary);
        Assert.Equal(2, decision.ExitCode);
        Assert.Contains("لا تستقبل الأوامر", decision.Message, StringComparison.Ordinal);
        Assert.True(elapsed >= TimeSpan.FromMilliseconds(250), $"Returned in {elapsed} without waiting for the pipe.");
        Assert.True(elapsed < TimeSpan.FromSeconds(3), $"Waited {elapsed}, past the few-second bound.");
    }

    private static string UniqueMutexName()
    {
        var name = $@"Local\Idm.Tests.{Guid.NewGuid():N}";
        Assert.NotEqual(InstanceGuard.DefaultName, name);
        return name;
    }

    private static string UniquePipeName()
    {
        var name = $"Idm.Test.{Guid.NewGuid():N}";
        Assert.NotEqual(PipeServer.DefaultPipeName, name);
        Assert.NotEqual(PipeClient.DefaultPipeName, name);
        return name;
    }
}
