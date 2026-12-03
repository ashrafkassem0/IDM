using Idm.Application.Downloads;
using Idm.Domain.Downloads;
using Xunit;

namespace Idm.Application.Tests.Downloads;

public class ResumePlannerTests
{
    [Theory]
    [InlineData(DownloadState.Downloading)]
    [InlineData(DownloadState.Paused)]
    [InlineData(DownloadState.Resolving)]
    public void ResumeStatesNameTheResumeTriggerWithoutTransitioning(DownloadState state)
    {
        var job = CreateJob(state);
        var partial = new Segment(job.Id, 0, 99, received: 40, state: SegmentState.Active, owner: "worker-1");

        var plan = ResumePlanner.Plan(job, [partial]);

        Assert.NotNull(plan);
        Assert.Same(job, plan.Job);
        Assert.Equal(state, plan.Job.State);
        Assert.Equal(DownloadTrigger.Resume, plan.Trigger);
        var candidate = Assert.Single(plan.CandidateSegments);
        Assert.Same(partial, candidate);
    }

    [Theory]
    [InlineData(DownloadState.Created)]
    [InlineData(DownloadState.Queued)]
    [InlineData(DownloadState.Failed)]
    [InlineData(DownloadState.Assembling)]
    [InlineData(DownloadState.Scanning)]
    [InlineData(DownloadState.Completed)]
    public void OtherStatesAreNotResumePlans(DownloadState state)
    {
        var job = CreateJob(state);
        var segment = new Segment(job.Id, 0, 9, received: 1, state: SegmentState.Active);

        var plan = ResumePlanner.Plan(job, [segment]);

        Assert.Null(plan);
        Assert.Equal(state, job.State);
        Assert.Equal(1, segment.Received);
        Assert.Equal(SegmentState.Active, segment.State);
    }

    [Fact]
    public void FinishedSegmentsAreLeftOutButTheJobStays()
    {
        var job = CreateJob(DownloadState.Paused);
        var finished = new Segment(job.Id, 0, 9, received: 10, state: SegmentState.Complete);
        var shortComplete = new Segment(job.Id, 10, 19, received: 9, state: SegmentState.Complete);
        var fullButOpen = new Segment(job.Id, 20, 29, received: 10, state: SegmentState.Active);
        var singleByte = new Segment(job.Id, 30, 30, received: 0, state: SegmentState.Pending);

        var plan = ResumePlanner.Plan(job, [finished, shortComplete, fullButOpen, singleByte]);

        Assert.NotNull(plan);
        Assert.Equal(DownloadTrigger.Resume, plan.Trigger);
        Assert.Equal(3, plan.CandidateSegments.Count);
        Assert.Same(shortComplete, plan.CandidateSegments[0]);
        Assert.Same(fullButOpen, plan.CandidateSegments[1]);
        Assert.Same(singleByte, plan.CandidateSegments[2]);
        Assert.Equal(DownloadState.Paused, job.State);
    }

    [Fact]
    public void AllCompleteSegmentsStillReturnAnEmptyPlan()
    {
        var job = CreateJob(DownloadState.Downloading);
        var first = new Segment(job.Id, 0, 4, received: 5, state: SegmentState.Complete);
        var second = new Segment(job.Id, 5, 5, received: 1, state: SegmentState.Complete);

        var plan = ResumePlanner.Plan(job, [first, second]);

        Assert.NotNull(plan);
        Assert.Same(job, plan.Job);
        Assert.Equal(DownloadTrigger.Resume, plan.Trigger);
        Assert.Empty(plan.CandidateSegments);
        Assert.Equal(DownloadState.Downloading, job.State);
    }

    [Fact]
    public void PlanAllOmitsJobsThatAreNotResumable()
    {
        var completed = CreateJob(DownloadState.Completed);
        var paused = CreateJob(DownloadState.Paused);
        var queued = CreateJob(DownloadState.Queued);
        var resolving = CreateJob(DownloadState.Resolving);
        var completedSegment = new Segment(completed.Id, 0, 9, received: 0, state: SegmentState.Active);
        var pausedSegment = new Segment(paused.Id, 0, 9, received: 3, state: SegmentState.Active);

        var plans = ResumePlanner.PlanAll(
        [
            (completed, [completedSegment]),
            (paused, [pausedSegment]),
            (queued, []),
            (resolving, []),
        ]);

        Assert.Equal(2, plans.Count);
        Assert.Same(paused, plans[0].Job);
        Assert.Equal(DownloadTrigger.Resume, plans[0].Trigger);
        Assert.Same(pausedSegment, Assert.Single(plans[0].CandidateSegments));
        Assert.Same(resolving, plans[1].Job);
        Assert.Empty(plans[1].CandidateSegments);
        Assert.Equal(DownloadState.Completed, completed.State);
        Assert.Equal(0, completedSegment.Received);
        Assert.Equal(SegmentState.Active, completedSegment.State);
    }

    private static DownloadJob CreateJob(DownloadState state)
    {
        return new DownloadJob(
            Guid.NewGuid(),
            "https://example.com/file.bin",
            @"D:\temp\file.bin.part",
            @"D:\done\file.bin",
            DownloadProtocol.Https,
            state,
            totalBytes: 100,
            receivedBytes: 10);
    }
}
