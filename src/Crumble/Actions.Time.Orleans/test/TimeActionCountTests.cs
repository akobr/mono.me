using _42.Crumble.Testing;
using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Time.Orleans.UnitTests;

/// <summary>Each start of a crumb by its time trigger is in the metric <c>crumble.actions</c> once.</summary>
public sealed class TimeActionCountTests : IDisposable
{
    private readonly MetricRecorder _runs = new(Telemetry.Actions);

    public void Dispose() => _runs.Dispose();

    [Fact]
    public async Task Each_occurrence_that_starts_is_one_success()
    {
        await new TestScheduler("*/5 * * * *").TickAsync("2026-12-24 12:00:01");

        _runs.Outcomes.ShouldBe(["success", "success"]);
    }

    [Fact]
    public async Task An_occurrence_that_does_not_start_is_one_failure()
    {
        var scheduler = new TestScheduler("0 12 * * *") { OnStart = static _ => throw new InvalidOperationException("start") };

        await scheduler.TickAsync("2026-12-24 12:00:01");

        _runs.Outcomes.ShouldBe(["failure"]);
    }
}
