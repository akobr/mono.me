using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Time.UnitTests;

/// <summary>How the scheduler starts a crumb, and what a start that fails or is slow does to the others.</summary>
public class StartTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private static readonly AsyncLocal<string?> Flowing = new();

    [Fact]
    public async Task Each_start_has_a_context_and_services_of_its_own()
    {
        var events = new List<object>();
        var scoped = new List<TestScheduler.ScopedService>();
        await using var scheduler = new TestScheduler("2026-12-24 11:59:50", "* * * * *")
        {
            OnStart = (_, services) =>
            {
                var context = RunningCrumbContext.Current.ShouldNotBeNull();
                context.ContextKey.ShouldBe(CrumbExecutionContext.DefaultContextKey);
                events.Add($"{context.Properties[EventKeys.TypePropertyName]} {context.Properties[EventKeys.IdPropertyName]}");
                scoped.Add(services.GetRequiredService<TestScheduler.ScopedService>());
                return Task.CompletedTask;
            },
        };

        await scheduler.StartAsync();
        await scheduler.Clock.RunUntilAsync("2026-12-24 12:01:00");

        events.ShouldBe(["time * * * * */2026-12-24T12:00:00.0000000Z", "time * * * * */2026-12-24T12:01:00.0000000Z"]);
        scoped.Distinct().Count().ShouldBe(2);
        scoped.ShouldAllBe(static service => service.IsDisposed);
        scheduler.Log.Entries.ShouldBeEmpty();
    }

    /// <summary>The start of the application would otherwise be the parent of each event, as long as the application runs.</summary>
    [Fact]
    public async Task Nothing_flows_from_the_start_of_the_application_into_an_event()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == Telemetry.ACTIVITY_SOURCE_NAME,
            Sample = static (ref _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        var seen = new List<(string? Flowing, string? Span, string? Parent)>();
        await using var scheduler = new TestScheduler("2026-12-24 11:59:50", "0 12 * * *")
        {
            OnStart = (_, _) =>
            {
                seen.Add((Flowing.Value, Activity.Current?.OperationName, Activity.Current?.ParentId));
                return Task.CompletedTask;
            },
        };

        using (new Activity("start").Start())
        {
            Flowing.Value = "of the start";
            await scheduler.StartAsync();
        }

        await scheduler.Clock.RunUntilAsync("2026-12-24 12:00:00");

        seen.ShouldBe([(null, "crumble.event", null)]);
    }

    [Fact]
    public async Task A_start_that_fails_affects_neither_the_others_nor_the_next_ones()
    {
        await using var scheduler = new TestScheduler("2026-12-24 11:59:50", "* * * * *", "0 12 * * *")
        {
            OnStart = static (crumb, _) => crumb == "* * * * *" ? throw new TimeoutException() : Task.CompletedTask,
        };

        await scheduler.StartAsync();
        await scheduler.Clock.RunUntilAsync("2026-12-24 12:01:00");

        scheduler.Started.ShouldBe(["12-24 12:00", "12-24 12:00", "12-24 12:01"]);
        scheduler.Log.Entries.ShouldBe(
        [
            "Error: Unable to start crumb of key '* * * * *' that is due at 2026-12-24 12:00:00Z.",
            "Error: Unable to start crumb of key '* * * * *' that is due at 2026-12-24 12:01:00Z.",
        ]);
    }

    /// <summary>A delegate that is registered by hand can be slow. What was due until it ends comes with the next look.</summary>
    [Fact]
    public async Task A_slow_start_holds_up_no_other_event_and_no_later_one_is_lost()
    {
        var gate = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        await using var scheduler = new TestScheduler("2026-12-24 11:59:50", "* * * * *", "0 12 * * *")
        {
            OnStart = (crumb, _) =>
            {
                if (crumb == "* * * * *")
                {
                    return gate.Task;
                }

                started.SetResult();
                return Task.CompletedTask;
            },
        };
        await scheduler.StartAsync();

        scheduler.Clock.Advance(scheduler.Clock.Pause);
        await started.Task.WaitAsync(Limit, TestContext.Current.CancellationToken);
        scheduler.Clock.Advance(TimeSpan.FromSeconds(130));
        scheduler.Started.ShouldBe(["12-24 12:00", "12-24 12:00"]);

        gate.SetResult();
        await scheduler.Clock.WaitForPauseAsync(); // after the next look, which comes at once
        scheduler.Started.ShouldBe(["12-24 12:00", "12-24 12:00", "12-24 12:01", "12-24 12:02"]);
    }

    [Fact]
    public async Task A_look_that_fails_does_not_end_the_schedule()
    {
        var looks = 0;
        await using var scheduler = new TestScheduler("2026-12-24 11:59:50", "0 12 * * *")
        {
            OnTakesCalls = () => ++looks == 2 ? throw new InvalidOperationException("host") : true,
        };
        await scheduler.StartAsync();

        await scheduler.Clock.PassPauseAsync();
        scheduler.Started.ShouldBeEmpty();
        scheduler.Log.Entries.ShouldBe(["Error: The schedule of the time events failed. It goes on in 00:00:30."]);

        await scheduler.Clock.PassPauseAsync();
        scheduler.Started.ShouldBe(["12-24 12:00"]);
    }
}
