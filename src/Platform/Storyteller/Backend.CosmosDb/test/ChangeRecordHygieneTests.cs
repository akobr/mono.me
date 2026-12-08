#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Usage;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// Change records live beside the items of their changes, so no listing may return them (spec 424-49, 2.7): their id
// prefix and their properties keep them out of every query. The test writes every kind of change, which records itself,
// lists everything (with the usage of the key/values and their counts in use), adds more records beside every kind,
// lists again: nothing changes, and a purge beside the records deletes only its keys. A view named "chg", the prefix of
// the record ids, lists only its own items too. The writers have a recorder of their own, so they record also when the
// shared services do not.
public class ChangeRecordHygieneTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Org = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;
    private const string RecordView = "chg";
    private const string SecretValue = "s3cr3t-value-of-the-hygiene-pair";

    private static readonly AuditActor Actor = AuditActor.Account("user_hygiene", "Hygiene Tester");
    private static readonly KeyValueCaller Caller = KeyValueCaller.WithSecrets(Actor);

    private readonly ChangeRecorder _recorder = ChangeRecordTestHelpers.EnabledRecorder();

    private IAnnotationService Annotations => Context.Services.GetRequiredService<IAnnotationService>();

    private IConfigurationService Configurations => Context.Services.GetRequiredService<IConfigurationService>();

    private IConfigurationTemplateService Templates => Context.Services.GetRequiredService<IConfigurationTemplateService>();

    private IKeyValueService KeyValues => Context.Services.GetRequiredService<IKeyValueService>();

    private IViewService Views => Context.Services.GetRequiredService<IViewService>();

    private IKeyValueUsageService Usage => Context.Services.GetRequiredService<IKeyValueUsageService>();

    private CosmosKeyValuePolicyService Policies => (CosmosKeyValuePolicyService)Context.Services.GetRequiredService<IKeyValuePolicyService>();

    private IKeyValueMaintenanceService Maintenance => Context.Services.GetRequiredService<IKeyValueMaintenanceService>();

    [Fact]
    public async Task RecordsBesideEveryKindOfChange_ChangeNoListing()
    {
        // an access point, so the usage snapshot knows the organization and the project has a key/value policy
        var project = await Context.CreateProjectWithAccessPointAsync("chg-hyg");
        await WriteEveryKindAsync(project);

        var records = await Context.ReadRawProjectChangeRecordsAsync(project);
        var typed = await Context.ReadProjectChangeRecordsAsync(project);
        typed.Entries().Select(entry => entry.Kind).Distinct().Should().BeEquivalentTo(Enum.GetValues<ChangeKind>(), "every kind of change recorded itself");
        typed.Should().Contain(record => record.Origin != null, "the invalidations recorded too");
        typed.Select(record => record.View).Distinct().Should().BeEquivalentTo([View, RecordView]);
        records.Select(item => item.ToString()).Should().NotContain(text => text.Contains(SecretValue, StringComparison.Ordinal));

        var listed = await ListEverythingAsync(project);
        listed["annotations"].Should().BeEquivalentTo(["sbt.s", "rst.r", "cnt.s.c", "usg.s.r", "unt.r.u", "exe.s.r.c", "uxe.s.r.c.u"]);
        listed["view annotations"].Should().BeEquivalentTo(listed["annotations"]);
        listed["deleted annotations"].Should().Equal("unt.r.gone");
        listed["descendants of rst.r"].Should().BeEquivalentTo(["unt.r.u", "usg.s.r", "exe.s.r.c", "uxe.s.r.c.u"]);
        listed["history of rst.r"].Should().Contain(nameof(AnnotationAuditAction.Updated)).And.EndWith(nameof(AnnotationAuditAction.Created));
        listed["configuration versions of rst.r"].Should().Equal("1", "2");
        listed["templates"].Should().ContainSingle();
        listed["views"].Should().BeEquivalentTo([View, RecordView]);
        listed["key/values"].Should().Equal("kv.one", "kv.two");
        listed["deleted key/values"].Should().Equal("kv.gone");
        listed["versions of kv.two"].Should().Equal("1", "2");
        listed[$"{RecordView} annotations"].Should().Equal("rst.r");
        listed[$"{RecordView} configurations"].Should().Equal("rst.r");
        listed["key/value usage"].Should().Contain([$"{KeyValueUsageMeters.KeysPublic}=1", $"{KeyValueUsageMeters.KeysStandard}=1", $"{KeyValueUsageMeters.Versions}=2"]);
        listed["key/values in use, Public"].Should().Equal($"{View}=2");
        listed["key/values in use, Standard"].Should().Equal($"{View}=1");

        // more records beside every kind: in every partition that has records and in the templates' one, naming its keys
        var recorder = _recorder;
        var repository = Context.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Org);

        IEnumerable<(string PartitionKey, string View, List<ChangeEntry> Entries)> places = typed
            .GroupBy(record => (record.PartitionKey, record.View))
            .Select(group => (group.Key.PartitionKey, group.Key.View, group.SelectMany(record => record.Changes).ToList()))
            .Append(($"{project}.template", View, [ChangeEntry.ForConfiguration("unt.r.u", ChangeOperations.Invalidated, ChangeCause.Inherited)]));

        foreach (var (partitionKey, view, entries) in places)
        {
            for (var copy = 0; copy < 3; copy++)
            {
                var extra = recorder.Create(Org, partitionKey, project, view, entries, ChangeActor.From(Actor), ChangeOrigin.Configuration("rst.r"));
                await recorder.WriteAsync(repository, extra!);
            }
        }

        var withExtra = await Context.ReadRawProjectChangeRecordsAsync(project);
        withExtra.Should().HaveCountGreaterThan(records.Count);
        var again = await ListEverythingAsync(project);
        again.Should().BeEquivalentTo(listed, options => options.WithStrictOrdering());

        // a purge of a deleted tree beside the records deletes its keys and leaves every record
        var purged = await WriterOf<CosmosAnnotationService>().PurgeAnnotationAsync(Key("unt.r.gone", project), Actor);
        purged.PurgedKeys.Should().Equal("unt.r.gone");
        (await Context.ReadRawProjectChangeRecordsAsync(project)).Select(item => item.Value<string>("id"))
            .Should().Contain(withExtra.Select(item => item.Value<string>("id")), "a purge deletes the items of its keys, never a record");
    }

    // The re-wrap after a rotation finds every envelope of the level and passes the records in the partitions of the
    // pairs by; it changes no pair logically, so it records nothing.
    [Fact]
    public async Task Rewrap_BesideRecords_MovesTheEnvelopesOnlyAndRecordsNothing()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("chg-rewrap");
        var keyValues = WriterOf<CosmosKeyValueService>();
        await keyValues.SetAsync(Org, project, View, "one", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = SecretValue }, Caller);
        await keyValues.SetAsync(Org, project, View, "one", new KeyValueWrite { Value = SecretValue + "-2" }, Caller);
        await keyValues.SetAsync(Org, project, View, "two", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = SecretValue }, Caller);
        var repository = Context.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Org);
        var partitionKey = PartitionKeys.GetKeyValues(project, View);

        for (var copy = 0; copy < 3; copy++)
        {
            var extra = _recorder.Create(Org, partitionKey, project, View, [ChangeEntry.ForKeyValue("one", ChangeOperations.Updated, 2, KeyValueProtection.Standard)], ChangeActor.From(Actor));
            await _recorder.WriteAsync(repository, extra!);
        }

        var before = await Context.ReadRawChangeRecordsAsync(partitionKey);
        before.Should().HaveCount(6, "three writes and three more records");

        await Context.Services.GetRequiredService<IKeyValuePolicyService>().RotateAsync(Org, project, KeyValueProtection.Standard, Caller);
        var status = await Maintenance.RewrapAsync(Org, project, KeyValueProtection.Standard);

        status!.Processed.Should().Be(3, "the current items of one and two and the history of one; no record");
        status.LastError.Should().BeNull();
        (await Context.ReadRawChangeRecordsAsync(partitionKey)).Select(item => item.ToString())
            .Should().BeEquivalentTo(before.Select(item => item.ToString()), "the re-wrap writes no record and touches none");
        (await keyValues.GetAsync(Org, project, View, "one", new KeyValueReadOptions { Reveal = true }, Caller))!.Value.Should().Be(SecretValue + "-2");
    }

    // Every record that any test of the suite wrote before this one is checked against the deny list as it is read.
    [Fact]
    public async Task EveryRecordOfTheRun_HoldsNoContent()
    {
        await WriteEveryKindAsync($"chg-all-{Guid.NewGuid():N}"[..20]);

        var records = await Context.ReadRawOrganizationChangeRecordsAsync();

        records.Should().NotBeEmpty();
        records.Select(item => item.ToString()).Should().NotContain(text => text.Contains(SecretValue, StringComparison.Ordinal));
    }

    // A deployment without change events writes no record on any path: every service built with a recorder that is off.
    [Fact]
    public async Task WithoutChangeEvents_NoWriteLeavesARecord()
    {
        var project = $"chg-off-{Guid.NewGuid():N}"[..20];
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        var off = ChangeRecordTestHelpers.DisabledRecorder();
        var annotations = ActivatorUtilities.CreateInstance<CosmosAnnotationService>(Context.Services, storage, off);
        var configurations = ActivatorUtilities.CreateInstance<CosmosConfigurationService>(Context.Services, storage, off);
        var templates = ActivatorUtilities.CreateInstance<CosmosConfigurationTemplateService>(Context.Services, storage, off);
        var keyValues = ActivatorUtilities.CreateInstance<CosmosKeyValueService>(Context.Services, storage, off);
        var root = Key("rst.r", project);

        await annotations.CreateAnnotationsFromStringAsync(Org, project, View, ["uxe.s.r.c.u", "unt.r.gone"], Actor);
        await annotations.SetAnnotationAsync(Org, AnnotationFactory.CreateDefault(AnnotationKey.Parse("rst.r"), project, View) with { Title = "R" }, Actor);
        await configurations.CreateOrUpdateConfigurationAsync(root, JObject.Parse("""{ "a": 1 }"""), Actor);
        await configurations.GetRawConfigurationAsync(Key("uxe.s.r.c.u", project));
        await configurations.CreateOrUpdateConfigurationAsync(root, JObject.Parse("""{ "a": 2 }"""), Actor);
        await templates.CreateOrUpdateTemplateAsync(Org, project, View, AnnotationTypeCodes.Unit, JObject.Parse("""{ "t": 1 }"""), Actor);
        await ((IAnnotationBulkWriter)annotations).CreateMissingAnnotationsAsync(Org, project, View, [AnnotationFactory.CreateDefault(AnnotationKey.Parse("cnt.x.y"), project, View)], Actor);
        await annotations.DeleteAnnotationAsync(Key("unt.r.gone", project), Actor);
        await annotations.RestoreAnnotationsAsync(Org, project, View, [AnnotationKey.Parse("unt.r.gone")], Actor);
        await annotations.DeleteAnnotationAsync(root, Actor);
        await annotations.PurgeAnnotationAsync(root, Actor);
        await keyValues.SetAsync(Org, project, View, "kv.one", new KeyValueWrite { Protection = KeyValueProtection.Public, Value = "1" }, Caller);
        await keyValues.DeleteAsync(Org, project, View, "kv.one", new KeyValueDeleteOptions { Permanent = true }, Caller);

        (await Context.ReadRawProjectChangeRecordsAsync(project)).Should().BeEmpty();
        storage.Interceptor.Batches.Should().NotBeEmpty().And.OnlyContain(batch => !batch.HasChangeRecord);
    }

    // A service of the shared provider with the recorder of the test, which is on.
    private T WriterOf<T>()
    {
        return ActivatorUtilities.CreateInstance<T>(Context.Services, _recorder);
    }

    // Every kind of change of a project, in the default view and in the view "chg", by services that record.
    private async Task WriteEveryKindAsync(string project)
    {
        IAnnotationService annotations = WriterOf<CosmosAnnotationService>();
        IConfigurationService configurations = WriterOf<CosmosConfigurationService>();
        IConfigurationTemplateService templates = WriterOf<CosmosConfigurationTemplateService>();
        IKeyValueService keyValues = WriterOf<CosmosKeyValueService>();

        await annotations.CreateAnnotationsFromStringAsync(Org, project, View, ["uxe.s.r.c.u", "unt.r.gone"], Actor);
        await annotations.SetAnnotationAsync(Org, AnnotationFactory.CreateDefault(AnnotationKey.Parse("rst.r"), project, View) with { Title = "R" }, Actor);
        await configurations.CreateOrUpdateConfigurationAsync(Key("rst.r", project), JObject.Parse("""{ "a": 1 }"""), Actor);
        await configurations.CreateOrUpdateConfigurationAsync(Key("unt.r.gone", project), JObject.Parse("""{ "g": 1 }"""), Actor);

        // the read caches the descendants, so the next write and the template invalidate them
        await configurations.GetRawConfigurationAsync(Key("uxe.s.r.c.u", project));
        await configurations.CreateOrUpdateConfigurationAsync(Key("rst.r", project), JObject.Parse("""{ "a": 2 }"""), Actor);
        await templates.CreateOrUpdateTemplateAsync(Org, project, View, AnnotationTypeCodes.Unit, JObject.Parse("""{ "t": 1 }"""), Actor);
        await configurations.GetRawConfigurationAsync(Key("uxe.s.r.c.u", project));
        await annotations.DeleteAnnotationAsync(Key("unt.r.gone", project), Actor);

        await keyValues.SetAsync(Org, project, View, "kv.one", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = SecretValue }, Caller);
        await keyValues.SetAsync(Org, project, View, "kv.two", new KeyValueWrite { Protection = KeyValueProtection.Public, Value = "2" }, Caller);
        await keyValues.SetAsync(Org, project, View, "kv.two", new KeyValueWrite { Protection = KeyValueProtection.Public, Value = "3" }, Caller);
        await keyValues.SetAsync(Org, project, View, "kv.gone", new KeyValueWrite { Protection = KeyValueProtection.Public, Value = "x" }, Caller);
        await keyValues.DeleteAsync(Org, project, View, "kv.gone", new KeyValueDeleteOptions(), Caller);

        var recordViewKey = FullKey.Create(AnnotationKey.Parse("rst.r"), Org, project, RecordView);
        await annotations.CreateAnnotationsFromStringAsync(Org, project, RecordView, ["rst.r"], Actor);
        await configurations.CreateOrUpdateConfigurationAsync(recordViewKey, JObject.Parse("""{ "v": 1 }"""), Actor);
    }

    // What the listings return, as lists of names; nothing here writes but the usage snapshot of today, which every
    // listing takes again (a read of a configuration may cache it, so none is read).
    private async Task<Dictionary<string, IReadOnlyList<string>>> ListEverythingAsync(string project)
    {
        var all = Enum.GetValues<AnnotationType>();
        var configurations = await Configurations.ListConfigurationsAsync(Org, project, View);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Usage.TakeSnapshotAsync(today, TestContext.Current.CancellationToken);
        var usage = (await Usage.GetReportAsync(Org, project, today, today, TestContext.Current.CancellationToken)).Days.Should().ContainSingle().Subject.Values;

        return new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["annotations"] = Keys(await ReadAllAsync(new AnnotationsRequest { Organization = Org, Project = project, View = View, Types = all })),
            ["view annotations"] = Keys(await Annotations.GetViewAnnotationsAsync(Org, project, View)),
            ["deleted annotations"] = Keys((await Annotations.GetDeletedAnnotationsAsync(Org, project, View, rootsOnly: false)).Annotations),
            ["descendants of rst.r"] = Keys(await ReadAllAsync(new AnnotationsRequest
            {
                Organization = Org,
                Project = project,
                View = View,
                Types = all,
                DescendantsOf = AnnotationKey.Parse("rst.r"),
            })),
            ["history of rst.r"] = (await Annotations.GetAnnotationHistoryAsync(Key("rst.r", project)))!.Entries.Select(entry => entry.Action.ToString()).ToList(),
            ["configurations"] = configurations.Configurations.Select(JsonConvert.SerializeObject).Order(StringComparer.Ordinal).ToList(),
            ["configuration count"] = [configurations.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)],
            ["configuration versions of rst.r"] = (await Configurations.GetConfigurationVersionsAsync(Key("rst.r", project)))
                .Select(version => version.Version.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Order(StringComparer.Ordinal)
                .ToList(),
            ["configuration histories"] = (await Configurations.GetConfigurationHistoriesAsync(Org, project, View, TestContext.Current.CancellationToken))
                .Select(JsonConvert.SerializeObject)
                .Order(StringComparer.Ordinal)
                .ToList(),
            ["templates"] = (await Templates.ListTemplatesAsync(Org, project, View)).Select(JsonConvert.SerializeObject).ToList(),
            ["views"] = (await Views.GetViewsAsync(Org, project, discover: true)).Select(view => view.Name).ToList(),
            ["key/values"] = (await KeyValues.ListAsync(Org, project, View, new KeyValueListRequest())).Items.Select(item => item.Key).ToList(),
            ["deleted key/values"] = (await KeyValues.ListAsync(Org, project, View, new KeyValueListRequest { State = KeyValueState.Deleted })).Items.Select(item => item.Key).ToList(),
            ["versions of kv.two"] = (await KeyValues.GetVersionsAsync(Org, project, View, "kv.two")).Select(version => version.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList(),
            [$"{RecordView} annotations"] = Keys(await Annotations.GetViewAnnotationsAsync(Org, project, RecordView)),
            [$"{RecordView} configurations"] = (await Configurations.ListConfigurationsAsync(Org, project, RecordView)).Configurations.Select(item => item.AnnotationKey).ToList(),

            // the gauges of the snapshot: organization-wide queries over every partition of the pairs, where their records are
            ["key/value usage"] = KeyValueUsageMeters.Gauges
                .Order(StringComparer.Ordinal)
                .Select(meter => $"{meter}={usage.GetValueOrDefault(meter).ToString(System.Globalization.CultureInfo.InvariantCulture)}")
                .ToList(),
            ["key/values in use, Public"] = Counts(await Policies.CountInUseAsync(Org, project, KeyValueProtection.Public, TestContext.Current.CancellationToken)),
            ["key/values in use, Standard"] = Counts(await Policies.CountInUseAsync(Org, project, KeyValueProtection.Standard, TestContext.Current.CancellationToken)),
        };
    }

    private static List<string> Counts(IReadOnlyDictionary<string, int> counts)
    {
        return counts
            .Select(pair => $"{pair.Key}={pair.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}")
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static FullKey Key(string annotationKey, string project)
    {
        return FullKey.Create(AnnotationKey.Parse(annotationKey), Org, project, View);
    }

    private static List<string> Keys(IEnumerable<Annotation> annotations)
    {
        return annotations.Select(annotation => annotation.AnnotationKey.ToString()).Order(StringComparer.Ordinal).ToList();
    }

    // Follows the continuation token to the end, as a client does.
    private async Task<List<Annotation>> ReadAllAsync(AnnotationsRequest request)
    {
        var annotations = new List<Annotation>();

        do
        {
            var page = await Annotations.GetAnnotationsAsync(request);
            annotations.AddRange(page.Annotations);
            request.ContinuationToken = page.ContinuationToken;
        }
        while (request.ContinuationToken is not null);

        return annotations;
    }
}
