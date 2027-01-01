using _42.Crumble.Testing;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Message.AzureStorageQueue.UnitTests;

/// <summary>
/// What a host of one process needs and Orleans has by itself: an end of the wait for a crumb, and no poll while no crumb can
/// run.
/// </summary>
public class OneProcessTests
{
    private static readonly TimeSpan Min = TimeSpan.FromMilliseconds(100);

    private readonly TaskCompletionSource _end = new();
    private readonly HostState _host = new();
    private readonly Polling _polling;

    public OneProcessTests()
    {
        _polling = new Polling { Host = _host };
    }

    [Fact]
    public async Task A_crumb_that_does_not_end_counts_as_failed_after_the_visibility_timeout()
    {
        using var runs = new MetricRecorder(Telemetry.Events);
        _polling.With("good").With("endless", _ => _end.Task);
        var id = _polling.Queue.Put("text");

        var poll = _polling.Poll();
        _polling.Clock.Advance(_polling.Settings.VisibilityTimeout - TimeSpan.FromSeconds(1));
        poll.IsCompleted.ShouldBeFalse();
        _polling.Clock.Advance(TimeSpan.FromSeconds(1));
        await End(poll);

        // the message comes again, and only for this crumb
        _polling.ProgressOf(id).Left.ShouldBe(["endless"]);
        _polling.Queue.Bodies.ShouldHaveSingleItem();
        runs.Outcomes.ShouldBe(["success", "failure"]);
        var warning = _polling.Log.Warnings.ShouldHaveSingleItem();
        warning.ShouldContain("The crumb 'endless' has not ended within 00:15:00");
        warning.ShouldContain("a crumb that has begun goes on");
        warning.ShouldContain("The VisibilityTimeout must be longer than the longest crumb");
    }

    [Fact]
    public async Task A_crumb_has_to_begin_within_the_visibility_timeout()
    {
        var turnLimit = CancellationToken.None;
        _polling.With("slow", _ =>
        {
            turnLimit = GetTurnLimit();
            return _end.Task;
        });
        _polling.Queue.Put("text");

        var poll = _polling.Poll();
        _polling.Clock.Advance(_polling.Settings.VisibilityTimeout - TimeSpan.FromSeconds(1));
        turnLimit.IsCancellationRequested.ShouldBeFalse();
        _polling.Clock.Advance(TimeSpan.FromSeconds(1));
        turnLimit.IsCancellationRequested.ShouldBeTrue();
        await End(poll);
    }

    [Fact]
    public async Task A_message_whose_crumb_never_ends_goes_to_the_poison_queue_after_its_last_delivery()
    {
        _polling.With("endless", _ => _end.Task);
        _polling.Queue.Put("text", deliveries: 2);

        await PollPastTheLimit();

        _polling.Queue.Bodies.ShouldBeEmpty();
        _polling.PoisonQueue.Bodies.ShouldHaveSingleItem()!.ToString().ShouldBe("text");
    }

    [Fact]
    public async Task A_crumb_keeps_its_scoped_services_until_it_ends_itself()
    {
        _polling.With("slow", _ => _end.Task);
        _polling.Queue.Put("text");

        await PollPastTheLimit();

        var service = _polling.ScopedServices.ShouldHaveSingleItem();
        service.IsDisposed.ShouldBeFalse();
        _end.SetResult();
        service.IsDisposed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_crumb_that_fails_when_nobody_waits_for_it_any_more_is_logged_all_the_same()
    {
        _polling.With("slow", _ => _end.Task);
        _polling.Queue.Put("text");

        await PollPastTheLimit();
        _end.SetException(new InvalidOperationException("late"));

        _polling.Log.Warnings.Count().ShouldBe(2);
        _polling.Log.Warnings.Last().ShouldContain("The crumb 'slow' failed for the message 'orders-1'");
    }

    [Fact]
    public async Task A_crumb_that_fails_in_time_is_logged_with_its_own_failure()
    {
        _polling.With("bad", static _ => throw new TimeoutException("of its own"));
        _polling.Queue.Put("text");

        await _polling.Poll();

        _polling.Log.Warnings.ShouldHaveSingleItem().ShouldContain("The crumb 'bad' failed for the message");
    }

    [Fact]
    public async Task On_Orleans_only_the_response_timeout_ends_a_crumb()
    {
        var turnLimit = new CancellationToken(canceled: true);
        var polling = new Polling { Host = null }.With("slow", _ =>
        {
            turnLimit = GetTurnLimit();
            return _end.Task;
        });
        polling.Queue.Put("text");

        var poll = polling.Poll();
        polling.Clock.Advance(TimeSpan.FromDays(7));
        poll.IsCompleted.ShouldBeFalse();
        turnLimit.CanBeCanceled.ShouldBeFalse();

        _end.SetResult();
        await End(poll);
        polling.Queue.Bodies.ShouldBeEmpty();
        polling.Log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_message_that_would_expire_while_a_crumb_holds_up_the_next_poll_goes_to_the_poison_queue_after_its_first_failure()
    {
        // without a response timeout a crumb can hold up the poll for a visibility timeout
        var nextPoll = _polling.Settings.VisibilityTimeout + _polling.Settings.PoolingMaxInterval + _polling.Settings.VisibilityTimeout;
        _polling.With("bad", static _ => throw new InvalidOperationException("bad"));
        _polling.Queue.Put("long", timeToLive: nextPoll + TimeSpan.FromSeconds(1));
        _polling.Queue.Put("short", timeToLive: nextPoll);

        await _polling.Poll();

        _polling.Queue.Bodies.ShouldHaveSingleItem()!.ToString().ShouldBe("long");
        _polling.PoisonQueue.Bodies.ShouldHaveSingleItem()!.ToString().ShouldBe("short");
    }

    [Fact]
    public async Task No_message_is_received_while_no_crumb_can_run()
    {
        _polling.With("crumb");
        _polling.Queue.Put("text");
        _host.TakesCalls = false;

        // the host is asked again soon, also after a long time, and nothing is asked from the queue
        for (var poll = 0; poll < 5; poll++)
        {
            (await _polling.Poll()).ShouldBe(Min);
        }

        _polling.Queue.Polls.ShouldBeEmpty();

        _host.TakesCalls = true;
        await _polling.Poll();
        _polling.Runs.ShouldBe(["crumb:text"]);
        _polling.Queue.Bodies.ShouldBeEmpty();
        _polling.Log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_host_is_not_asked_without_a_pause_when_the_settings_have_almost_none()
    {
        // a pause of less than a millisecond is none, and without a call to the queue nothing else would hold up the loop
        _polling.With("crumb").Settings.PoolingMinInterval = TimeSpan.FromTicks(1);
        _host.TakesCalls = false;

        (await _polling.Poll()).ShouldBe(Min);
    }

    private static CancellationToken GetTurnLimit() => RunningCrumbContext.Current.ShouldBeOfType<CrumbExecutionContext>().TurnLimit;

    /// <summary>Waits for the end of a poll, which would never come without the limit.</summary>
    private static Task End(Task poll) => poll.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

    private async Task PollPastTheLimit()
    {
        var poll = _polling.Poll();
        _polling.Clock.Advance(_polling.Settings.VisibilityTimeout);
        await End(poll);
    }
}
