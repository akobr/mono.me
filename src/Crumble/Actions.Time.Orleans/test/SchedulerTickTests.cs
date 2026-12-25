using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Time.Orleans.UnitTests;

/// <summary>Which occurrences a tick starts. The interval is ten minutes.</summary>
public class SchedulerTickTests
{
    private const string EveryFiveMinutes = "*/5 * * * *";

    [Fact]
    public async Task Ticks_that_follow_each_other_start_each_occurrence_once()
    {
        var scheduler = new TestScheduler(EveryFiveMinutes) { LastTick = TestScheduler.Utc("2026-12-24 11:50:01") };

        await scheduler.TickAsync("2026-12-24 12:00:01");
        await scheduler.TickAsync("2026-12-24 12:10:01", late: TimeSpan.FromMinutes(9));
        await scheduler.TickAsync("2026-12-24 12:20:01", late: TimeSpan.FromMilliseconds(3));

        scheduler.Started.ShouldBe(["12-24 11:55", "12-24 12:00", "12-24 12:05", "12-24 12:10", "12-24 12:15", "12-24 12:20"]);
        scheduler.LastTick.ShouldBe(TestScheduler.Utc("2026-12-24 12:20:01"));
        scheduler.AskedForSilos.ShouldBeFalse();
        scheduler.Log.Entries.ShouldBeEmpty();
    }

    /// <summary>The ticks come a second after the full minutes, unless something else has registered the reminder.</summary>
    [Fact]
    public async Task What_is_due_exactly_at_a_tick_belongs_to_this_tick_only()
    {
        var scheduler = new TestScheduler(EveryFiveMinutes);

        await scheduler.TickAsync("2026-12-24 12:00:00");
        scheduler.Started.ShouldBe(["12-24 11:55", "12-24 12:00"]);

        await scheduler.TickAsync("2026-12-24 12:10:00");
        scheduler.Started.ShouldBe(["12-24 11:55", "12-24 12:00", "12-24 12:05", "12-24 12:10"]);
    }

    [Fact]
    public async Task A_tick_that_is_sent_twice_starts_nothing_the_second_time()
    {
        var scheduler = new TestScheduler(EveryFiveMinutes);

        await scheduler.TickAsync("2026-12-24 12:00:01", late: TimeSpan.FromMilliseconds(800));
        await scheduler.TickAsync("2026-12-24 12:00:01", late: TimeSpan.FromMilliseconds(5));

        scheduler.Started.ShouldBe(["12-24 11:55", "12-24 12:00"]);
        scheduler.LastTick.ShouldBe(TestScheduler.Utc("2026-12-24 12:00:01"));
    }

