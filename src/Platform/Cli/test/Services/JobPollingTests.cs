using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using _42.Platform.Cli.Services;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Services;

// The pollers of the jobs the server runs in the background: the same wait with the schedule of each job. A transfer
// ends in seconds; a purge runs from a timer once a minute and takes minutes, so it is read less often.
public class JobPollingTests
{
    [Fact]
    public async Task DeletionPolling_ReadsAfterTwoThreeFiveTenSeconds_ThenEveryFifteen()
    {
        var polling = new RecordingDeletionPolling();
        var reads = 0;

        var (job, isDone) = await polling.WaitAsync(() => Task.FromResult(++reads), read => read == 8, TimeSpan.FromHours(1));

        isDone.ShouldBeTrue();
        job.ShouldBe(8);
        polling.Delays.ShouldBe([2, 3, 5, 10, 15, 15, 15]);
    }

    [Fact]
    public async Task TransferPolling_KeepsItsSchedule()
    {
        var polling = new RecordingTransferPolling();
        var reads = 0;

        await polling.WaitAsync(() => Task.FromResult(++reads), read => read == 8, TimeSpan.FromHours(1));

        polling.Delays.ShouldBe([1, 1, 1, 2, 2, 3, 3]);
    }

    [Fact]
    public async Task WaitAsync_OfAJobThatOutlastsTheTimeout_ReturnsItsLastState()
    {
        var polling = new RecordingDeletionPolling();
        var reads = new List<int>();

        var (job, isDone) = await polling.WaitAsync(
            () => Task.FromResult(1),
            _ => false,
            TimeSpan.Zero,
            reads.Add);

        isDone.ShouldBeFalse();
        job.ShouldBe(1);
        polling.Delays.ShouldBeEmpty();
        reads.ShouldBeEmpty();
    }

    private sealed class RecordingDeletionPolling : DeletionPolling
    {
        public List<double> Delays { get; } = [];

        protected override Task DelayAsync(TimeSpan delay)
        {
            Delays.Add(delay.TotalSeconds);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingTransferPolling : TransferPolling
    {
        public List<double> Delays { get; } = [];

        protected override Task DelayAsync(TimeSpan delay)
        {
            Delays.Add(delay.TotalSeconds);
            return Task.CompletedTask;
        }
    }
}
