using _42.Platform.Storyteller.Sdk.Configuring.Polling;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Storyteller.Sdk.Configuring.UnitTests.Polling;

public sealed class PollScheduleTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));

    // The jitter's r: 0.5 makes a normal delay the interval itself, and lengthens the others by 5 %.
    private double _random = 0.5;

    [Fact]
    public void TheDefault_IsTwoMinutes()
    {
        PollSchedule.DefaultInterval.ShouldBe(TimeSpan.FromMinutes(2));
    }

    [Theory]
    [InlineData(0.0, 108)]
    [InlineData(0.25, 114)]
    [InlineData(0.5, 120)]
    [InlineData(0.999999, 132)]
    public void WithoutAFailure_TheDelayIsTheInterval_WithinTenPercent(double random, double seconds)
    {
        _random = random;

        Next(Schedule()).TotalSeconds.ShouldBe(seconds, 0.001);
    }

    // A poll that takes no time: tries after 15, 30 and 60 s, then the interval.
    [Fact]
    public void AfterATemporaryFailure_TheTriesComeSooner_ThenAtTheIntervalAgain()
    {
        _random = 0;
        var schedule = Schedule();

        Fail(schedule).ShouldBe(TimeSpan.FromSeconds(15));
        Advance(15);
        Fail(schedule).ShouldBe(TimeSpan.FromSeconds(15));
        Advance(15);
        Fail(schedule).ShouldBe(TimeSpan.FromSeconds(30));
        Advance(30);
        Fail(schedule).ShouldBe(TimeSpan.FromSeconds(108));
        Advance(108);
        Fail(schedule).ShouldBe(TimeSpan.FromSeconds(108));
    }

    // Whatever the jitter: two more tries within the 60 s that a worker waits for its subscriptions, the second one after
    // an outage of 30 s.
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    [InlineData(0.999999)]
    public void TheSecondRetry_ComesAfter30Seconds_AndBefore60(double random)
    {
        _random = random;
        var schedule = Schedule();
        var first = Fail(schedule);
        _time.Advance(first);

        var second = first + Fail(schedule);

        first.ShouldBeInRange(TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(16.5));
        second.ShouldBeInRange(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(33));
    }

    // Three failed polls open the circuit of the default options for 30 s, and the poll after them must not meet it open.
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.999999)]
    public void ThePollAfterTheThirdFailure_WaitsForTheBreakOfTheCircuit(double random)
    {
        _random = random;
        var schedule = Schedule();
        _time.Advance(Fail(schedule));
        _time.Advance(Fail(schedule));

        Fail(schedule).ShouldBeGreaterThanOrEqualTo(new StorytellerConfigurationOptions().Resilience.BreakDuration);
    }

    // Refreshes that the application asks for while the platform is away: a step is a time, not a count.
    [Fact]
    public void ManyFailuresAtOnce_DoNotUseUpTheSteps()
    {
        _random = 0;
        var schedule = Schedule();

        for (var attempt = 0; attempt < 10; attempt++)
        {
            Fail(schedule).ShouldBe(TimeSpan.FromSeconds(15));
        }
    }

    [Fact]
    public void ASuccess_EndsTheRetries_AndTheNextFailureStartsThemAgain()
    {
        _random = 0;
        var schedule = Schedule();
        Fail(schedule);
        Advance(300);
        Fail(schedule).ShouldBe(TimeSpan.FromSeconds(108));

        schedule.Record(isTransientFailure: false);

        Next(schedule).ShouldBe(TimeSpan.FromSeconds(108));
        Advance(300);
        Fail(schedule).ShouldBe(TimeSpan.FromSeconds(15));
    }

    // Also with the jitter: a retry comes no later than the normal poll.
    [Theory]
    [InlineData(1, 0.0, 0.9)]
    [InlineData(10, 0.5, 10)]
    [InlineData(15, 0.0, 13.5)]
    [InlineData(16, 0.999999, 16.5)]
    [InlineData(20, 0.0, 15)]
    public void ARetry_NeverComesLaterThanTheInterval(int interval, double random, double seconds)
    {
        _random = random;

        Fail(Schedule(TimeSpan.FromSeconds(interval))).TotalSeconds.ShouldBe(seconds, 0.001);
    }

    [Fact]
    public void AChangeOfTheSystemTime_MovesNoStep()
    {
        _random = 0;
        var time = new SteppedTimeProvider();
        var schedule = new PollSchedule(PollSchedule.DefaultInterval, time, () => _random);
        schedule.Record(isTransientFailure: true);

        time.UtcNow += TimeSpan.FromDays(1);

        schedule.NextDelay(TimeSpan.Zero).ShouldBe(TimeSpan.FromSeconds(15));
    }

    // After a failure and after a success: the platform asked every read to wait.
    [Theory]
    [InlineData(true, 0.0, 45, 45)]
    [InlineData(true, 1.0, 45, 49.5)]
    [InlineData(true, 0.0, 5, 15)]
    [InlineData(true, 0.0, 600, 600)]
    [InlineData(false, 0.0, 45, 108)]
    [InlineData(false, 0.0, 600, 600)]
    [InlineData(false, 1.0, 600, 660)]
    public void NothingComesBeforeTheEndOfARetryAfter(bool isFailing, double random, int pause, double seconds)
    {
        _random = random;
        var schedule = Schedule();
        schedule.Record(isFailing);

        schedule.NextDelay(TimeSpan.FromSeconds(pause)).TotalSeconds.ShouldBe(seconds, 0.001);
    }

    // A timer cuts off what is below a millisecond.
    [Fact]
    public void ARetryAfter_IsRoundedUpToAWholeMillisecond()
    {
        _random = 0;

        Schedule().NextDelay(TimeSpan.FromSeconds(300) + TimeSpan.FromTicks(1)).ShouldBe(TimeSpan.FromMilliseconds(300_001));
    }

    // Another read of the application got it after the wait had begun.
    [Fact]
    public async Task TheWait_LastsUntilTheEndOfARetryAfterThatCameMeanwhile()
    {
        _random = 0;
        var end = _time.GetUtcNow();
        var wait = Schedule().DelayAsync(() => end - _time.GetUtcNow(), TestContext.Current.CancellationToken);
        end += TimeSpan.FromSeconds(300);

        Advance(108);
        wait.IsCompleted.ShouldBeFalse();
        Advance(191.999);
        wait.IsCompleted.ShouldBeFalse();
        Advance(0.001);

        await wait.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(45 * 24, 0.999999)]
    [InlineData(1_000_000, 0.0)]
    public void TheDelay_StaysWithinWhatASystemTimerTakes(int hours, double random)
    {
        _random = random;
        var limit = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

        var delay = Next(Schedule(TimeSpan.FromHours(hours)));

        delay.ShouldBeLessThanOrEqualTo(limit);
        delay.ShouldBeGreaterThan(TimeSpan.FromDays(40));
        Next(Schedule(TimeSpan.MaxValue)).ShouldBe(limit);
        Schedule().NextDelay(TimeSpan.MaxValue).ShouldBe(limit);
        using var timer = TimeProvider.System.CreateTimer(_ => { }, null, delay, Timeout.InfiniteTimeSpan);
    }

    private static TimeSpan Next(PollSchedule schedule)
    {
        return schedule.NextDelay(TimeSpan.Zero);
    }

    private static TimeSpan Fail(PollSchedule schedule)
    {
        schedule.Record(isTransientFailure: true);
        return Next(schedule);
    }

    private PollSchedule Schedule(TimeSpan? interval = null)
    {
        return new PollSchedule(interval ?? PollSchedule.DefaultInterval, _time, () => _random);
    }

    private void Advance(double seconds)
    {
        _time.Advance(TimeSpan.FromSeconds(seconds));
    }

    // A system time that a test sets, over a counter that stands still.
    private sealed class SteppedTimeProvider : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 26, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            return UtcNow;
        }

        public override long GetTimestamp()
        {
            return 0;
        }
    }
}
