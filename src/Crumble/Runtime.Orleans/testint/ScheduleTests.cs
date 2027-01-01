using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>Crumbs run from their schedule in a cluster that is set up with nothing but <c>AddTimeEvents()</c>.</summary>
public class ScheduleTests
{
    [Fact]
    public async Task A_crumb_runs_once_for_each_time_it_is_due()
    {
        await using var cluster = new SchedulerCluster("2026-07-01 11:52");
        await cluster.StartAsync();

        await cluster.TickAsync("2026-07-01 12:00:01");
        await cluster.TickAsync("2026-07-01 12:10:02");
        await cluster.TickAsync("2026-07-01 12:20:01");

        await cluster.Log.ShouldHaveRunAsync(
            nameof(ScheduledCrumbs.EveryFiveMinutes),
            "2026-07-01 11:55", "2026-07-01 12:00", "2026-07-01 12:05", "2026-07-01 12:10", "2026-07-01 12:15", "2026-07-01 12:20");

        // each of the two silos has started the scheduler
        cluster.Reminders.ShouldHaveSingleItem().Period.ShouldBe(TimeSpan.FromMinutes(10));
    }

    /// <summary>The scheduler enters a context that knows nothing of Orleans, and only starts the crumb.</summary>
    [Fact]
    public async Task A_crumb_gets_the_event_that_started_it_with_its_context()
    {
        await using var cluster = new SchedulerCluster("2026-07-01 11:58");
        await cluster.StartAsync();

        await cluster.TickAsync("2026-07-01 12:00:01");
        await cluster.Log.ShouldHaveRunAsync(nameof(ScheduledCrumbs.EveryFiveMinutes), "2026-07-01 12:00");

        var context = cluster.Log.Contexts.ShouldHaveSingleItem();
        context.ContextKey.ShouldBe(CrumbExecutionContext.DefaultContextKey);
        context.Flags.ShouldBeEmpty();
        context.Properties.ShouldBe(
            new Dictionary<string, object>
            {
                [EventKeys.TypePropertyName] = EventKeys.Time,
                [EventKeys.IdPropertyName] = $"{CrumbKeys.ScheduledCrumbs.EveryFiveMinutes}/2026-07-01T12:00:00.0000000Z",
            },
            ignoreOrder: true);
    }

    /// <summary>The crumb is due at 02:30 in New York. On this day the clocks go from 02:00 to 03:00, which is 07:00 UTC.</summary>
    [Fact]
    public async Task A_crumb_runs_in_its_time_zone_when_daylight_saving_starts()
    {
        await using var cluster = new SchedulerCluster("2026-03-08 06:45");
        await cluster.StartAsync();

        await cluster.TickAsync("2026-03-08 06:50:01");
        await cluster.TickAsync("2026-03-08 07:00:01");
        await cluster.TickAsync("2026-03-08 07:10:01");

        await cluster.Log.ShouldHaveRunAsync(nameof(ScheduledCrumbs.NightlyInNewYork), "2026-03-08 07:00");
    }

    [Fact]
    public async Task A_slow_crumb_holds_up_neither_the_others_nor_the_next_tick()
    {
        await using var cluster = new SchedulerCluster("2026-07-01 11:58");
        cluster.Log.HoldSlow();
        await cluster.StartAsync();

        await cluster.TickAsync("2026-07-01 12:00:01");
        await cluster.Log.ShouldHaveRunAsync(nameof(ScheduledCrumbs.EveryFiveMinutes), "2026-07-01 12:00");
        await cluster.TickAsync("2026-07-01 12:10:01");
        await cluster.Log.ShouldHaveRunAsync(nameof(ScheduledCrumbs.EveryFiveMinutes), "2026-07-01 12:00", "2026-07-01 12:05", "2026-07-01 12:10");
        cluster.Log.RunsOf(nameof(ScheduledCrumbs.Slow)).ShouldBeEmpty();

        cluster.Log.ReleaseSlow();
        await cluster.Log.ShouldHaveRunAsync(nameof(ScheduledCrumbs.Slow), "2026-07-01 12:00");
    }

