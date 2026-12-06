#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The log of a view's change events in the container events (spec 424-49, section 5): numbers given out once and without
// gaps, also to concurrent appends, the same numbers for a record appended again, batches of at most 99 segments, reads
// after a sequence with their limits, and the history that is gone told apart from the events that are not there yet.
// Expiry is simulated by deleting segments: the emulators do not expire items within a test. Every test has its own
// project, so its log starts at 1.
public class ChangeEventLogTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Organization = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;

    private static readonly DateTimeOffset Time = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private static readonly ChangeActor Actor = new() { Kind = AuditActorKind.Account, Id = "user_log" };

    private IContainerRepositoryProvider Repositories => Context.Services.GetRequiredService<IContainerRepositoryProvider>();

    [Fact]
    public async Task Append_NumbersTheEventsOfTheRecordsInOrderFromOne()
    {
        var project = NewProject("order");
        var log = Log();
        var records = new[] { Record(project, 1), Record(project, 3), Record(project, 2) };

        var result = await log.AppendAsync(Organization, project, View, records);

        result.Ranges.Select(range => (range.RecordId, range.FirstSequence, range.LastSequence))
            .Should().Equal((records[0].Id, 1L, 1L), (records[1].Id, 2L, 4L), (records[2].Id, 5L, 6L));
        result.Head.Should().Be(6);
        result.AppendedRecords.Should().Be(3);
        (await log.GetHeadAsync(Organization, project, View)).LastSequence.Should().Be(6);

        var page = await log.ReadAsync(Organization, project, View, after: 0, limit: 100);

        page.IsExpired.Should().BeFalse();
        page.IsFull.Should().BeFalse();
        page.LastSequence.Should().Be(6);
        page.Events.Select(change => change.Sequence).Should().Equal(Enumerable.Range(1, 6).Select(number => ChangeEventSequence.Format(number)));

        // the events of each record are the mapper's, in the order of its entries, each with its number
        var mapped = records.SelectMany(record => new ChangeEventMapper().Map(record)).ToList();
        page.Events.Select(change => change with { Sequence = null }).Should().BeEquivalentTo(mapped, options => options.WithStrictOrdering());

        var after = await log.ReadAsync(Organization, project, View, after: 3, limit: 100);
        after.Events.Select(change => change.Sequence).Should().Equal(ChangeEventSequence.Format(4), ChangeEventSequence.Format(5), ChangeEventSequence.Format(6));
        after.Events[0].Id.Should().Be(page.Events[3].Id, "a read in the middle of a segment starts at its next event");
    }

    [Fact]
    public async Task Append_StoresAHeadAndASegmentPerRecord()
    {
        var project = NewProject("shape");
        var log = Log();
        var record = Record(project, 2);

        await log.AppendAsync(Organization, project, View, [record]);

        var repository = Repositories.GetEventsContainer(Organization);
        var key = repository.Key(PartitionKeys.GetEvents(project, View));
        var head = await ReadRawAsync(repository, "evh", key);
        var segment = await ReadRawAsync(repository, $"evs.{record.Id["chg.".Length..]}", key);

        head.Value<string>("RecordKind").Should().Be("event-head");
        head.Value<string>("Organization").Should().Be(Organization);
        head.Value<string>("PartitionKey").Should().Be($"{project}.events.{View}");
        head.Value<string>("Project").Should().Be(project);
        head.Value<string>("View").Should().Be(View);
        head.Value<long>("LastSequence").Should().Be(2);
        head["ttl"].Should().BeNull("the head outlives the segments, so the numbers never start again");

        segment.Value<string>("RecordKind").Should().Be("event-segment");
        segment.Value<string>("RecordId").Should().Be(record.Id);
        segment.Value<long>("FirstSequence").Should().Be(1);
        segment.Value<long>("LastSequence").Should().Be(2);
        segment.Value<int>("ttl").Should().Be(72 * 3600);

        var events = segment["Events"]!.Children<JObject>().ToList();
        events.Select(change => change.Value<string>("sequence")).Should().Equal("00000000000000000001", "00000000000000000002");
        events.Should().OnlyContain(change => change.Value<string>("specversion") == "1.0" && change.Value<string>("source") == $"/organizations/{Organization}/projects/{project}/views/{View}");
        events[0].Value<string>("id").Should().Be($"{record.Id["chg.".Length..]}-0");
        events[0]["data"]!.Value<string>("Cause").Should().Be("Ancestor", "enums are stored by their names");
        segment.DescendantsAndSelf().OfType<JProperty>().Select(property => property.Name)
            .Should().NotContain(name => ChangeRecordTestHelpers.DeniedNames.Contains(name, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Append_TheSameRecordsAgain_KeepTheirNumbers()
    {
        var project = NewProject("again");
        var log = Log();
        var first = Record(project, 2);
        var second = Record(project, 1);
        await log.AppendAsync(Organization, project, View, [first, second]);

        var later = Record(project, 2);
        var again = await log.AppendAsync(Organization, project, View, [second, first, later, first]);

        again.Ranges.Select(range => (range.RecordId, range.FirstSequence, range.LastSequence))
            .Should().Equal((second.Id, 3L, 3L), (first.Id, 1L, 2L), (later.Id, 4L, 5L));
        again.AppendedRecords.Should().Be(1);
        again.Head.Should().Be(5);

        var retried = await log.AppendAsync(Organization, project, View, [first, second, later]);
        retried.AppendedRecords.Should().Be(0);
        retried.Head.Should().Be(5, "an append of records in the log already knows at least their numbers");

        (await ReadAllAsync(log, project)).Select(change => change.Id)
            .Should().OnlyHaveUniqueItems().And.HaveCount(5);
    }

    // The trigger runs on several instances, and a record may be read twice: concurrent appends of new and of the same
    // records give every record one range and the view's events the numbers 1 to N.
    [Fact]
    public async Task Append_Concurrently_GivesEveryEventOneNumberWithoutGaps()
    {
        var project = NewProject("race");
        var records = Enumerable.Range(0, 40).Select(index => Record(project, 1 + (index % 3))).ToList();
        var ranges = new ConcurrentBag<ChangeEventRange>();

        // eight appenders: each takes its own records one by one, and every second one also a record of another appender
        await Task.WhenAll(Enumerable.Range(0, 8).Select(worker => Task.Run(
            async () =>
            {
                var log = Log();

                for (var index = worker; index < records.Count; index += 8)
                {
                    var batch = worker % 2 == 0
                        ? new[] { records[index] }
                        : new[] { records[index], records[(index + 3) % records.Count] };
                    var result = await log.AppendAsync(Organization, project, View, batch);

                    foreach (var range in result.Ranges)
                    {
                        ranges.Add(range);
                    }
                }
            },
            TestContext.Current.CancellationToken)));

        var total = records.Sum(record => record.Changes.Count);
        var events = await ReadAllAsync(Log(), project);

        events.Select(change => long.Parse(change.Sequence!)).Should().Equal(Enumerable.Range(1, total).Select(number => (long)number));
        events.Select(change => change.Id).Should().OnlyHaveUniqueItems("a record is in the log once");

        // every answer about a record names the same range
        foreach (var group in ranges.GroupBy(range => range.RecordId))
        {
            group.Distinct().Should().ContainSingle(group.Key);
            group.First().Count.Should().Be(records.Single(record => record.Id == group.Key).Changes.Count);
        }

        ranges.Select(range => range.RecordId).Distinct().Should().HaveCount(records.Count);
        (await Log().GetHeadAsync(Organization, project, View)).LastSequence.Should().Be(total);
    }

    [Fact]
    public async Task Append_MoreThan99Records_CommitsThemInSeveralBatches()
    {
        var project = NewProject("many");
        var log = Log();
        var records = Enumerable.Range(0, 250).Select(_ => Record(project, 1)).ToList();

        var result = await log.AppendAsync(Organization, project, View, records);

        result.Ranges.Select(range => range.FirstSequence).Should().Equal(Enumerable.Range(1, 250).Select(number => (long)number));
        result.Head.Should().Be(250);
        result.AppendedRecords.Should().Be(250);

        // three pages of the limit
        var first = await log.ReadAsync(Organization, project, View, after: 0, limit: 100);
        var second = await log.ReadAsync(Organization, project, View, first.LastSequence, limit: 100, first.ConsistencyToken);
        var third = await log.ReadAsync(Organization, project, View, second.LastSequence, limit: 100, second.ConsistencyToken);

        first.Events.Should().HaveCount(100);
        first.IsFull.Should().BeTrue();
        second.LastSequence.Should().Be(200);
        third.Events.Should().HaveCount(50);
        third.IsFull.Should().BeFalse();
        third.LastSequence.Should().Be(250);
        result.Ranges.Select(range => range.RecordId).Should().Equal(records.Select(record => record.Id));
    }

    [Fact]
    public async Task Append_LargeRecords_AreSplitByTheSizeOfTheBatch()
    {
        var project = NewProject("large");
        var log = Log();

        // about 40 KB a segment: 60 of them are more than one batch of 1.5 MB holds
        var records = Enumerable.Range(0, 60).Select(_ => Record(project, 90)).ToList();

        var result = await log.AppendAsync(Organization, project, View, records);

        result.Head.Should().Be(60 * 90);
        result.Ranges.Select(range => range.FirstSequence).Should().Equal(Enumerable.Range(0, 60).Select(index => (index * 90L) + 1));
        var events = await ReadAllAsync(log, project, limit: 1_000);
        events.Select(change => long.Parse(change.Sequence!)).Should().Equal(Enumerable.Range(1, 60 * 90).Select(number => (long)number));
    }

    // A read loads about the segments its events need: 100 events among segments of 99 come from the first query page
    // (4 segments), not from a page of 25 (about 2,475 events); a larger limit goes on by the events per segment it saw.
    [Fact]
    public async Task Read_LoadsTheSegmentsItNeeds_NotAWholeQueryPage()
    {
        var project = NewProject("cost");
        var log = Log();
        await log.AppendAsync(Organization, project, View, Enumerable.Range(0, 30).Select(_ => Record(project, 99)).ToList());

        var page = await log.ReadAsync(Organization, project, View, after: 0, limit: 100);

        page.Events.Select(Number).Should().Equal(Enumerable.Range(1, 100).Select(number => (long)number));
        page.IsFull.Should().BeTrue();
        log.LoadedSegments.Should().Be(CosmosChangeEventLog.FirstQueryPageSize);

        var before = log.LoadedSegments;
        var large = await log.ReadAsync(Organization, project, View, page.LastSequence, CosmosChangeEventLog.MaxReadLimit, page.ConsistencyToken);

        large.Events.Select(Number).Should().Equal(Enumerable.Range(101, 1_000).Select(number => (long)number));
        (log.LoadedSegments - before).Should().BeLessThanOrEqualTo(12, "about 11 segments of 99 events hold 1,000 events from inside the second");
    }

    // Segments of one event: the read goes on over several query pages, each after the last segment of the one before,
    // and takes exactly the segments it needs, in their order.
    [Fact]
    public async Task Read_OfSmallSegments_GoesOnOverSeveralQueryPagesInOrder()
    {
        var project = NewProject("pages");
        var log = Log();
        await log.AppendAsync(Organization, project, View, Enumerable.Range(0, 80).Select(_ => Record(project, 1)).ToList());

        var page = await log.ReadAsync(Organization, project, View, after: 3, limit: 70);

        page.Events.Select(Number).Should().Equal(Enumerable.Range(4, 70).Select(number => (long)number));
        page.IsFull.Should().BeTrue();
        log.LoadedSegments.Should().Be(70, "pages of 4, 25, 25 and 16 segments");

        var range = await log.ReadRangeAsync(Organization, project, View, after: 10, through: 60, limit: CosmosChangeEventLog.MaxReadLimit);

        range.Events.Select(Number).Should().Equal(Enumerable.Range(11, 50).Select(number => (long)number));
        range.IsFull.Should().BeFalse();
    }

    // A deployment that turns change events on before DbCreator created the container events: 501 with its hint, not an
    // empty log at sequence 0 (and a 500 at the next read).
    [Fact]
    public async Task AMissingContainer_IsNotConfigured_NotAnEmptyLog()
    {
        var log = new CosmosChangeEventLog(new WithoutEventsContainer(Repositories), Options.Create(new ChangeEventsOptions { Enabled = true }));
        var project = NewProject("missing");

        foreach (var call in new Func<Task>[]
        {
            () => log.GetHeadAsync(Organization, project, View),
            () => log.ReadAsync(Organization, project, View, after: 0, limit: 10),
            () => log.ReadAsync(Organization, project, View, after: 5, limit: 10),
            () => log.AppendAsync(Organization, project, View, [Record(project, 1)]),
        })
        {
            var exception = (await call.Should().ThrowAsync<FeatureNotConfiguredException>()).Which;
            exception.ErrorCode.Should().Be(ErrorCodes.ChangeEventsNotConfigured);
            exception.Message.Should().Contain("DbCreator");
        }
    }

    [Fact]
    public async Task Read_Limit_EndsThePageInsideASegment()
    {
        var project = NewProject("limit");
        var log = Log();
        await log.AppendAsync(Organization, project, View, [Record(project, 3), Record(project, 3)]);

        var first = await log.ReadAsync(Organization, project, View, after: 0, limit: 2);
        var second = await log.ReadAsync(Organization, project, View, first.LastSequence, limit: 2);
        var third = await log.ReadAsync(Organization, project, View, second.LastSequence, limit: 5);
        var end = await log.ReadAsync(Organization, project, View, third.LastSequence, limit: 5);

        first.Events.Select(Number).Should().Equal(1, 2);
        first.IsFull.Should().BeTrue();
        second.Events.Select(Number).Should().Equal(3, 4);
        third.Events.Select(Number).Should().Equal(5, 6);
        third.IsFull.Should().BeFalse();
        end.Events.Should().BeEmpty();
        end.IsExpired.Should().BeFalse();
        end.LastSequence.Should().Be(6);
        end.Head.Should().Be(6);
    }

    [Fact]
    public async Task ReadRange_StopsAtThrough()
    {
        var project = NewProject("range");
        var log = Log();
        await log.AppendAsync(Organization, project, View, [Record(project, 2), Record(project, 2), Record(project, 2)]);

        var range = await log.ReadRangeAsync(Organization, project, View, after: 1, through: 4, limit: 100);
        var none = await log.ReadRangeAsync(Organization, project, View, after: 4, through: 4, limit: 100);

        range.Events.Select(Number).Should().Equal(2, 3, 4);
        range.LastSequence.Should().Be(4);
        range.IsFull.Should().BeFalse();
        none.Events.Should().BeEmpty();
        none.IsExpired.Should().BeFalse();
    }

    [Fact]
    public async Task Read_ANewLogOrAfterItsHead_IsEmptyAndNotExpired()
    {
        var project = NewProject("empty");
        var log = Log();

        var head = await log.GetHeadAsync(Organization, project, View);
        var page = await log.ReadAsync(Organization, project, View, after: 0, limit: 10, head.ConsistencyToken);

        head.LastSequence.Should().Be(0);
        page.Events.Should().BeEmpty();
        page.IsExpired.Should().BeFalse();
        page.LastSequence.Should().Be(0);

        // a sequence above the head (a token of a newer replica): nothing yet, not gone
        await log.AppendAsync(Organization, project, View, [Record(project, 1)]);
        var ahead = await log.ReadAsync(Organization, project, View, after: 5, limit: 10);
        ahead.Events.Should().BeEmpty();
        ahead.IsExpired.Should().BeFalse();
        ahead.Head.Should().Be(1);
    }

    [Fact]
    public async Task Read_TheEventsAfterTheStartAreGone_IsExpired()
    {
        var project = NewProject("gap");
        var log = Log();
        var records = Enumerable.Range(0, 5).Select(_ => Record(project, 1)).ToList();
        await log.AppendAsync(Organization, project, View, records);

        // the first two segments expired
        await DeleteSegmentsAsync(project, records[0], records[1]);

        var fromStart = await log.ReadAsync(Organization, project, View, after: 0, limit: 10);
        var fromOne = await log.ReadAsync(Organization, project, View, after: 1, limit: 10);
        var fromTwo = await log.ReadAsync(Organization, project, View, after: 2, limit: 10);
        var goneRange = await log.ReadRangeAsync(Organization, project, View, after: 0, through: 2, limit: 10);

        fromStart.IsExpired.Should().BeTrue();
        fromStart.Events.Should().BeEmpty();
        fromStart.OldestAvailableSequence.Should().Be(3);
        fromStart.LastSequence.Should().Be(0);
        fromOne.IsExpired.Should().BeTrue();
        fromOne.OldestAvailableSequence.Should().Be(3);
        fromTwo.IsExpired.Should().BeFalse("the event after 2 is still there");
        fromTwo.Events.Select(Number).Should().Equal(3, 4, 5);

        // a range that is gone as a whole names the oldest event the log holds above it, not the head
        goneRange.IsExpired.Should().BeTrue();
        goneRange.OldestAvailableSequence.Should().Be(3);
        goneRange.Head.Should().Be(5);
    }

    // Segments that expired before older ones (EventRetentionHours lowered after the older ones were written): a page ends
    // at the gap and names the next event the log holds, and a read that starts at the gap finds it expired. A deliverer
    // tells such a page from a replica behind by it.
    [Fact]
    public async Task Read_SegmentsThatExpiredBeforeOlderOnes_EndThePageAtTheGap()
    {
        var project = NewProject("hole");
        var log = Log();
        var records = Enumerable.Range(0, 5).Select(_ => Record(project, 1)).ToList();
        await log.AppendAsync(Organization, project, View, records);

        await DeleteSegmentsAsync(project, records[2], records[3]);

        var page = await log.ReadAsync(Organization, project, View, after: 0, limit: 10);
        var range = await log.ReadRangeAsync(Organization, project, View, after: 1, through: 5, limit: 10);
        var full = await log.ReadAsync(Organization, project, View, after: 0, limit: 2);
        var atGap = await log.ReadRangeAsync(Organization, project, View, after: page.LastSequence, through: 5, limit: 10);
        var beyond = await log.ReadAsync(Organization, project, View, after: 4, limit: 10);

        page.Events.Select(Number).Should().Equal(1, 2);
        page.LastSequence.Should().Be(2);
        page.IsExpired.Should().BeFalse();
        page.IsFull.Should().BeFalse();
        page.NextAvailableSequence.Should().Be(5);
        range.Events.Select(Number).Should().Equal(2);
        range.NextAvailableSequence.Should().Be(5);
        full.Events.Select(Number).Should().Equal(1, 2);
        full.IsFull.Should().BeTrue();
        full.NextAvailableSequence.Should().BeNull("the page took its limit before the gap");
        atGap.IsExpired.Should().BeTrue();
        atGap.OldestAvailableSequence.Should().Be(5);
        beyond.Events.Select(Number).Should().Equal(5);
        beyond.NextAvailableSequence.Should().BeNull();
    }

    [Fact]
    public async Task Read_NothingLeftBelowTheHead_IsExpired()
    {
        var project = NewProject("gone");
        var log = Log();
        var records = Enumerable.Range(0, 3).Select(_ => Record(project, 2)).ToList();
        await log.AppendAsync(Organization, project, View, records);

        // every segment expired, the head stays
        await DeleteSegmentsAsync(project, records.ToArray());

        var gone = await log.ReadAsync(Organization, project, View, after: 2, limit: 10);
        var atHead = await log.ReadAsync(Organization, project, View, after: 6, limit: 10);

        gone.IsExpired.Should().BeTrue();
        gone.OldestAvailableSequence.Should().Be(7);
        gone.Head.Should().Be(6);
        atHead.IsExpired.Should().BeFalse("nothing was written after the head");
        atHead.Events.Should().BeEmpty();

        // the numbering goes on after the head
        var next = await log.AppendAsync(Organization, project, View, [Record(project, 1)]);
        next.Ranges.Should().ContainSingle().Which.FirstSequence.Should().Be(7);
        (await log.ReadAsync(Organization, project, View, after: 6, limit: 10)).Events.Select(Number).Should().Equal(7);
    }

    [Fact]
    public async Task Append_ARecordOfAnotherView_IsRefused()
    {
        var project = NewProject("other");
        var log = Log();
        var record = Record(project, 1) with { View = "staging" };

        var append = () => log.AppendAsync(Organization, project, View, [record]);

        (await append.Should().ThrowAsync<ArgumentException>()).Which.Message.Should().Contain("staging");
        (await log.GetHeadAsync(Organization, project, View)).LastSequence.Should().Be(0);
    }

    [Fact]
    public async Task Append_RecordsWithoutChanges_GetNoNumbers()
    {
        var project = NewProject("nothing");
        var log = Log();
        var empty = Record(project, 0);
        var one = Record(project, 1);

        var result = await log.AppendAsync(Organization, project, View, [empty, one]);
        var onlyEmpty = await log.AppendAsync(Organization, project, View, [Record(project, 0)]);

        result.Ranges.Should().ContainSingle().Which.Should().Be(new ChangeEventRange(one.Id, 1, 1));
        onlyEmpty.Ranges.Should().BeEmpty();
        onlyEmpty.Head.Should().Be(1);
    }

    [Fact]
    public async Task Logs_OfOtherViewsAndOrganizations_AreApart()
    {
        var project = NewProject("apart");
        var log = Log();
        const string otherOrganization = "change-log-other";

        await log.AppendAsync(Organization, project, View, [Record(project, 2)]);
        await log.AppendAsync(Organization, project, "staging", [Record(project, 1, view: "staging")]);
        await log.AppendAsync(otherOrganization, project, View, [Record(project, 3, organization: otherOrganization)]);

        (await log.GetHeadAsync(Organization, project, View)).LastSequence.Should().Be(2);
        (await log.GetHeadAsync(Organization, project, "staging")).LastSequence.Should().Be(1);
        (await log.GetHeadAsync(otherOrganization, project, View)).LastSequence.Should().Be(3);
        (await log.ReadAsync(otherOrganization, project, View, 0, 10)).Events
            .Should().OnlyContain(change => change.Source == $"/organizations/{otherOrganization}/projects/{project}/views/{View}");
    }

    private static string NewProject(string name) => $"evl-{name}-{Guid.NewGuid().ToString("N")[..8]}";

    private static long Number(ChangeCloudEvent change) => long.Parse(change.Sequence!);

    // A record of the view with count entries, as a write of an annotation and its configuration would record them.
    private static ChangeRecord Record(string project, int count, string view = View, string organization = Organization)
    {
        return new ChangeRecord
        {
            Id = ChangeRecordIds.New(Time),
            Organization = organization,
            PartitionKey = PartitionKeys.GetResponsibility(project, "billing"),
            Project = project,
            View = view,
            Time = Time,
            Actor = Actor,
            Changes = Enumerable.Range(0, count)
                .Select(index => index % 2 == 0
                    ? ChangeEntry.ForAnnotation($"unt.billing.u{index}", ChangeOperations.Created, ChangeCause.Ancestor)
                    : ChangeEntry.ForConfiguration($"unt.billing.u{index}", ChangeOperations.Written, version: (ulong)index))
                .ToList(),
        };
    }

    private static async Task<JObject> ReadRawAsync(OrganizationContainer repository, string id, PartitionKey key)
    {
        using var response = await repository.Container.ReadItemStreamAsync(id, key);
        response.StatusCode.Should().Be(HttpStatusCode.OK, id);
        using var reader = new JsonTextReader(new System.IO.StreamReader(response.Content)) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }

    // Every event of the log, page by page.
    private async Task<IReadOnlyList<ChangeCloudEvent>> ReadAllAsync(CosmosChangeEventLog log, string project, int limit = 100)
    {
        var events = new List<ChangeCloudEvent>();
        var after = 0L;
        string? token = null;

        while (true)
        {
            var page = await log.ReadAsync(Organization, project, View, after, limit, token);
            page.IsExpired.Should().BeFalse();

            if (page.Events.Count == 0)
            {
                return events;
            }

            events.AddRange(page.Events);
            after = page.LastSequence;
            token = page.ConsistencyToken;
        }
    }

    private async Task DeleteSegmentsAsync(string project, params ChangeRecord[] records)
    {
        var repository = Repositories.GetEventsContainer(Organization);
        var key = repository.Key(PartitionKeys.GetEvents(project, View));

        foreach (var record in records)
        {
            await repository.Container.DeleteItemStreamAsync(ChangeEventSegmentEntity.GetId(ChangeEventMapper.GetRecordGuid(record.Id)), key);
        }
    }

    // Events kept 72 hours, so the test sees the setting in the segments' ttl.
    private CosmosChangeEventLog Log()
    {
        return new CosmosChangeEventLog(Repositories, Options.Create(new ChangeEventsOptions { Enabled = true, EventRetentionHours = 72 }));
    }

    // The shared provider, with an events container that does not exist.
    private sealed class WithoutEventsContainer(IContainerRepositoryProvider inner) : IContainerRepositoryProvider
    {
        public IContainerRepository GetCore() => inner.GetCore();

        public OrganizationContainer GetOrganizationContainer(string organizationName) => inner.GetOrganizationContainer(organizationName);

        public OrganizationContainer GetEventsContainer(string organizationName)
        {
            return new OrganizationContainer(organizationName, inner.GetCore().Container.Database.GetContainer("events-that-do-not-exist"));
        }
    }
}
