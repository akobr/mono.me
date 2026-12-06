using _42.Platform.Storyteller.Backend.Core.UnitTests.Transferring;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The processor of change records over fakes (spec 424-49, section 6): the records of each view in their order, the
// tries of a failing view in process, the parking of a view that keeps failing while the others go on (for a replay after
// the first delay), the batch that fails only when parking does, the same numbers for records processed again, and the
// records that can never be appended, left out with an error instead of failing their view.
public class ChangeRecordProcessorTests
{
    private const string Organization = "northwind";
    private const string Project = "crm";

    private static readonly DateTimeOffset Time = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 10, 5, 0, TimeSpan.Zero));
    private readonly FakeChangeEventLog _log = new();
    private readonly FakeChangeRecordParking _parking = new();
    private readonly FakeChangeEventSignals _signals = new();
    private readonly CapturingLogger<ChangeRecordProcessor> _logger = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Process_GroupsTheRecordsByViewInTheirOrder()
    {
        var a1 = Record("default", "rst.a", "crm.rst.a");
        var b1 = Record("staging", "rst.b", "crm.rst.b");
        var a2 = Record("default", "sbt.c", "crm.sbt.c", entries: 2);
        var other = Record("default", "rst.d", "crm.rst.d", project: "billing");
        var b2 = Record("staging", "rst.e", "crm.rst.e");
        var a3 = Record("default", "rst.f", "crm.rst.f");

        var result = await Processor().ProcessAsync([a1, b1, a2, other, b2, a3], Cancellation);

        _log.Appends.Select(append => append.View).ShouldBe(["northwind/crm/default", "northwind/crm/staging", "northwind/billing/default"]);
        _log.Appends.Select(append => string.Join(" ", append.RecordIds)).ShouldBe([$"{a1.Id} {a2.Id} {a3.Id}", $"{b1.Id} {b2.Id}", other.Id]);

        result.Parked.ShouldBeEmpty();
        result.Appended.Select(group => (group.Project, group.View)).ShouldBe([(Project, "default"), (Project, "staging"), ("billing", "default")]);

        var defaultView = result.Appended[0];
        defaultView.Records.ShouldBe([a1, a2, a3]);
        defaultView.Append.Ranges.Select(range => (range.RecordId, range.FirstSequence, range.LastSequence))
            .ShouldBe([(a1.Id, 1L, 1L), (a2.Id, 2L, 3L), (a3.Id, 4L, 4L)]);
        defaultView.Append.Head.ShouldBe(4);
        _log.Sequences(Organization, Project, "default").ShouldBe([1L, 2L, 3L, 4L]);

        // every group is signalled after its append, with what the append numbered
        _signals.Groups.ShouldBe(result.Appended);
    }

    [Fact]
    public async Task Process_AFailingViewIsTriedAgainInProcess()
    {
        var record = Record("default", "rst.a", "crm.rst.a");
        _log.Fail(Organization, Project, "default", count: ChangeRecordProcessor.MaxTries - 1);

        var result = await Processor().ProcessAsync([record], Cancellation);

        _log.Appends.Count.ShouldBe(ChangeRecordProcessor.MaxTries);
        result.Appended.ShouldHaveSingleItem().Append.Ranges.ShouldHaveSingleItem().FirstSequence.ShouldBe(1);
        result.Parked.ShouldBeEmpty();
        _parking.Parked.ShouldBeEmpty();
        _logger.Entries.Count(entry => entry.Level == LogLevel.Warning).ShouldBe(ChangeRecordProcessor.MaxTries - 1);
    }

    [Fact]
    public async Task Process_AViewThatKeepsFailingIsParked_TheOthersAreAppended()
    {
        // the failing view's records come from two partitions: each partition is parked with its ids in their order
        var a1 = Record("default", "rst.a", "crm.rst.a");
        var b1 = Record("staging", "rst.b", "crm.rst.b");
        var a2 = Record("default", "sbt.c", "crm.sbt.c");
        var a3 = Record("default", "unt.a.u", "crm.rst.a");
        _log.Fail(Organization, Project, "default");

        var result = await Processor().ProcessAsync([a1, b1, a2, a3], Cancellation);

        _log.Appends.Count(append => append.View == "northwind/crm/default").ShouldBe(ChangeRecordProcessor.MaxTries);
        result.Appended.ShouldHaveSingleItem().View.ShouldBe("staging");
        _log.Sequences(Organization, Project, "staging").ShouldBe([1L]);
        _signals.Groups.ShouldHaveSingleItem().View.ShouldBe("staging");

        var parked = result.Parked.ShouldHaveSingleItem();
        parked.View.ShouldBe("default");
        parked.Records.ShouldBe([a1, a2, a3]);
        _parking.Parked.Select(park => (park.Organization, park.PartitionKey, string.Join(" ", park.RecordIds))).ShouldBe(
        [
            (Organization, "crm.rst.a", $"{a1.Id} {a3.Id}"),
            (Organization, "crm.sbt.c", a2.Id),
        ]);
        _logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Error && entry.Message.Contains(a1.Id) && entry.Exception != null);

        // the first replay waits out the outage a little (the queue would retry at once), and the message knows when the
        // records were first parked, which bounds how long they can be replayed
        _parking.Messages.ShouldAllBe(parked => parked.Delay == ChangeRecordParkedMessage.ReplayDelays[0]);
        _parking.Messages.ShouldAllBe(parked => parked.Message.Attempt == 0 && parked.Message.ParkedAt == _time.GetUtcNow());
    }

    [Fact]
    public async Task Process_ParkingFails_ThrowsAfterTheOtherViewsWereAppended()
    {
        var failing = Record("default", "rst.a", "crm.rst.a");
        var fine = Record("staging", "rst.b", "crm.rst.b");
        _log.Fail(Organization, Project, "default");
        _parking.Fails = true;

        var exception = await Should.ThrowAsync<ChangeEventProcessingException>(() => Processor().ProcessAsync([failing, fine], Cancellation));

        exception.Message.ShouldContain("northwind/crm/default");
        exception.InnerException.ShouldBeOfType<InvalidOperationException>().Message.ShouldContain("parking queue");
        exception.ShouldNotBeAssignableTo<StorytellerException>("the exception middleware completes a non-HTTP invocation that failed with one");
        _log.Sequences(Organization, Project, "staging").ShouldBe([1L]);
    }

    [Fact]
    public async Task Process_TheSameRecordsAgain_KeepTheirNumbersAndSignalAgain()
    {
        var records = new[]
        {
            Record("default", "rst.a", "crm.rst.a", entries: 3),
            Record("default", "rst.b", "crm.rst.b"),
        };
        var processor = Processor();

        var first = await processor.ProcessAsync(records, Cancellation);

        // the trigger reads part of the batch again, with a record that is new
        var later = Record("default", "rst.c", "crm.rst.c");
        var second = await processor.ProcessAsync([records[1], records[0], later], Cancellation);

        first.Appended.ShouldHaveSingleItem().Append.Ranges.Select(range => (range.FirstSequence, range.LastSequence)).ShouldBe([(1L, 3L), (4L, 4L)]);
        second.Appended.ShouldHaveSingleItem().Append.Ranges.Select(range => (range.RecordId, range.FirstSequence, range.LastSequence))
            .ShouldBe([(records[1].Id, 4L, 4L), (records[0].Id, 1L, 3L), (later.Id, 5L, 5L)]);
        second.Appended[0].Append.AppendedRecords.ShouldBe(1);
        _log.Sequences(Organization, Project, "default").ShouldBe([1L, 2L, 3L, 4L, 5L]);

        // a signal lost after the first append is sent again by the second
        _signals.Groups.Count.ShouldBe(2);
        _signals.Groups.Last().Append.Head.ShouldBe(5);
    }

    [Fact]
    public async Task Process_AFailedSignalFailsTheTry_TheRetryKeepsTheNumbers()
    {
        var record = Record("default", "rst.a", "crm.rst.a", entries: 2);
        _signals.FailuresLeft = 1;

        var result = await Processor().ProcessAsync([record], Cancellation);

        _log.Appends.Count.ShouldBe(2);
        result.Appended.ShouldHaveSingleItem().Append.Ranges.ShouldHaveSingleItem().ShouldBe(new ChangeEventRange(record.Id, 1, 2));
        _signals.Groups.ShouldHaveSingleItem();
        _log.Sequences(Organization, Project, "default").ShouldBe([1L, 2L]);
    }

    // The replayer decides when a failing view is tried again: the processor neither parks nor throws.
    [Fact]
    public async Task Replay_AViewThatKeepsFailing_IsReturnedAsFailed()
    {
        var failing = Record("default", "rst.a", "crm.rst.a");
        var fine = Record("staging", "rst.b", "crm.rst.b");
        _log.Fail(Organization, Project, "default");

        var result = await Processor().ReplayAsync([failing, fine], Cancellation);

        result.Failed.ShouldHaveSingleItem().Records.ShouldBe([failing]);
        result.Parked.ShouldBeEmpty();
        result.Appended.ShouldHaveSingleItem().View.ShouldBe("staging");
        _parking.Parked.ShouldBeEmpty();
        _log.Sequences(Organization, Project, "staging").ShouldBe([1L], "every view is tried");
        _logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Warning && entry.Message.Contains("northwind/crm/default") && entry.Exception != null);
    }

    [Fact]
    public async Task Replay_TheRecordsOfAProcessedView_KeepTheirNumbers()
    {
        var record = Record("default", "rst.a", "crm.rst.a", entries: 2);
        var processor = Processor();
        await processor.ProcessAsync([record], Cancellation);

        var result = await processor.ReplayAsync([record], Cancellation);

        result.Appended.ShouldHaveSingleItem().Append.Ranges.ShouldHaveSingleItem().ShouldBe(new ChangeEventRange(record.Id, 1, 2));
        result.Appended[0].Append.AppendedRecords.ShouldBe(0);
        _log.Sequences(Organization, Project, "default").ShouldBe([1L, 2L]);
    }

    [Fact]
    public async Task Process_ARecordWithoutItsView_IsSkippedAndLogged()
    {
        var incomplete = Record("default", "rst.a", "crm.rst.a") with { View = string.Empty };
        var complete = Record("default", "rst.b", "crm.rst.b");

        var result = await Processor().ProcessAsync([incomplete, complete], Cancellation);

        _log.Appends.ShouldHaveSingleItem().RecordIds.ShouldBe([complete.Id]);
        result.Appended.ShouldHaveSingleItem();
        _parking.Parked.ShouldBeEmpty();
        _logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Error && entry.Message.Contains(incomplete.Id));
    }

    // A record read from JSON may hold nulls where its types have none: such a record is left out with an error, and the
    // other records of its view are appended instead of failing (and being parked) with it.
    [Theory]
    [InlineData("a null entry")]
    [InlineData("an entry without its key")]
    [InlineData("an entry without its operation")]
    [InlineData("an entry of an unknown kind")]
    public async Task Process_ARecordWithAnIncompleteEntry_IsSkipped_TheOthersOfItsViewAreAppended(string problem)
    {
        var entry = ChangeEntry.ForAnnotation("rst.a", ChangeOperations.Updated);
        ChangeEntry? broken = problem switch
        {
            "a null entry" => null,
            "an entry without its key" => entry with { Key = null! },
            "an entry without its operation" => entry with { Operation = " " },
            _ => entry with { Kind = (ChangeKind)99 },
        };
        var incomplete = Record("default", "rst.a", "crm.rst.a") with { Changes = [entry, broken!] };
        var complete = Record("default", "rst.b", "crm.rst.b");

        var result = await Processor().ProcessAsync([incomplete, complete], Cancellation);

        _log.Appends.ShouldHaveSingleItem().RecordIds.ShouldBe([complete.Id]);
        result.Appended.ShouldHaveSingleItem();
        result.Parked.ShouldBeEmpty();
        _parking.Parked.ShouldBeEmpty();
        _logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Error && entry.Message.Contains(incomplete.Id));
    }

    [Fact]
    public async Task Process_NoRecords_DoesNothing()
    {
        var result = await Processor().ProcessAsync([], Cancellation);

        result.ShouldBeSameAs(ChangeRecordProcessingResult.Empty);
        _log.Appends.ShouldBeEmpty();
    }

    [Fact]
    public async Task Process_Cancelled_ThrowsWithoutParking()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var log = new CancellingLog();
        var processor = new ChangeRecordProcessor(log, _parking, _signals, _logger, _time) { RetryDelay = TimeSpan.Zero };

        await Should.ThrowAsync<OperationCanceledException>(() => processor.ProcessAsync([Record("default", "rst.a", "crm.rst.a")], cancellation.Token));

        log.Calls.ShouldBe(1, "a cancelled host stops at once instead of trying again");
        _parking.Parked.ShouldBeEmpty();
    }

    [Fact]
    public void AddChangeEvents_RegistersTheProcessorWithoutSignals()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IChangeEventLog>(_log);
        services.AddSingleton<IChangeRecordParking>(_parking);
        services.AddSingleton<IChangeRecordReader>(new FakeChangeRecordReader());

        // the webhooks' endpoints, the cursors and the key/value protection come from the store too
        var policies = new FakeKeyValuePolicies();
        services.AddSingleton<IWebhookEndpointStore>(new FakeWebhookEndpointStore());
        services.AddSingleton<IChangeEventCursorStore>(new FakeChangeEventCursorStore());
        services.AddSingleton<IValueProtector>(new FakeValueProtector());
        services.AddSingleton<IKeyValuePolicyStore>(policies);
        services.AddChangeEvents(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        provider.GetRequiredService<ChangeRecordProcessor>().ShouldNotBeNull();
        provider.GetRequiredService<ChangeRecordReplayer>().ShouldNotBeNull();
        provider.GetRequiredService<IChangeEventSignals>().ShouldBeSameAs(NoChangeEventSignals.Instance);

        // without the store's key, the tokens are sealed with a key of this process
        provider.GetRequiredService<IChangeEventTokenKeyStore>().ShouldBeOfType<InMemoryChangeEventTokenKeyStore>();
        provider.GetRequiredService<ChangeEventResumeTokenProtector>().ShouldNotBeNull();
    }

    [Fact]
    public void AddChangeEvents_KeepsTheSignalsOfTheDeployment()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IChangeEventSignals>(_signals);
        services.AddChangeEvents(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IChangeEventSignals>().ShouldBeSameAs(_signals);
    }

    // A record of one view in the partition of its change, with entries changes of the key.
    private static ChangeRecord Record(string view, string key, string partitionKey, int entries = 1, string project = Project)
    {
        return new ChangeRecord
        {
            Id = ChangeRecordIds.New(Time),
            Organization = Organization,
            PartitionKey = partitionKey,
            Project = project,
            View = view,
            Time = Time,
            Changes = Enumerable.Range(0, entries)
                .Select(index => index == 0
                    ? ChangeEntry.ForAnnotation(key, ChangeOperations.Updated)
                    : ChangeEntry.ForConfiguration(key, ChangeOperations.Written, version: (ulong)index))
                .ToList(),
        };
    }

    private ChangeRecordProcessor Processor()
    {
        return new ChangeRecordProcessor(_log, _parking, _signals, _logger, _time) { RetryDelay = TimeSpan.Zero };
    }

    // A log whose append sees the cancellation of the host.
    private sealed class CancellingLog : IChangeEventLog
    {
        public int Calls { get; private set; }

        public Task<ChangeEventAppendResult> AppendAsync(string organization, string project, string view, IReadOnlyList<ChangeRecord> records, CancellationToken cancellationToken = default)
        {
            Calls++;
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("unreachable");
        }

        public Task<ChangeEventHead> GetHeadAsync(string organization, string project, string view, string? consistencyToken = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ChangeEventLogPage> ReadAsync(string organization, string project, string view, long after, int limit, string? consistencyToken = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ChangeEventLogPage> ReadRangeAsync(string organization, string project, string view, long after, long through, int limit, string? consistencyToken = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
