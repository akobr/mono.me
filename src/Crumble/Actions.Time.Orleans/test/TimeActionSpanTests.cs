using System.Diagnostics;
using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Time.Orleans.UnitTests;

/// <summary>The scheduler does not fail with a crumb that cannot be started, so only the span of the trigger can show it.</summary>
public class TimeActionSpanTests
{
    [Fact]
    public async Task An_occurrence_that_does_not_start_is_an_error_on_its_span()
    {
        Activity? span = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == Telemetry.ACTIVITY_SOURCE_NAME,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        var scheduler = new TestScheduler("0 12 * * *")
        {
            OnStart = _ =>
            {
                span = Activity.Current;
                throw new InvalidOperationException("why");
            },
        };

        await scheduler.TickAsync("2026-12-24 12:00:01");

        (span?.OperationName, span?.Status, span?.StatusDescription).ShouldBe(("crumble.action", ActivityStatusCode.Error, "why"));
    }
}