    [Fact]
    public async Task A_tick_before_the_last_one_starts_nothing_and_changes_nothing()
    {
        var scheduler = new TestScheduler(EveryFiveMinutes) { LastTick = TestScheduler.Utc("2026-12-24 12:10:01") };

        await scheduler.TickAsync("2026-12-24 12:05:01");

        scheduler.Started.ShouldBeEmpty();
        scheduler.LastTick.ShouldBe(TestScheduler.Utc("2026-12-24 12:10:01"));
        scheduler.Log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_last_tick_that_the_storage_returns_without_its_kind_is_utc()
    {
        var lastTick = DateTime.SpecifyKind(TestScheduler.Utc("2026-12-24 12:00:01"), DateTimeKind.Unspecified);
        var scheduler = new TestScheduler(EveryFiveMinutes) { LastTick = lastTick };

        await scheduler.TickAsync("2026-12-24 12:10:01");

        scheduler.Started.ShouldBe(["12-24 12:05", "12-24 12:10"]);
    }

    [Fact]
    public async Task A_reminder_that_is_registered_again_a_little_earlier_loses_no_tick()
    {
        var scheduler = new TestScheduler(EveryFiveMinutes);

        await scheduler.TickAsync("2026-12-24 12:00:01.030");
        await scheduler.TickAsync("2026-12-24 12:10:01.600");
        await scheduler.TickAsync("2026-12-24 12:20:01.002");

        scheduler.Started.Count().ShouldBe(6);
        scheduler.AskedForSilos.ShouldBeFalse();
    }

    [Fact]
    public async Task A_tick_that_is_lost_while_the_cluster_is_up_is_made_up_for()
    {
        var scheduler = new TestScheduler(EveryFiveMinutes)
        {
            LastTick = TestScheduler.Utc("2026-12-24 12:00:01"),
            ClusterUpSince = [TestScheduler.Utc("2026-12-24 12:12:30"), TestScheduler.Utc("2026-12-20 08:00")],
        };

        await scheduler.TickAsync("2026-12-24 12:20:01");

        scheduler.Started.ShouldBe(["12-24 12:05", "12-24 12:10", "12-24 12:15", "12-24 12:20"]);
        scheduler.Log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task Not_more_than_one_lost_tick_is_made_up_for()
    {
        var scheduler = new TestScheduler(EveryFiveMinutes)
        {
            LastTick = TestScheduler.Utc("2026-12-23 12:00:01"),
            ClusterUpSince = [TestScheduler.Utc("2026-12-20 08:00")],
        };

        await scheduler.TickAsync("2026-12-24 12:20:01");

        scheduler.Started.ShouldBe(["12-24 12:05", "12-24 12:10", "12-24 12:15", "12-24 12:20"]);
        scheduler.Log.Entries.ShouldBe([SkippedBetween("2026-12-23 12:00:01Z", "2026-12-24 12:00:01Z")]);
    }

    /// <summary>
    /// The cluster was down from 11:35 to 12:05. What was due at 12:00 belongs to the tick of 12:00:01, which never came.
    /// The tick of 12:10:01 is the first one for 12:03, so nothing about it was missed.
    /// </summary>
    [Fact]
    public async Task What_was_missed_while_the_cluster_was_down_is_skipped()
    {
        var scheduler = new TestScheduler("40 11 * * *", "0 * * * *", "3 12 * * *", "10 12 * * *")
        {
            LastTick = TestScheduler.Utc("2026-12-24 11:30:01"),
            ClusterUpSince = [TestScheduler.Utc("2026-12-24 12:05")],
        };

        await scheduler.TickAsync("2026-12-24 12:10:01");

        scheduler.StartedCrumbs.ShouldBe(["10 12 * * *", "3 12 * * *"]);
        scheduler.Log.Entries.ShouldBe([SkippedBetween("2026-12-24 11:30:01Z", "2026-12-24 12:00:01Z")]);
        scheduler.LastTick.ShouldBe(TestScheduler.Utc("2026-12-24 12:10:01"));
    }

    [Fact]
    public async Task A_cluster_that_does_not_answer_counts_as_down()
    {
        var scheduler = new TestScheduler(EveryFiveMinutes)
        {
            LastTick = TestScheduler.Utc("2026-12-24 12:00:01"),
            ClusterUpSince = Enumerable.Range(0, 1).Select<int, DateTime>(static _ => throw new TimeoutException()),
        };

        await scheduler.TickAsync("2026-12-24 12:20:01");

        scheduler.Started.ShouldBe(["12-24 12:15", "12-24 12:20"]);
        scheduler.Log.Entries.ShouldBe(
        [
            "Warning: Unable to find out since when the cluster is up.",
            SkippedBetween("2026-12-24 12:00:01Z", "2026-12-24 12:10:01Z"),
        ]);
    }

    [Fact]
    public async Task A_last_tick_far_in_the_future_does_not_stop_the_schedule()
    {
        var scheduler = new TestScheduler(EveryFiveMinutes) { LastTick = TestScheduler.Utc("2027-12-24 12:00:01") };

        await scheduler.TickAsync("2026-12-24 12:20:01");

        scheduler.Started.ShouldBe(["12-24 12:15", "12-24 12:20"]);
        scheduler.LastTick.ShouldBe(TestScheduler.Utc("2026-12-24 12:20:01"));
        scheduler.Log.Entries.ShouldHaveSingleItem().ShouldContain("A clock was wrong.");
    }

    [Fact]
    public async Task A_tick_without_a_state_starts_what_was_due_in_the_last_interval()
    {
        var scheduler = new TestScheduler(EveryFiveMinutes);

        await scheduler.TickAsync("2026-12-24 12:20:01");

        scheduler.Started.ShouldBe(["12-24 12:15", "12-24 12:20"]);
        scheduler.Log.Entries.ShouldBeEmpty();
    }

    /// <summary>After a crash of all silos a new one is active some twenty seconds after its start.</summary>
    [Fact]
    public async Task A_silo_that_was_still_joining_at_the_lost_tick_counts_as_down()
    {
        var scheduler = new TestScheduler(EveryFiveMinutes)
        {
            LastTick = TestScheduler.Utc("2026-12-24 09:00:01"),
            ClusterUpSince = [TestScheduler.Utc("2026-12-24 12:09:41")],
        };

        await scheduler.TickAsync("2026-12-24 12:20:01");

        scheduler.Started.ShouldBe(["12-24 12:15", "12-24 12:20"]);
        scheduler.Log.Entries.ShouldBe([SkippedBetween("2026-12-24 09:00:01Z", "2026-12-24 12:10:01Z")]);
    }

    /// <summary>
    /// Otherwise the crumbs of this tick would start again when the scheduler moves to another silo. The storage has kept
    /// the tick before, or the write has succeeded and only its answer was lost.
    /// </summary>
    [Theory]
    [InlineData("2026-12-24 11:50:01", "write", "read", "write")]
    [InlineData(null, "write", "read", "write")]
    [InlineData("2026-12-24 12:00:01", "write", "read")]
    public async Task A_write_that_fails_is_tried_once_more(string? stored, params string[] calls)
    {
        var writes = 0;
        var scheduler = new TestScheduler(EveryFiveMinutes)
        {
            StoredTick = stored is null ? null : TestScheduler.Utc(stored),
            OnWrite = () => ++writes == 1 ? throw new IOException("storage") : Task.CompletedTask,
        };

        await scheduler.TickAsync("2026-12-24 12:00:01");

        scheduler.Calls.ShouldBe(calls);
        scheduler.LastTick.ShouldBe(TestScheduler.Utc("2026-12-24 12:00:01"));
        scheduler.Started.ShouldBe(["12-24 11:55", "12-24 12:00"]);
        scheduler.Log.Entries.ShouldBe(["Warning: Unable to write the last tick of the time triggers, trying it once more."]);
    }

    [Fact]
    public async Task A_storage_that_fails_does_not_stop_the_crumbs_and_does_not_start_them_again()
    {
        var failure = new IOException("storage");
        var scheduler = new TestScheduler(EveryFiveMinutes) { OnWrite = () => throw failure };

        (await Should.ThrowAsync<IOException>(() => scheduler.TickAsync("2026-12-24 12:00:01"))).ShouldBeSameAs(failure);
        scheduler.OnWrite = static () => Task.CompletedTask;
        await scheduler.TickAsync("2026-12-24 12:10:01");

        scheduler.Started.ShouldBe(["12-24 11:55", "12-24 12:00", "12-24 12:05", "12-24 12:10"]);
    }

    private static string SkippedBetween(string start, string end)
    {
        return $"Warning: Time triggers that were due after {start} and not after {end} are skipped, because the scheduler did not tick.";
    }
}
