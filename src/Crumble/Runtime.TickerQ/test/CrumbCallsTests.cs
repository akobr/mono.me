using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.TickerQ.UnitTests;

/// <summary>The order of the calls, and the calls that would wait for themselves. Each letter is a synchronised crumb.</summary>
public class CrumbCallsTests
{
    private readonly CrumbCalls _calls = new(maxRunningStarts: 2);

    [Fact]
    public async Task A_call_that_waits_for_a_crumb_above_it_is_refused()
    {
        var a = await Add("A");
        var b = await Add("B");
        var otherB = await Add("B", a); // A waits for B now

        (await Should.ThrowAsync<InvalidOperationException>(() => Add("A", b))).Message.ShouldContain("'A'");

        _calls.End(b);
        otherB.Turn.IsCompleted.ShouldBeTrue();
        await Should.ThrowAsync<InvalidOperationException>(() => Add("A", otherB));
        await Should.ThrowAsync<InvalidOperationException>(() => Add("A", a));
    }

    [Fact]
    public async Task A_call_that_its_caller_did_not_wait_for_holds_nobody_up()
    {
        var b = await Add("B");
        var a = await Add("A");
        var leftBehind = await Add("B", a);
        var nextA = await Add("A");
        _calls.End(a); // although its call of B still waits
        nextA.Turn.IsCompleted.ShouldBeTrue();

        var wanted = await Add("A", b);

        wanted.Turn.IsCompleted.ShouldBeFalse();
        _calls.End(nextA);
        wanted.Turn.IsCompleted.ShouldBeTrue();
        _calls.End(b);
        leftBehind.Turn.IsCompleted.ShouldBeTrue();
    }

    [Fact]
    public async Task A_crumb_between_two_that_has_ended_holds_nobody_up()
    {
        var b = await Add("B");
        var a = await Add("A");
        var between = await Add("between", a, isSynchronized: false);
        await Add("B", between);
        _calls.End(between);

        (await Add("A", b)).Turn.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task A_call_that_is_taken_back_gives_its_place_to_the_next_one()
    {
        var first = await Add("A");
        var second = await Add("A");
        var third = await Add("A");

        _calls.TryTakeBack(second).ShouldBeTrue();
        _calls.TryBegin(second).ShouldBeFalse();
        third.Turn.IsCompleted.ShouldBeFalse();

        _calls.TryBegin(first).ShouldBeTrue();
        _calls.TryBegin(first).ShouldBeFalse();
        _calls.TryTakeBack(first).ShouldBeFalse();
        _calls.End(first);
        third.Turn.IsCompleted.ShouldBeTrue();
    }

    [Fact]
    public async Task Starts_get_their_turn_one_by_one_up_to_the_limit()
    {
        var starts = new List<CrumbCall>();

        foreach (var _ in Enumerable.Range(0, 6))
        {
            starts.Add(await Add("A", isSynchronized: false, isAwaited: false));
        }

        GetTurns().ShouldBe([0, 1]);

        _calls.End(starts[1]);
        GetTurns().ShouldBe([0, 1, 2]);

        _calls.TryTakeBack(starts[4]).ShouldBeTrue(); // it waits, so its end is no place for another one
        GetTurns().ShouldBe([0, 1, 2]);

        _calls.End(starts[0]);
        _calls.End(starts[2]);
        GetTurns().ShouldBe([0, 1, 2, 3, 5]);

        _calls.End(starts[3]);
        _calls.End(starts[5]);
        (await Add("A", isSynchronized: false, isAwaited: false)).Turn.IsCompleted.ShouldBeTrue();

        IEnumerable<int> GetTurns() => Enumerable.Range(0, starts.Count).Where(number => starts[number].Turn.IsCompleted);
    }

    [Fact]
    public async Task After_the_time_for_the_stop_no_waiting_crumb_begins_and_no_call_is_taken()
    {
        var first = await Add("A");
        var second = await Add("A");

        (await _calls.StopAsync(new CancellationToken(canceled: true))).ShouldBe(2);

        _calls.End(first);
        second.Turn.IsCompleted.ShouldBeFalse();
        await Should.ThrowAsync<InvalidOperationException>(() => Add("B"));
        await Should.ThrowAsync<InvalidOperationException>(() => Add("B", first));
    }

    /// <summary>Makes a call as the crumb of <paramref name="caller"/> does, or as somebody who is no crumb.</summary>
    private Task<CrumbCall> Add(string crumbKey, CrumbCall? caller = null, bool isSynchronized = true, bool isAwaited = true) => Task.Run(() =>
    {
        caller?.Enter(); // for this task only
        var request = new CrumbJobRequest { HostId = Guid.Empty, ContextKey = "default", Flags = [], Properties = [] };
        var crumb = TickerQCrumb.Create(static (_, _) => Task.CompletedTask, isSynchronized);
        var call = new CrumbCall(Guid.CreateVersion7(), crumbKey, crumb, request, inputType: null, isAwaited, wantsOutput: false);
        _calls.Add(call);
        return call;
    });
}
