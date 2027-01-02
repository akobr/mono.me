using _42.Crumble.Testing;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Time.UnitTests;

public class StopTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task After_the_stop_nothing_starts()
    {
        await using var scheduler = new TestScheduler("2026-12-24 11:59:50", "* * * * *");
        await scheduler.StartAsync();

        await scheduler.StopAsync().WaitAsync(Limit, TestContext.Current.CancellationToken);
        scheduler.Clock.Advance(TimeSpan.FromMinutes(5));

        scheduler.Started.ShouldBeEmpty();
        scheduler.Log.Entries.ShouldBeEmpty();
    }

    /// <summary>The host stops one service after the other, and another one can wait for its work until the shutdown is over.</summary>
    [Fact]
    public async Task After_the_signal_of_the_stop_nothing_starts()
    {
        await using var scheduler = new TestScheduler("2026-12-24 11:59:50", "* * * * *");
        await scheduler.StartAsync();

        scheduler.StopApplication();
        scheduler.Clock.Advance(TimeSpan.FromMinutes(5));
        await scheduler.StopAsync().WaitAsync(Limit, TestContext.Current.CancellationToken);

        scheduler.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_stop_waits_for_the_crumbs_that_are_due()
    {
        var gate = new TaskCompletionSource();
        await using var scheduler = new TestScheduler("2026-12-24 12:00:10", "* * * * *") { OnStart = (_, _) => gate.Task };
        await StartLookAt("2026-12-24 12:03:00", scheduler);

        var stop = scheduler.StopAsync();
        stop.IsCompleted.ShouldBeFalse();

        gate.SetResult();
        await stop.WaitAsync(Limit, TestContext.Current.CancellationToken);
        scheduler.Started.ShouldBe(["12-24 12:01", "12-24 12:02", "12-24 12:03"]);
        scheduler.Log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_stop_waits_only_as_long_as_it_may()
    {
        var gate = new TaskCompletionSource();
        await using var scheduler = new TestScheduler("2026-12-24 12:00:10", "* * * * *") { OnStart = (_, _) => gate.Task };
        await StartLookAt("2026-12-24 12:01:00", scheduler);

        await scheduler.StopAsync(new CancellationToken(canceled: true)).WaitAsync(Limit, TestContext.Current.CancellationToken);

        scheduler.Log.Entries.ShouldBe(["Warning: The application stops before all crumbs that are due have started. Those that are left are lost."]);
        gate.SetResult();
    }

    /// <summary>
    /// Another service can use up the time of the shutdown. The schedule ends on another thread, a moment after the stop, so a
    /// single stop could miss a wrong warning.
    /// </summary>
    [Fact]
    public async Task A_stop_without_time_logs_nothing_when_no_crumb_is_left()
    {
        for (var i = 0; i < 50; i++)
        {
            await using var scheduler = new TestScheduler("2026-12-24 12:00:10", "0 18 * * *");
            await scheduler.StartAsync();
            await scheduler.Clock.PassPauseAsync();

            await scheduler.StopAsync(new CancellationToken(canceled: true)).WaitAsync(Limit, TestContext.Current.CancellationToken);

            scheduler.Log.Entries.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task After_a_dispose_without_a_stop_it_does_not_look_at_the_clock_again()
    {
        var looks = 0;
        await using var scheduler = new TestScheduler("2026-12-24 11:59:50", "* * * * *") { OnTakesCalls = () => ++looks > 0 };
        await scheduler.StartAsync();

        await scheduler.DisposeServicesAsync();
        scheduler.Clock.Advance(TimeSpan.FromMinutes(5)); // fires the timers itself, before it returns

        looks.ShouldBe(1);
    }

    /// <summary>Starts the scheduler, and lets its next look begin at <paramref name="time"/> and wait for a crumb.</summary>
    private static async Task StartLookAt(string time, TestScheduler scheduler)
    {
        var begun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = scheduler.OnStart;
        scheduler.OnStart = (crumb, services) =>
        {
            begun.TrySetResult();
            return start(crumb, services);
        };

        await scheduler.StartAsync();
        scheduler.Clock.SetUtcNow(TestClock.Utc(time));
        await begun.Task.WaitAsync(Limit, TestContext.Current.CancellationToken);
    }
}
