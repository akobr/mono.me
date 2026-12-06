using _42.Platform.Storyteller.ChangeEvents;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The reads of the watch over a log in memory (spec 424-49, section 7): the events after the position that the caller's
// types and restriction take, at most a page of them, a position moved over the events left out, "not visible yet" as
// an empty read, and history that is gone as 410 ResumeTokenExpired.
public class ChangeEventWatcherTests
{
    private const string Organization = "northwind";
    private const string Project = "crm";
    private const string View = "default";

    private static readonly DateTimeOffset Time = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeChangeEventLog _log = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Read_TakesTheEventsAfterThePosition_InTheLogsOrder()
    {
        await AppendAsync(Annotation("rst.a"), Configuration("rst.a"), KeyValue("db.host"), Annotation("rst.b"));

        var read = await Watcher().ReadAsync(Query(after: 1), Cancellation);

        read.Events.Select(change => (change.Sequence, change.Subject)).ShouldBe(
        [
            (ChangeEventSequence.Format(2), "rst.a"),
            (ChangeEventSequence.Format(3), "db.host"),
            (ChangeEventSequence.Format(4), "rst.b"),
        ]);
        read.LastSequence.ShouldBe(4);
        read.HasMore.ShouldBeFalse();
    }

    [Fact]
    public async Task Read_KeepsTheTypesAsked_AndMovesOverTheEventsLeftOut()
    {
        await AppendAsync(Annotation("rst.a"), KeyValue("db.host"), Configuration("rst.a"), KeyValue("db.port"));

        var read = await Watcher().ReadAsync(Query(types: ChangeEventTypeFilter.ForKinds([ChangeKind.KeyValue])), Cancellation);

        read.Events.Select(change => change.Subject).ShouldBe(["db.host", "db.port"]);
        read.LastSequence.ShouldBe(4);
    }

    [Fact]
    public async Task Read_OfOnlyEventsLeftOut_IsEmpty_ButMovesThePosition()
    {
        await AppendAsync(Annotation("rst.a"), Annotation("rst.b"));

        var read = await Watcher().ReadAsync(Query(types: ChangeEventTypeFilter.ForKinds([ChangeKind.Configuration])), Cancellation);

        read.Events.ShouldBeEmpty();
        read.LastSequence.ShouldBe(2);
        read.HasMore.ShouldBeFalse();
    }

    [Fact]
    public async Task Read_KeepsOnlyTheEventsTheCallerMaySee()
    {
        await AppendAsync(Annotation("rst.a"), Annotation("rst.b"), Configuration("unt.a.u"), Annotation("rst.c"));

        var read = await Watcher().ReadAsync(Query(isVisible: change => change.Subject.StartsWith("rst.a", StringComparison.Ordinal) || change.Subject == "unt.a.u"), Cancellation);

        read.Events.Select(change => change.Subject).ShouldBe(["rst.a", "unt.a.u"]);
        read.LastSequence.ShouldBe(4, "the events of other annotations move the position too");
    }

    [Fact]
    public async Task Read_TakesAtMostAPage_AndStopsRightAfterItsLastEvent()
    {
        await AppendAsync(Annotation("rst.a"), Annotation("rst.b"), Annotation("rst.c"), Annotation("rst.d"), Annotation("rst.e"));

        var read = await Watcher(maxEventsPerPage: 3).ReadAsync(Query(), Cancellation);

        read.Events.Select(change => change.Subject).ShouldBe(["rst.a", "rst.b", "rst.c"]);
        read.LastSequence.ShouldBe(3);
        read.HasMore.ShouldBeTrue();

        var next = await Watcher(maxEventsPerPage: 3).ReadAsync(Query(after: read.LastSequence), Cancellation);
        next.Events.Select(change => change.Subject).ShouldBe(["rst.d", "rst.e"]);
        next.HasMore.ShouldBeFalse();
    }

    [Fact]
    public async Task Read_LooksThroughFullPagesLeftOut_UntilItFindsEvents()
    {
        await AppendAsync(Annotation("rst.a"), Annotation("rst.b"), Annotation("rst.c"), Annotation("rst.d"), KeyValue("db.host"), Annotation("rst.e"));

        var read = await Watcher(maxEventsPerPage: 2).ReadAsync(Query(types: ChangeEventTypeFilter.ForKinds([ChangeKind.KeyValue])), Cancellation);

        read.Events.Select(change => change.Subject).ShouldBe(["db.host"]);
        read.LastSequence.ShouldBe(6);
        _log.Reads.Select(page => page.After).ShouldBe([0L, 2L, 4L]);
    }

