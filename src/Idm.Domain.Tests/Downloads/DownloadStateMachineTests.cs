using Idm.Domain.Downloads;
using Xunit;

namespace Idm.Domain.Tests.Downloads;

public class DownloadStateMachineTests
{
    [Fact]
    public void CreatedAndQueuedStartBecomeResolving()
    {
        Assert.Equal(
            DownloadState.Resolving,
            DownloadStateMachine.Transition(DownloadState.Created, DownloadTrigger.Start));
        Assert.Equal(
            DownloadState.Resolving,
            DownloadStateMachine.Transition(DownloadState.Queued, DownloadTrigger.Start));
    }

    [Fact]
    public void QueuedReadyToAssembleThrows()
    {
        Assert.Throws<InvalidOperationException>(
            () => DownloadStateMachine.Transition(DownloadState.Queued, DownloadTrigger.ReadyToAssemble));
    }

    [Fact]
    public void FailedRetryReturnsToQueued()
    {
        Assert.Equal(
            DownloadState.Queued,
            DownloadStateMachine.Transition(DownloadState.Failed, DownloadTrigger.Retry));
    }

    [Fact]
    public void CompletedStartThrows()
    {
        Assert.Throws<InvalidOperationException>(
            () => DownloadStateMachine.Transition(DownloadState.Completed, DownloadTrigger.Start));
    }

    [Theory]
    [InlineData(DownloadState.Created, DownloadTrigger.Queue, DownloadState.Queued)]
        [InlineData(DownloadState.Resolving, DownloadTrigger.Resolved, DownloadState.Downloading)]
        [InlineData(DownloadState.Resolving, DownloadTrigger.Fail, DownloadState.Failed)]
        [InlineData(DownloadState.Resolving, DownloadTrigger.Pause, DownloadState.Paused)]
    [InlineData(DownloadState.Downloading, DownloadTrigger.Pause, DownloadState.Paused)]
    [InlineData(DownloadState.Downloading, DownloadTrigger.ReadyToAssemble, DownloadState.Assembling)]
    [InlineData(DownloadState.Downloading, DownloadTrigger.Fail, DownloadState.Failed)]
    [InlineData(DownloadState.Paused, DownloadTrigger.Resume, DownloadState.Resolving)]
    [InlineData(DownloadState.Assembling, DownloadTrigger.Scan, DownloadState.Scanning)]
    [InlineData(DownloadState.Assembling, DownloadTrigger.Finish, DownloadState.Completed)]
    [InlineData(DownloadState.Scanning, DownloadTrigger.Finish, DownloadState.Completed)]
    public void OtherLegalTriggersMoveToTheNextState(
        DownloadState current,
        DownloadTrigger trigger,
        DownloadState expected)
    {
        Assert.Equal(expected, DownloadStateMachine.Transition(current, trigger));
    }
}
