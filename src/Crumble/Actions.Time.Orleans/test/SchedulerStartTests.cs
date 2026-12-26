using Moq;
using Orleans.Runtime;
using Orleans.Storage;
using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Time.Orleans.UnitTests;

/// <summary>What happens when a silo starts the scheduler, and when its ticks come.</summary>
public class SchedulerStartTests
{
    private const string ReminderName = "TimeActionsScheduling";

    [Theory]
    [InlineData("12:03:20", 10, "00:06:41")]
    [InlineData("12:10:00.500", 10, "00:00:00.500")]
    [InlineData("12:10:01", 10, "00:10:00")]
    [InlineData("12:03:20", 1, "00:00:41")]
    [InlineData("12:03:20", 60, "00:56:41")]
    public async Task The_first_tick_comes_one_second_after_the_next_full_interval(string now, int minutes, string dueTime)
    {
        var scheduler = CreateScheduler(now);
        scheduler.Settings.SchedulingInterval = TimeSpan.FromMinutes(minutes);

        await scheduler.StartAsync();

        ShouldHaveRegistered(scheduler, TimeSpan.Parse(dueTime), TimeSpan.FromMinutes(minutes));
    }

    [Fact]
    public async Task What_was_due_before_the_first_start_does_not_run()
    {
        var scheduler = CreateScheduler("12:03:20");

        await scheduler.StartAsync();
        await scheduler.TickAsync("2026-12-24 12:10:01");

        scheduler.Started.ShouldBe(["12-24 12:04", "12-24 12:05", "12-24 12:06", "12-24 12:07", "12-24 12:08", "12-24 12:09", "12-24 12:10"]);
    }

    [Fact]
    public async Task A_silo_that_starts_later_moves_neither_the_ticks_nor_the_last_one()
    {
        var scheduler = CreateScheduler("12:03:20");
        scheduler.LastTick = TestScheduler.Utc("2026-12-24 12:00:01");
        scheduler.Reminders
            .Setup(static it => it.GetReminder(It.IsAny<GrainId>(), ReminderName))
            .ReturnsAsync(Mock.Of<IGrainReminder>());

        await scheduler.StartAsync();

        scheduler.LastTick.ShouldBe(TestScheduler.Utc("2026-12-24 12:00:01"));
        scheduler.Calls.ShouldBeEmpty();
    }

    /// <summary>A silo that joins asks this first. It starts the scheduler when one of the two is missing.</summary>
    [Theory]
    [InlineData("2026-12-24 12:00:01", true, true)]
    [InlineData("2026-12-24 12:00:01", false, false)]
    [InlineData(null, true, false)]
    public async Task The_scheduler_ticks_when_it_has_a_last_tick_and_a_reminder(string? lastTick, bool hasReminder, bool expected)
    {
        var scheduler = CreateScheduler("12:03:20");
        scheduler.LastTick = lastTick is null ? null : TestScheduler.Utc(lastTick);
        scheduler.Reminders
            .Setup(static it => it.GetReminder(It.IsAny<GrainId>(), ReminderName))
            .ReturnsAsync(hasReminder ? Mock.Of<IGrainReminder>() : null!);

        (await scheduler.IsSchedulingAsync()).ShouldBe(expected);

        scheduler.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_reminder_that_is_gone_is_registered_again_and_the_last_tick_stays()
    {
        var scheduler = CreateScheduler("12:03:20");
        scheduler.LastTick = TestScheduler.Utc("2026-12-24 12:00:01");

        await scheduler.StartAsync();

        scheduler.LastTick.ShouldBe(TestScheduler.Utc("2026-12-24 12:00:01"));
        scheduler.Calls.ShouldBe(["register"]);
    }

    /// <summary>A reminder without a state would make its first tick look back before the first start.</summary>
    [Fact]
    public async Task The_first_start_remembers_its_time_before_it_registers_the_reminder()
    {
        var scheduler = CreateScheduler("12:03:20");

        await scheduler.StartAsync();

        scheduler.LastTick.ShouldBe(TestScheduler.Utc("2026-12-24 12:03:20"));
        scheduler.Calls.ShouldBe(["write", "register"]);
    }

    /// <summary>Orleans can have two activations of a grain for a moment while silos join the cluster.</summary>
    [Fact]
    public async Task Two_silos_that_start_for_the_first_time_together_both_start()
    {
        var scheduler = CreateScheduler("12:03:20.300");
        scheduler.StoredTick = TestScheduler.Utc("2026-12-24 12:03:20.200");
        scheduler.OnWrite = static () => throw new InconsistentStateException("The other silo was first.");

        await scheduler.StartAsync();

        scheduler.LastTick.ShouldBe(scheduler.StoredTick);
        scheduler.Calls.ShouldBe(["write", "read", "register"]);
    }

    [Fact]
    public async Task The_start_fails_when_the_state_cannot_be_written()
    {
        var failure = new IOException("storage");
        var scheduler = CreateScheduler("12:03:20");
        scheduler.OnWrite = () => throw failure;

        (await Should.ThrowAsync<IOException>(scheduler.StartAsync)).ShouldBeSameAs(failure);
        scheduler.Calls.ShouldBe(["write"]);
    }

    [Fact]
    public async Task The_start_fails_when_the_reminder_cannot_be_registered()
    {
        var failure = new InvalidOperationException("reminders");
        var scheduler = CreateScheduler("12:03:20");
        scheduler.Reminders
            .Setup(static it => it.RegisterOrUpdateReminder(It.IsAny<GrainId>(), It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<TimeSpan>()))
            .ThrowsAsync(failure);

        (await Should.ThrowAsync<InvalidOperationException>(scheduler.StartAsync)).ShouldBeSameAs(failure);
    }

    /// <summary>The first tick after the change still belongs to the old interval, and starts all that was due in it.</summary>
    [Theory]
    [InlineData(10, 1, "2026-12-24 12:10:01", "2026-12-24 12:11:01", 11)]
    [InlineData(1, 10, "2026-12-24 12:13:01", "2026-12-24 12:20:01", 8)]
    public async Task A_changed_interval_is_taken_at_the_next_tick(int before, int after, string lastOld, string firstNew, int minutes)
    {
        var scheduler = CreateScheduler(lastOld["2026-12-24 ".Length..]);
        scheduler.LastTick = TestScheduler.Utc(lastOld).AddMinutes(-before);
        scheduler.Settings.SchedulingInterval = TimeSpan.FromMinutes(after);

        await scheduler.TickAsync(lastOld, period: TimeSpan.FromMinutes(before));
        await scheduler.TickAsync(firstNew);

        ShouldHaveRegistered(scheduler, TestScheduler.Utc(firstNew) - TestScheduler.Utc(lastOld), TimeSpan.FromMinutes(after));
        scheduler.Calls.ShouldBe(["write", "register", "write"]);
        scheduler.Started.Count().ShouldBe(minutes);
        scheduler.Started.ShouldBeUnique();
        scheduler.AskedForSilos.ShouldBeFalse();
    }

    private static TestScheduler CreateScheduler(string now)
    {
        var scheduler = new TestScheduler("* * * * *");
        scheduler.Clock.SetUtcNow(TestScheduler.Utc($"2026-12-24 {now}"));
        return scheduler;
    }

    private static void ShouldHaveRegistered(TestScheduler scheduler, TimeSpan dueTime, TimeSpan period)
    {
        scheduler.Reminders.Verify(it => it.RegisterOrUpdateReminder(It.IsAny<GrainId>(), ReminderName, dueTime, period), Times.Once);
    }
}