    [Fact]
    public async Task Read_OfMoreFullPagesLeftOutThanItScans_ReturnsTheMovedPosition()
    {
        var annotations = Enumerable.Range(0, (ChangeEventWatcher.MaxScannedPages * 2) + 1).Select(index => Annotation($"rst.a{index}")).ToArray();
        await AppendAsync(annotations);

        var read = await Watcher(maxEventsPerPage: 2).ReadAsync(Query(types: ChangeEventTypeFilter.ForKinds([ChangeKind.KeyValue])), Cancellation);

        read.Events.ShouldBeEmpty();
        read.LastSequence.ShouldBe(ChangeEventWatcher.MaxScannedPages * 2);
        read.HasMore.ShouldBeTrue("more of the log waits, so the watch reads on without waiting");
        _log.Reads.Count.ShouldBe(ChangeEventWatcher.MaxScannedPages);
    }

    [Fact]
    public async Task Read_AtTheHead_IsEmptyAndStaysThere()
    {
        await AppendAsync(Annotation("rst.a"));

        var read = await Watcher().ReadAsync(Query(after: 1), Cancellation);

        read.Events.ShouldBeEmpty();
        read.LastSequence.ShouldBe(1);
        read.HasMore.ShouldBeFalse();
    }

    // A token issued from a newer replica names a sequence this reader does not see yet: the watch waits as for nothing new.
    [Fact]
    public async Task Read_AboveTheHead_IsNotVisibleYet_NotGone()
    {
        await AppendAsync(Annotation("rst.a"));

        var read = await Watcher().ReadAsync(Query(after: 9), Cancellation);

        read.Events.ShouldBeEmpty();
        read.LastSequence.ShouldBe(9);
    }

    [Fact]
    public async Task Read_WhoseNextEventsAreGone_IsGone()
    {
        await AppendAsync(Annotation("rst.a"), Annotation("rst.b"), Annotation("rst.c"));
        _log.Expire(Organization, Project, View, through: 2);

        var exception = await Should.ThrowAsync<GoneException>(() => Watcher().ReadAsync(Query(after: 1), Cancellation));

        exception.ErrorCode.ShouldBe(ErrorCodes.ResumeTokenExpired);
        exception.Message.ShouldContain("168 hours");

        var kept = await Watcher().ReadAsync(Query(after: 2), Cancellation);
        kept.Events.Select(change => change.Subject).ShouldBe(["rst.c"]);
    }

    [Fact]
    public async Task Read_PassesTheConsistencyTokenOn()
    {
        await AppendAsync(Annotation("rst.a"), Annotation("rst.b"), Annotation("rst.c"), KeyValue("db.host"));

        var read = await Watcher(maxEventsPerPage: 2).ReadAsync(Query(types: ChangeEventTypeFilter.ForKinds([ChangeKind.KeyValue]), consistencyToken: "from-the-head"), Cancellation);

        var reads = _log.Reads.ToList();
        reads[0].ConsistencyToken.ShouldBe("from-the-head");
        reads[1].ConsistencyToken.ShouldNotBeNull().ShouldNotBe("from-the-head", "the second page reads in the session of the first");
        read.ConsistencyToken.ShouldBe(_log.LastConsistencyToken);
    }

    [Fact]
    public async Task GetHead_IsTheLastSequenceOfTheLog()
    {
        await AppendAsync(Annotation("rst.a"), Configuration("rst.a"));

        var head = await Watcher().GetHeadAsync(Organization, Project, View, Cancellation);

        head.LastSequence.ShouldBe(2);
        (await Watcher().GetHeadAsync(Organization, Project, "empty", Cancellation)).LastSequence.ShouldBe(0);
    }

    private static ChangeEntry Annotation(string key) => ChangeEntry.ForAnnotation(key, ChangeOperations.Updated);

    private static ChangeEntry Configuration(string key) => ChangeEntry.ForConfiguration(key, ChangeOperations.Written, version: 2);

    private static ChangeEntry KeyValue(string key) => ChangeEntry.ForKeyValue(key, ChangeOperations.Updated, version: 3, protection: KeyValueProtection.Public);

    private static ChangeEventWatchQuery Query(
        long after = 0,
        ChangeEventTypeFilter? types = null,
        Func<ChangeCloudEvent, bool>? isVisible = null,
        string? consistencyToken = null)
    {
        return new ChangeEventWatchQuery
        {
            Organization = Organization,
            Project = Project,
            View = View,
            After = after,
            Types = types ?? ChangeEventTypeFilter.All,
            IsVisible = isVisible,
            ConsistencyToken = consistencyToken,
        };
    }

    private ChangeEventWatcher Watcher(int maxEventsPerPage = 100)
    {
        return new ChangeEventWatcher(_log, Options.Create(new ChangeEventsOptions { MaxEventsPerPage = maxEventsPerPage }));
    }

    // One record per entry, so every entry is one event of the log.
    private async Task AppendAsync(params ChangeEntry[] entries)
    {
        var records = entries
            .Select(entry => new ChangeRecord
            {
                Id = ChangeRecordIds.New(Time),
                Organization = Organization,
                PartitionKey = $"{Project}.rst.a",
                Project = Project,
                View = View,
                Time = Time,
                Changes = [entry],
            })
            .ToList();

        await _log.AppendAsync(Organization, Project, View, records, Cancellation);
    }
}
