using _42.Crumble.Testing;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Time.UnitTests;

/// <summary>When the scheduler looks at the clock while nothing goes wrong, and what it starts then.</summary>
public class ScheduleTests
{
    [Fact]
    public async Task Each_occurrence_starts_once_and_at_its_time()
    {
        await using var scheduler = new TestScheduler("2026-12-24 11:58:10", "*/5 * * * *", "2 12 * * *");

        await scheduler.StartAsync();
        await scheduler.Clock.RunUntilAsync("2026-12-24 12:12:00");

        scheduler.Started.ShouldBe(["12-24 12:00", "12-24 12:02", "12-24 12:05", "12-24 12:10"]);
        scheduler.Delays.ShouldAllBe(static delay => delay == TimeSpan.Zero);
        scheduler.Occurrences.ShouldAllBe(static occurrence => occurrence.Kind == DateTimeKind.Utc);
        scheduler.Log.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("11:59:48.250", "00:00:11.750")]
    [InlineData("11:59:30", "00:00:30")]
    [InlineData("11:00:00", "00:00:30")]
    public async Task It_waits_for_the_next_event_but_not_longer_than_30_seconds(string now, string pause)
    {
        await using var scheduler = new TestScheduler($"2026-12-24 {now}", "0 12 * * *", "0 18 * * *");

        await scheduler.StartAsync();

        scheduler.Clock.Pause.ShouldBe(TimeSpan.Parse(pause));
    }

    [Fact]
    public async Task What_was_due_before_the_start_is_skipped()
    {
        await using var scheduler = new TestScheduler("2026-12-24 12:00:00", "* * * * *");

        await scheduler.StartAsync();
        scheduler.Started.ShouldBeEmpty();

        await scheduler.Clock.RunUntilAsync("2026-12-24 12:01:00");
        scheduler.Started.ShouldBe(["12-24 12:01"]);
    }

    /// <summary>The other services of the application can need some time for their start.</summary>
    [Fact]
    public async Task What_is_due_while_the_application_starts_is_not_lost()
    {
        await using var scheduler = new TestScheduler("2026-12-24 11:59:50", "* * * * *");

        await scheduler.StartAsync(startedAt: "2026-12-24 12:01:15");

        scheduler.Started.ShouldBe(["12-24 12:00", "12-24 12:01"]);
    }

    /// <summary>On these days the clocks of New York go from 02:00 to 03:00, and from 02:00 to 01:00.</summary>
    [Theory]
    [InlineData("2026-03-08 06:00:10", "30 2 * * *", "03-08 07:00")]
    [InlineData("2026-11-01 04:45:10", "30 1 * * *", "11-01 05:30")]
    [InlineData("2026-11-01 04:45:10", "*/30 1 * * *", "11-01 05:00", "11-01 05:30", "11-01 06:00", "11-01 06:30")]
    public async Task A_change_of_daylight_saving_starts_each_occurrence_at_its_time_too(string now, string cron, params string[] expected)
    {
        await using var scheduler = new TestScheduler(now, new TimeEventAttribute(cron) { TimeZone = "America/New_York" });

        await scheduler.StartAsync();
        await scheduler.Clock.RunUntilAsync($"{now.Split(' ')[0]} 08:00");

        scheduler.Started.ShouldBe(expected);
        scheduler.Delays.ShouldAllBe(static delay => delay == TimeSpan.Zero);
    }

    [Fact]
    public async Task An_event_with_a_problem_is_logged_once_and_the_others_start()
    {
        await using var scheduler = new TestScheduler(
            "2026-12-24 11:55:00",
            new TimeEventAttribute("every noon"),
            new TimeEventAttribute("* * * * *") { TimeZone = "Mars/Olympus_Mons" },
            new TimeEventAttribute("0 12 * * *"));

        await scheduler.StartAsync();
        await scheduler.Clock.RunUntilAsync("2026-12-24 12:01:00");

        scheduler.StartedCrumbs.ShouldBe(["0 12 * * *"]);
        scheduler.Log.Entries.ShouldBe(
        [
            "Warning: Unable to parse cron expression 'every noon' for crumb of key 'every noon'.",
            "Warning: Unable to find time zone 'Mars/Olympus_Mons' for crumb of key '* * * * *'.",
        ]);
    }
}
