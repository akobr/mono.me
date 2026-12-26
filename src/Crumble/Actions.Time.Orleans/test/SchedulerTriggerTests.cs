using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Time.Orleans.UnitTests;

/// <summary>A trigger with a problem does not affect the others.</summary>
public class SchedulerTriggerTests
{
    [Fact]
    public async Task A_wrong_expression_is_logged_and_the_others_start()
    {
        var scheduler = new TestScheduler("every noon", "0 12 * * *");

        await scheduler.TickAsync("2026-12-24 12:00:01");

        scheduler.StartedCrumbs.ShouldBe(["0 12 * * *"]);
        scheduler.Log.Entries.ShouldBe(["Warning: Unable to parse cron expression 'every noon' for crumb of key 'every noon'."]);
    }

    [Theory]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("")]
    public async Task An_unknown_time_zone_is_logged_and_the_others_start(string timeZone)
    {
        var scheduler = new TestScheduler(new TimeActionAttribute("* * * * *") { TimeZone = timeZone }, new TimeActionAttribute("0 12 * * *"));

        await scheduler.TickAsync("2026-12-24 12:00:01");

        scheduler.StartedCrumbs.ShouldBe(["0 12 * * *"]);
        scheduler.Log.Entries.ShouldBe([$"Warning: Unable to find time zone '{timeZone}' for crumb of key '* * * * *'."]);
    }

    [Fact]
    public async Task A_start_that_fails_is_logged_and_the_others_start()
    {
        var scheduler = new TestScheduler("*/5 * * * *", "0 12 * * *")
        {
            OnStart = static crumb => crumb == "*/5 * * * *" ? Task.FromException(new TimeoutException()) : Task.CompletedTask,
        };

        await scheduler.TickAsync("2026-12-24 12:00:01");

        scheduler.Occurrences.Count().ShouldBe(3);
        scheduler.Log.Entries.ShouldBe(
        [
            "Error: Unable to start crumb of key '*/5 * * * *' that is due at 2026-12-24 11:55:00Z.",
            "Error: Unable to start crumb of key '*/5 * * * *' that is due at 2026-12-24 12:00:00Z.",
        ]);
        scheduler.LastTick.ShouldBe(TestScheduler.Utc("2026-12-24 12:00:01"));
    }

    [Fact]
    public async Task A_start_that_takes_long_does_not_hold_up_the_others()
    {
        var gate = new TaskCompletionSource();
        var scheduler = new TestScheduler("*/5 * * * *", "0 12 * * *")
        {
            OnStart = crumb => crumb == "*/5 * * * *" ? gate.Task : Task.CompletedTask,
        };

        var tick = scheduler.TickAsync("2026-12-24 12:00:01");

        scheduler.StartedCrumbs.ShouldBe(["*/5 * * * *", "0 12 * * *"]);
        tick.IsCompleted.ShouldBeFalse();
        gate.SetResult();
        await tick;
    }
}
