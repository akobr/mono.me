using _42.Crumble.Testing;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Time.UnitTests;

/// <summary>A timer, a clock, a process and a host that do not do what the scheduler expects.</summary>
public class ClockTests
{
    private const string EveryMinute = "* * * * *";

    [Fact]
    public async Task A_timer_that_fires_early_starts_nothing_before_its_time_and_nothing_twice()
    {
        await using var scheduler = new TestScheduler("2026-12-24 11:59:50", "0 12 * * *");
        await scheduler.StartAsync();
        scheduler.Clock.Set("2026-12-24 11:59:49.995");

        await scheduler.Clock.PassPauseAsync();
        scheduler.Started.ShouldBeEmpty();
        scheduler.Clock.Pause.ShouldBe(TimeSpan.FromMilliseconds(5));

        await scheduler.Clock.PassPauseAsync();
        scheduler.Started.ShouldBe(["12-24 12:00"]);

        await scheduler.Clock.RunUntilAsync("2026-12-24 12:02:00");
        scheduler.Started.ShouldBe(["12-24 12:00"]);
    }

    [Fact]
    public async Task A_short_pause_of_the_process_is_made_up_for()
    {
        await using var scheduler = new TestScheduler("2026-12-24 12:00:10", "*/5 * * * *", "3 12 * * *");
        await scheduler.StartAsync();

        scheduler.Clock.Set("2026-12-24 12:09:35");
        await scheduler.Clock.PassPauseAsync();

        scheduler.Started.Order().ShouldBe(["12-24 12:03", "12-24 12:05", "12-24 12:10"]);
        scheduler.Log.Entries.ShouldBeEmpty();
    }

    /// <summary>A timer does not see that the computer was suspended, so it fires only after the rest of its pause.</summary>
    [Fact]
    public async Task After_a_long_pause_of_the_process_only_the_last_ten_minutes_are_made_up_for()
    {
        await using var scheduler = new TestScheduler("2026-12-24 12:00:10", "*/5 * * * *");
        await scheduler.StartAsync();

        scheduler.Clock.Set("2026-12-24 14:59:30");
        await scheduler.Clock.PassPauseAsync();
        await scheduler.Clock.RunUntilAsync("2026-12-24 15:06:00");

        scheduler.Started.ShouldBe(["12-24 14:55", "12-24 15:00", "12-24 15:05"]);
        scheduler.Log.Entries.ShouldBe([SkippedBetween("2026-12-24 12:00:10Z", "2026-12-24 14:50:00Z")]);
    }

    [Fact]
    public async Task While_the_host_takes_no_calls_nothing_starts_and_nothing_is_lost()
    {
        var takesCalls = false;
        await using var scheduler = new TestScheduler("2026-12-24 12:00:10", EveryMinute) { OnTakesCalls = () => takesCalls };
        await scheduler.StartAsync();

        await scheduler.Clock.RunUntilAsync("2026-12-24 12:03:15");
        scheduler.Started.ShouldBeEmpty();

        takesCalls = true;
        await scheduler.Clock.PassPauseAsync();
        scheduler.Started.ShouldBe(["12-24 12:01", "12-24 12:02", "12-24 12:03"]);

        await scheduler.Clock.RunUntilAsync("2026-12-24 12:04:00");
        scheduler.Started.Last().ShouldBe("12-24 12:04");
        scheduler.Log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task What_a_host_missed_for_too_long_is_skipped_with_one_warning()
    {
        var takesCalls = false;
        await using var scheduler = new TestScheduler("2026-12-24 12:00:10", "*/5 * * * *") { OnTakesCalls = () => takesCalls };
        await scheduler.StartAsync();
        await scheduler.Clock.RunUntilAsync("2026-12-24 12:31:00");

        takesCalls = true;
        await scheduler.Clock.PassPauseAsync();
        await scheduler.Clock.RunUntilAsync("2026-12-24 12:36:00");

        scheduler.Started.ShouldBe(["12-24 12:25", "12-24 12:30", "12-24 12:35"]);
        scheduler.Log.Entries.ShouldBe([SkippedBetween("2026-12-24 12:00:10Z", "2026-12-24 12:21:30Z")]);
    }

    /// <summary>After the pause of 30 seconds, the last look is 9 minutes and 59 seconds ahead.</summary>
    [Fact]
    public async Task A_clock_that_goes_back_by_less_than_ten_minutes_starts_nothing_twice()
    {
        await using var scheduler = new TestScheduler("2026-12-24 12:00:10", EveryMinute);
        await scheduler.StartAsync();
        await scheduler.Clock.RunUntilAsync("2026-12-24 12:02:30");

        scheduler.Clock.Set("2026-12-24 11:52:01");
        await scheduler.Clock.PassPauseAsync();
        await scheduler.Clock.RunUntilAsync("2026-12-24 12:04:00");

        scheduler.Started.ShouldBe(["12-24 12:01", "12-24 12:02", "12-24 12:03", "12-24 12:04"]);
        scheduler.Delays.ShouldAllBe(static delay => delay == TimeSpan.Zero);
        scheduler.Log.Entries.ShouldBeEmpty();
    }

    /// <summary>After the pause of 30 seconds, the last look is 10 minutes and 1 second ahead.</summary>
    [Fact]
    public async Task A_clock_that_was_more_than_ten_minutes_ahead_does_not_stop_the_schedule()
    {
        await using var scheduler = new TestScheduler("2026-12-24 12:10:41", EveryMinute);
        await scheduler.StartAsync();

        scheduler.Clock.Set("2026-12-24 12:00:21");
        await scheduler.Clock.PassPauseAsync();
        await scheduler.Clock.RunUntilAsync("2026-12-24 12:02:00");

        scheduler.Started.ShouldBe(["12-24 12:01", "12-24 12:02"]);
        scheduler.Log.Entries.ShouldBe(
            ["Warning: The last look at the time events was at 2026-12-24 12:10:41Z, which is after 2026-12-24 12:00:40Z. A clock was wrong, and the schedule goes on from now."]);
    }

    private static string SkippedBetween(string start, string end)
    {
        return $"Warning: Time events that were due after {start} and not after {end} are skipped, because the process was paused or its host took no calls.";
    }
}
