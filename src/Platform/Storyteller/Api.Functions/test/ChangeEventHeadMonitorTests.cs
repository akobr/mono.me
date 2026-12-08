using _42.Platform.Storyteller.Api.ChangeEvents;
using _42.Platform.Storyteller.ChangeEvents;

using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The head monitor of an instance and its waiting slots (spec 424-49, section 7): one poller per watched view while
// anyone waits, one head read per interval that wakes every waiter, a poller that stops with the last waiter, a failed
// poll that only skips its turn, and the slots of a project that a lease frees once.
public class ChangeEventHeadMonitorTests
{
    private const string Org = "acme";
    private const string Project = "billing";

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryChangeEventLog _log = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OnePollPerInterval_WakesEveryWaiterOfTheView()
    {
        using var monitor = Monitor();
        var waiters = Enumerable.Range(0, 3).Select(_ => monitor.WaitAsync(Org, Project, "default", 0, 0, Cancellation)).ToList();
        var other = monitor.WaitAsync(Org, Project, "staging", 0, 0, Cancellation);
        monitor.WatchedViews.ShouldBe(2);

        _time.Advance(Interval);
        _log.HeadReads.ShouldBe(2, "one read per view, whatever its waiters");
        waiters.ShouldAllBe(waiter => !waiter.IsCompleted);

        _log.Add(Org, Project, "default", ChangeEventTypes.AnnotationUpdated, "rst.a");
        _time.Advance(Interval);

        var observed = await Task.WhenAll(waiters).WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
        observed.ShouldAllBe(head => head.LastSequence == 1 && head.Poll == observed[0].Poll);
        observed[0].ConsistencyToken.ShouldNotBeNull();
        _log.HeadReads.ShouldBe(4);
        other.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task APollThatTheWaiterHasSeen_DoesNotWakeItAgain()
    {
        using var monitor = Monitor();
        _log.Add(Org, Project, "default", ChangeEventTypes.AnnotationUpdated, "rst.a");
        var keeper = monitor.WaitAsync(Org, Project, "default", 5, 0, Cancellation);

        _time.Advance(Interval);
        await UntilAsync(() => _log.HeadReads == 1);

        // the head is above 0 already, from a poll before the call: it counts
        var first = await monitor.WaitAsync(Org, Project, "default", 0, 0, Cancellation).WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
        first.LastSequence.ShouldBe(1);

        // after a read in that poll's session, only the next poll wakes it
        var next = monitor.WaitAsync(Org, Project, "default", 0, first.Poll, Cancellation);
        next.IsCompleted.ShouldBeFalse();
        _time.Advance(Interval);
        (await next.WaitAsync(TimeSpan.FromSeconds(10), Cancellation)).Poll.ShouldBeGreaterThan(first.Poll);
        keeper.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task ThePoller_StopsWithTheLastWaiter()
    {
        using var monitor = Monitor();
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        var waiters = new[]
        {
            monitor.WaitAsync(Org, Project, "default", 0, 0, first.Token),
            monitor.WaitAsync(Org, Project, "default", 0, 0, second.Token),
        };

        await first.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => waiters[0]);
        monitor.WatchedViews.ShouldBe(1);

        await second.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => waiters[1]);
        monitor.WatchedViews.ShouldBe(0);

        _time.Advance(Interval * 3);
        _log.HeadReads.ShouldBe(0, "nobody waits, so nothing is read");
    }

    [Fact]
    public async Task AFailedPoll_SkipsItsTurn_AndTheWaitersWaitOn()
    {
        using var monitor = Monitor();
        _log.Add(Org, Project, "default", ChangeEventTypes.AnnotationUpdated, "rst.a");
        _log.HeadFailure = new InvalidOperationException("The head is not available.");
        var waiter = monitor.WaitAsync(Org, Project, "default", 0, 0, Cancellation);

        _time.Advance(Interval);
        _log.HeadReads.ShouldBe(1);
        waiter.IsCompleted.ShouldBeFalse();

        _log.HeadFailure = null;
        _time.Advance(Interval);

        (await waiter.WaitAsync(TimeSpan.FromSeconds(10), Cancellation)).LastSequence.ShouldBe(1);
    }

    [Fact]
    public async Task ADisposedMonitor_StopsItsPollers_AndTakesNoWaiters()
    {
        var monitor = Monitor();
        _ = monitor.WaitAsync(Org, Project, "default", 0, 0, Cancellation);

        monitor.Dispose();
        _time.Advance(Interval * 2);

        _log.HeadReads.ShouldBe(0);
        await Should.ThrowAsync<ObjectDisposedException>(() => monitor.WaitAsync(Org, Project, "default", 0, 0, Cancellation));
    }

    [Fact]
    public void Slots_OfAProject_AreTakenUpToTheLimit_AndFreedOnce()
    {
        var slots = new ChangeEventWatchSlots(Options.Create(new ChangeEventsOptions { MaxConcurrentWatchesPerProject = 2 }));

        var first = slots.TryTake(Org, Project).ShouldNotBeNull();
        var second = slots.TryTake(Org, Project).ShouldNotBeNull();
        slots.TryTake(Org, Project).ShouldBeNull();
        slots.TryTake(Org, "payroll").ShouldNotBeNull("every project has its own");
        slots.TryTake("globex", Project).ShouldNotBeNull("every organization's project too");

        first.Dispose();
        first.Dispose();
        slots.CountOf(Org, Project).ShouldBe(1, "a lease frees its slot once");

        slots.TryTake(Org, Project).ShouldNotBeNull();
        slots.TryTake(Org, Project).ShouldBeNull();
        second.Dispose();
        slots.CountOf(Org, Project).ShouldBe(1);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (!condition())
        {
            DateTime.UtcNow.ShouldBeLessThan(deadline, "the condition did not come true");
            await Task.Delay(5, Cancellation);
        }
    }

    private ChangeEventHeadMonitor Monitor()
    {
        return new ChangeEventHeadMonitor(_log, Options.Create(new ChangeEventsOptions { WatchPollIntervalMilliseconds = (int)Interval.TotalMilliseconds }), _time);
    }
}
