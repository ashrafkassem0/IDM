using Idm.App.Shell;
using Xunit;

namespace Idm.App.Tests;

public sealed class SessionSpeedTests
{
    [Fact]
    public void FirstObservationDoesNotInventASpeed()
    {
        var speed = new SessionSpeed();
        speed.Observe([new SpeedObservation(Guid.NewGuid(), 1000)], 1);

        Assert.False(speed.HasSpeed);
        Assert.Empty(speed.Samples);
    }

    [Fact]
    public void SecondObservationSumsCurrentJobs()
    {
        var speed = new SessionSpeed();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        speed.Observe(
            [new SpeedObservation(first, 0), new SpeedObservation(second, 100)],
            1);
        speed.Observe(
            [new SpeedObservation(first, 2048), new SpeedObservation(second, 100 + 1024)],
            2);

        Assert.True(speed.HasSpeed);
        Assert.Equal(1536d, speed.BytesPerSecond);
        Assert.Equal("1.5 KB/s", SessionSpeed.Format(speed.BytesPerSecond));
        Assert.Equal([1536d], speed.Samples);
    }

    [Fact]
    public void ANewJobDoesNotCountBytesItAlreadyHad()
    {
        var speed = new SessionSpeed();
        var kept = Guid.NewGuid();
        speed.Observe([new SpeedObservation(kept, 0)], 1);
        speed.Observe(
            [new SpeedObservation(kept, 100), new SpeedObservation(Guid.NewGuid(), 5000)],
            1);

        Assert.Equal(100d, speed.BytesPerSecond);
    }

    [Fact]
    public void NoCurrentJobsLeaveSpeedUnavailable()
    {
        var speed = new SessionSpeed();
        var id = Guid.NewGuid();
        speed.Observe([new SpeedObservation(id, 0)], 1);
        speed.Observe([new SpeedObservation(id, 4096)], 1);
        Assert.True(speed.HasSpeed);

        speed.Observe([], 1);

        Assert.False(speed.HasSpeed);
        Assert.Single(speed.Samples);
    }

    [Fact]
    public void SamplesStayInsideTheSessionLimit()
    {
        var speed = new SessionSpeed();
        var id = Guid.NewGuid();
        speed.Observe([new SpeedObservation(id, 0)], 1);
        for (var step = 1; step <= SessionSpeed.SampleLimit + 5; step++)
        {
            speed.Observe([new SpeedObservation(id, step * 100L)], 1);
        }

        Assert.Equal(SessionSpeed.SampleLimit, speed.Samples.Count);
        Assert.Equal(100d, speed.Samples[0]);
    }

    [Fact]
    public void ResetDropsTheSession()
    {
        var speed = new SessionSpeed();
        var id = Guid.NewGuid();
        speed.Observe([new SpeedObservation(id, 0)], 1);
        speed.Observe([new SpeedObservation(id, 2048)], 1);
        speed.Reset();
        speed.Observe([new SpeedObservation(id, 9000)], 1);

        Assert.False(speed.HasSpeed);
        Assert.Empty(speed.Samples);
    }
}
