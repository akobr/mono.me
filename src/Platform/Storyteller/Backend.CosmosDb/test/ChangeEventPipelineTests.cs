#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.KeyValues;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The way of a change from its write to its view's log (spec 424-49, sections 4 to 6), without the trigger: real writes
// record themselves, their records are found in the container organizations as the change feed would hand them over,
// read back by their references as a replay of parked records does, and processed into the logs of their views, where
// every entry is one event, numbered without gaps. Processing them again changes nothing. The writers have a recorder of
// their own, so they record also when the shared services do not.
public class ChangeEventPipelineTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Org = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;
    private const string OtherView = "staging";

    // A view named as the prefix of the record ids: its items' ids start with "chg." too.
    private const string RecordView = "chg";

    private static readonly AuditActor Actor = AuditActor.Account("user_pipeline", "Pipeline Writer");
    private static readonly KeyValueCaller Caller = KeyValueCaller.WithSecrets(Actor);

    private readonly ChangeRecorder _recorder = ChangeRecordTestHelpers.EnabledRecorder();

    private IContainerRepositoryProvider Repositories => Context.Services.GetRequiredService<IContainerRepositoryProvider>();

    [Fact]
    public async Task RecordsOfRealWrites_AreProcessedIntoGaplessLogsOfTheirViews()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("evp");
        await WriteAsync(project);

        // what the trigger gets from the change feed: the records, here in the order of their times
        var stored = await Context.ReadProjectChangeRecordsAsync(project);
        stored.Should().NotBeEmpty();
        stored.Select(record => record.View).Distinct().Should().BeEquivalentTo(View, OtherView, RecordView);

        // read back by their references, partition by partition, as the replay of a parked group does
        var reader = new CosmosChangeRecordReader(Repositories);
        var records = new List<ChangeRecord>();

        foreach (var partition in stored.GroupBy(record => record.PartitionKey))
        {
            var ids = partition.Select(record => record.Id).ToList();
            var read = await reader.ReadAsync(Org, partition.Key, [.. ids, ChangeRecordIds.Prefix + "0193a1b2c3d47e8f9a0b1c2d3e4f5a6b"]);

            read.MissingIds.Should().Equal(ChangeRecordIds.Prefix + "0193a1b2c3d47e8f9a0b1c2d3e4f5a6b");
            read.Records.Select(record => record.Id).Should().Equal(ids, "the records come in the order of the ids");
            read.Records.Should().OnlyContain(record => record.PartitionKey == partition.Key && record.Organization == Org && record.Project == project);
            records.AddRange(read.Records);
        }

        records = records.OrderBy(record => record.Id, StringComparer.Ordinal).ToList();
        records.Select(record => record.Changes.Count).Sum().Should().Be(stored.Sum(record => record.Changes.Count));

        var log = Log();
        var parking = new ParkingInMemory();
        var processor = new ChangeRecordProcessor(log, parking);

        var result = await processor.ProcessAsync(records, TestContext.Current.CancellationToken);

        result.Parked.Should().BeEmpty();
        parking.Parked.Should().BeEmpty();
        result.Appended.Select(group => group.View).Should().BeEquivalentTo(View, OtherView, RecordView);

        foreach (var view in new[] { View, OtherView, RecordView })
        {
            var ofView = records.Where(record => record.View == view).ToList();
            var expected = ofView.SelectMany(record => new ChangeEventMapper().Map(record)).ToList();
            var events = await ReadAllAsync(log, project, view);

            events.Select(change => long.Parse(change.Sequence!)).Should().Equal(Enumerable.Range(1, expected.Count).Select(number => (long)number), view);
            events.Select(change => change with { Sequence = null }).Should().BeEquivalentTo(expected, options => options.WithStrictOrdering(), view);
            events.Should().OnlyContain(change => change.Source == ChangeEventMapper.GetSource(Org, project, view));
        }

        // the events name what was written
        var defaultEvents = await ReadAllAsync(log, project, View);
        defaultEvents.Should().Contain(change => change.Type == "net.42for.storyteller.annotation.created" && change.Subject == "uxe.s.r.c.u" && change.Data.Cause == ChangeCause.Direct);
        defaultEvents.Should().Contain(change => change.Type == "net.42for.storyteller.annotation.created" && change.Subject == "sbt.s" && change.Data.Cause == ChangeCause.Ancestor);
        defaultEvents.Should().Contain(change => change.Type == "net.42for.storyteller.configuration.changed" && change.Subject == "rst.r" && change.Data.Operation == ChangeOperations.Written && change.Data.Version == 2);
        defaultEvents.Should().Contain(change => change.Type == "net.42for.storyteller.configuration.changed" && change.Subject == "uxe.s.r.c.u" && change.Data.Cause == ChangeCause.Inherited);
        defaultEvents.Should().Contain(change => change.Type == "net.42for.storyteller.annotation.deleted" && change.Subject == "unt.r.gone");
        defaultEvents.Should().Contain(change => change.Type == "net.42for.storyteller.keyvalue.changed" && change.Subject == "feature.flag" && change.Data.Version == 2);
        defaultEvents.Should().OnlyContain(change => change.Data.Actor == null || change.Data.Actor.Id == Actor.Id);

        // the trigger reads part of it again, or a parked group is replayed: the logs keep what they hold
        var heads = await HeadsAsync(log, project);
        var again = await processor.ProcessAsync(records.AsEnumerable().Reverse().ToList(), TestContext.Current.CancellationToken);
        var replayed = await processor.ReplayAsync(records, TestContext.Current.CancellationToken);

        again.Appended.Sum(group => group.Append.AppendedRecords).Should().Be(0);
        replayed.Appended.Sum(group => group.Append.AppendedRecords).Should().Be(0);
        replayed.Failed.Should().BeEmpty();
        (await HeadsAsync(log, project)).Should().Equal(heads);
        again.Appended.SelectMany(group => group.Append.Ranges).Should().BeEquivalentTo(result.Appended.SelectMany(group => group.Append.Ranges));
    }

    [Fact]
    public async Task Reader_AnItemThatIsNoRecord_IsMissing()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("evp-reader");
        var annotations = Writer<CosmosAnnotationService>();
        await annotations.CreateAnnotationsFromStringAsync(Org, project, RecordView, ["rst.r"], Actor);
        var reader = new CosmosChangeRecordReader(Repositories);
        var partitionKey = PartitionKeys.GetResponsibility(project, "r");

        // the annotation of the view "chg" has the id "chg.rst.r"; the record of its create is in the same partition
        var record = (await Context.ReadChangeRecordsAsync(partitionKey)).Should().ContainSingle().Subject;
        var read = await reader.ReadAsync(Org, partitionKey, ["chg.rst.r", record.Id, "chg.rst.r"]);

        read.Records.Should().ContainSingle().Which.Id.Should().Be(record.Id);
        read.MissingIds.Should().Equal("chg.rst.r");

        // another organization has nothing of it
        var elsewhere = await reader.ReadAsync("change-pipeline-other", partitionKey, [record.Id]);
        elsewhere.Records.Should().BeEmpty();
        elsewhere.MissingIds.Should().Equal(record.Id);
    }

    // Every kind of change in three views: annotations with their ancestors, a configuration and its inherited
    // descendants, a delete, key/values, and writes in the views "staging" and "chg".
    private async Task WriteAsync(string project)
    {
        IAnnotationService annotations = Writer<CosmosAnnotationService>();
        IConfigurationService configurations = Writer<CosmosConfigurationService>();
        IKeyValueService keyValues = Writer<CosmosKeyValueService>();

        await annotations.CreateAnnotationsFromStringAsync(Org, project, View, ["uxe.s.r.c.u", "unt.r.gone"], Actor);
        await configurations.CreateOrUpdateConfigurationAsync(Key("rst.r", project, View), JObject.Parse("""{ "a": 1 }"""), Actor);

        // the read caches the descendant, so the next write of its ancestor invalidates it
        await configurations.GetRawConfigurationAsync(Key("uxe.s.r.c.u", project, View));
        await configurations.CreateOrUpdateConfigurationAsync(Key("rst.r", project, View), JObject.Parse("""{ "a": 2 }"""), Actor);
        await annotations.DeleteAnnotationAsync(Key("unt.r.gone", project, View), Actor);

        await keyValues.SetAsync(Org, project, View, "feature.flag", new KeyValueWrite { Protection = KeyValueProtection.Public, Value = "on" }, Caller);
        await keyValues.SetAsync(Org, project, View, "feature.flag", new KeyValueWrite { Protection = KeyValueProtection.Public, Value = "off" }, Caller);

        await annotations.CreateAnnotationsFromStringAsync(Org, project, OtherView, ["unt.r.u"], Actor);
        await configurations.CreateOrUpdateConfigurationAsync(Key("unt.r.u", project, OtherView), JObject.Parse("""{ "s": 1 }"""), Actor);

        await annotations.CreateAnnotationsFromStringAsync(Org, project, RecordView, ["rst.r"], Actor);
        await configurations.CreateOrUpdateConfigurationAsync(Key("rst.r", project, RecordView), JObject.Parse("""{ "v": 1 }"""), Actor);
    }

    private static FullKey Key(string key, string project, string view) => FullKey.Create(AnnotationKey.Parse(key), Org, project, view);

    private static async Task<IReadOnlyList<ChangeCloudEvent>> ReadAllAsync(CosmosChangeEventLog log, string project, string view)
    {
        var events = new List<ChangeCloudEvent>();
        var page = await log.ReadAsync(Org, project, view, after: 0, limit: 100);

        while (page.Events.Count > 0)
        {
            page.IsExpired.Should().BeFalse();
            events.AddRange(page.Events);
            page = await log.ReadAsync(Org, project, view, page.LastSequence, limit: 100, page.ConsistencyToken);
        }

        return events;
    }

    private static async Task<IReadOnlyList<long>> HeadsAsync(CosmosChangeEventLog log, string project)
    {
        var heads = new List<long>();

        foreach (var view in new[] { View, OtherView, RecordView })
        {
            heads.Add((await log.GetHeadAsync(Org, project, view)).LastSequence);
        }

        return heads;
    }

    private T Writer<T>()
        where T : class
    {
        return ActivatorUtilities.CreateInstance<T>(Context.Services, _recorder);
    }

    private CosmosChangeEventLog Log()
    {
        return new CosmosChangeEventLog(Repositories, Options.Create(new ChangeEventsOptions { Enabled = true }));
    }

    private sealed class ParkingInMemory : IChangeRecordParking
    {
        public ConcurrentQueue<(ChangeRecordParkedMessage Message, TimeSpan Delay)> Parked { get; } = new();

        public Task ParkAsync(ChangeRecordParkedMessage message, TimeSpan delay, CancellationToken cancellationToken = default)
        {
            Parked.Enqueue((message, delay));
            return Task.CompletedTask;
        }
    }
}
