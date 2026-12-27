using _42.Crumble.Testing;
using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.UnitTests;

/// <summary>Each start of a crumb by its volume event is in the metric <c>crumble.events</c> once.</summary>
public sealed class VolumeEventCountTests : IDisposable
{
    private readonly MetricRecorder _runs = new(Telemetry.Events);

    public void Dispose() => _runs.Dispose();

    [Fact]
    public async Task Each_crumb_that_starts_is_one_success()
    {
        await FindAsync(["in/a.txt", "in/b.txt", "in/c.json"], static () => Task.CompletedTask);

        _runs.Outcomes.ShouldBe(["success", "success"]);
    }

    [Fact]
    public async Task A_crumb_that_does_not_start_is_one_failure()
    {
        await FindAsync(["in/a.txt"], static () => throw new InvalidOperationException("crumb"));

        _runs.Outcomes.ShouldBe(["failure"]);
    }

    /// <summary>A path would make a time series of each entity.</summary>
    [Fact]
    public async Task The_metric_knows_the_volume_but_no_path()
    {
        await FindAsync(["in/a.txt"], static () => Task.CompletedTask);

        _runs.Tags.ShouldHaveSingleItem().ShouldBe([new("outcome", "success"), new("eventType", "volume"), new("volumeKey", "documents")], ignoreOrder: true);
    }

    private static async Task FindAsync(string[] paths, Func<Task> start)
    {
        var polling = new TestPolling(On("in/*.txt")) { OnStart = start };
        await polling.StartAsync();
        polling.Volume.Put(paths);

        await polling.PassAndSweepAsync();
    }
}