    /// <summary>
    /// The scheduler waits for the delegate of an event that is registered by hand. A silo that waited for the scheduler
    /// would not start: its call fails after 30 seconds, which is longer than this test waits.
    /// </summary>
    [Fact]
    public async Task A_silo_joins_while_a_tick_is_in_progress()
    {
        const string ByHand = nameof(ByHand);
        await using var cluster = new SchedulerCluster("2026-07-01 11:58")
        {
            Configure = static services => services.Configure<EventRegistryOptions>(static registry => registry
                .RegisterEvent(new EventModel<TimeEventAttribute, DateTime>
                {
                    CrumbKey = ByHand,
                    Event = new TimeEventAttribute("0 * * * *"),
                    Executor = static (services, occurrence) =>
                    {
                        var log = services.GetRequiredService<ScheduleLog>();
                        log.Add(ByHand, occurrence);
                        return log.Gate;
                    },
                })),
        };
        cluster.Log.HoldSlow();
        await cluster.StartAsync();
        cluster.MoveClockTo("2026-07-01 12:00:01");
        await cluster.Log.ShouldHaveRunAsync(ByHand, "2026-07-01 12:00");

        await Should.NotThrowAsync(cluster.AddSiloAsync().WaitAsync(Rendezvous.Timeout, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// The clock of the reminders is far after the start of the silos, so that they were already there at the lost tick.
    /// A clock that jumps over a tick loses it, as a silo that crashes at that moment does.
    /// </summary>
    [Fact]
    public async Task A_tick_that_is_lost_while_the_silos_run_is_made_up_for()
    {
        await using var cluster = new SchedulerCluster("2100-07-01 11:58");
        await cluster.StartAsync();

        await cluster.TickAsync("2100-07-01 12:00:01");
        await cluster.TickAsync("2100-07-01 12:20:01");

        await cluster.Log.ShouldHaveRunAsync(
            nameof(ScheduledCrumbs.EveryFiveMinutes),
            "2100-07-01 12:00", "2100-07-01 12:05", "2100-07-01 12:10", "2100-07-01 12:15", "2100-07-01 12:20");
    }

    /// <summary>
    /// The first tick of the new cluster comes at 12:10:01. What was due since the tick before it, at 12:00:01, would have
    /// run in this one without the outage too.
    /// </summary>
    [Fact]
    public async Task What_was_missed_while_no_silo_ran_is_skipped()
    {
        await using var cluster = new SchedulerCluster("2026-07-01 11:58");
        await cluster.StartAsync();
        await cluster.TickAsync("2026-07-01 12:00:01");
        await cluster.Log.ShouldHaveRunAsync(nameof(ScheduledCrumbs.EveryFiveMinutes), "2026-07-01 12:00");
        await cluster.Log.ShouldHaveRunAsync(nameof(ScheduledCrumbs.Slow), "2026-07-01 12:00");
        await cluster.StopAsync();

        cluster.MoveClockTo("2026-07-02 12:07");
        await cluster.StartAsync();
        await cluster.TickAsync("2026-07-02 12:10:01");
        await cluster.TickAsync("2026-07-02 12:20:01");

        await cluster.Log.ShouldHaveRunAsync(
            nameof(ScheduledCrumbs.EveryFiveMinutes),
            "2026-07-01 12:00", "2026-07-02 12:05", "2026-07-02 12:10", "2026-07-02 12:15", "2026-07-02 12:20");
        cluster.Log.RunsOf(nameof(ScheduledCrumbs.Slow)).ShouldBe(["2026-07-01 12:00"]);
        cluster.Log.RunsOf(nameof(ScheduledCrumbs.NightlyInNewYork)).ShouldBeEmpty();
    }
}
