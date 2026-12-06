#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The change records of the annotation writes (spec 424-49, 2.4 and 2.5): each batch of a write's plan carries one
// record of the entries of its units, so a create records its ancestors, and a delete, restore or purge its whole cascade
// with the configurations hidden, shown again or removed with it. The service under test runs over an
// InterceptedRepositoryProvider, the setup goes through the shared services; every test has its own project.
public class AnnotationChangeRecordTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Organization = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;
    private const string UnitOfExecution = "uxe.s.r.c.u";

    // Cosmos DB's limit of operations in one transactional batch.
    private const int MaxBatchOperations = 100;

    // An actor with a display name, which no record keeps.
    private static readonly AuditActor Editor = AuditActor.Account("user_ann_editor", "Annotation Editor");

    private IAnnotationService Annotations => Context.Services.GetRequiredService<IAnnotationService>();

    private IConfigurationService Configurations => Context.Services.GetRequiredService<IConfigurationService>();

    [Fact]
    public async Task Create_RecordsTheKeyAndTheAncestorsCreatedOnTheWay()
    {
        const string project = "chg-ann-create";
        var (annotations, storage) = CreateService();

        await annotations.CreateAnnotationsFromStringAsync(Organization, project, View, [UnitOfExecution], Editor);

        var records = await Context.ReadProjectChangeRecordsAsync(project);
        records.Entries().Should().BeEquivalentTo(new[]
        {
            Annotation(UnitOfExecution, ChangeOperations.Created, ChangeCause.Direct),
            Annotation("sbt.s", ChangeOperations.Created, ChangeCause.Ancestor),
            Annotation("rst.r", ChangeOperations.Created, ChangeCause.Ancestor),
            Annotation("cnt.s.c", ChangeOperations.Created, ChangeCause.Ancestor),
            Annotation("usg.s.r", ChangeOperations.Created, ChangeCause.Ancestor),
            Annotation("unt.r.u", ChangeOperations.Created, ChangeCause.Ancestor),
            Annotation("exe.s.r.c", ChangeOperations.Created, ChangeCause.Ancestor),
        });
        ShouldBeTheRecordsOfTheWrite(project, records);

        // one record in every batch that wrote entries, as its last operation
        storage.Interceptor.Batches.Where(batch => batch.HasChangeRecord).Select(batch => batch.RecordIdOf())
            .Should().BeEquivalentTo(records.Select(record => record.Id));
    }

    [Fact]
    public async Task Update_RecordsUpdated_AndNothingWithoutAChange()
    {
        const string project = "chg-ann-update";
        var key = Key("rst.r", project);
        await Annotations.CreateAnnotationAsync(Organization, Model("rst.r", project) with { Title = "One" });
        var (annotations, storage) = CreateService();

        var updated = await NewRecordsAsync(key, () => annotations.SetAnnotationAsync(Organization, Model("rst.r", project) with { Title = "Two" }, Editor));

        var record = updated.Should().ContainSingle().Subject;
        record.Changes.Should().Equal(Annotation("rst.r", ChangeOperations.Updated, ChangeCause.Direct));
        ShouldBeTheRecordsOfTheWrite(project, updated);
        storage.Interceptor.Batches.Should().ContainSingle().Which.RecordIdOf().Should().Be(record.Id);

        storage.Interceptor.Reset();
        var unchanged = await NewRecordsAsync(key, () => annotations.SetAnnotationAsync(Organization, Model("rst.r", project) with { Title = "Two" }, Editor));

        unchanged.Should().BeEmpty();
        storage.Interceptor.Batches.Should().BeEmpty("an update that changes nothing writes nothing");
    }

    [Fact]
    public async Task Delete_RecordsTheCascadeWithItsConfigurations()
    {
        const string project = "chg-ann-delete";
        var root = await CreateTreeWithConfigurationsAsync(project);
        var subjectBefore = await Context.ReadChangeRecordsAsync(Key("sbt.s", project));
        var (annotations, storage) = CreateService();

        AnnotationDeletionResult? result = null;
        var records = await NewRecordsAsync(root, async () => result = await annotations.DeleteAnnotationAsync(root, Editor));

        var deletionId = result!.Deletion.DeletionId;
        records.Entries().Should().BeEquivalentTo(
            CascadeOf(result.DeletedKeys, ChangeOperations.Deleted, deletionId, ChangeOperations.Deleted, root.Annotation.ToString()));
        ShouldBeTheRecordsOfTheWrite(project, records);
        storage.Interceptor.Batches.Where(batch => batch.HasChangeRecord).Select(batch => batch.RecordIdOf())
            .Should().BeEquivalentTo(records.Select(record => record.Id));

        // the subject only drops the names of its deleted children: no change of its own
        (await Context.ReadChangeRecordsAsync(Key("sbt.s", project))).Should().HaveCount(subjectBefore.Count);
    }

    [Fact]
    public async Task Restore_RecordsTheRestoredNodesWithTheirConfigurations()
    {
        const string project = "chg-ann-restore";
        var root = await CreateTreeWithConfigurationsAsync(project);
        var deletion = await Annotations.DeleteAnnotationAsync(root, Editor);
        var (annotations, _) = CreateService();

        AnnotationRestoreResult? result = null;
        var records = await NewRecordsAsync(root, async () => result = await annotations.RestoreAnnotationsAsync(Organization, project, View, [root.Annotation], Editor));

        result!.Failed.Should().BeEmpty();
        records.Entries().Should().BeEquivalentTo(
            CascadeOf(deletion.DeletedKeys, ChangeOperations.Restored, deletion.Deletion.DeletionId, ChangeOperations.Restored, root.Annotation.ToString()));
        ShouldBeTheRecordsOfTheWrite(project, records);
    }

    [Fact]
    public async Task Purge_RecordsThePurgedNodesWithTheirConfigurations()
    {
        const string project = "chg-ann-purge";
        var root = await CreateTreeWithConfigurationsAsync(project);
        var (annotations, _) = CreateService();
        var deletion = await annotations.DeleteAnnotationAsync(root, Editor);
        var earlier = await Context.ReadChangeRecordsAsync(root);
        earlier.Should().NotBeEmpty("the delete recorded the cascade");

        AnnotationPurgeResult? result = null;
        var records = await NewRecordsAsync(root, async () => result = await annotations.PurgeAnnotationAsync(root, Editor));

        result!.PurgedKeys.Should().BeEquivalentTo(deletion.DeletedKeys);
        records.Entries().Should().BeEquivalentTo(
            CascadeOf(deletion.DeletedKeys, ChangeOperations.Purged, deletion.Deletion.DeletionId, ChangeOperations.Deleted, root.Annotation.ToString()));
        ShouldBeTheRecordsOfTheWrite(project, records);

        // the purge deletes the items of the keys, never the records of their earlier changes
        (await Context.ReadChangeRecordsAsync(root)).Select(record => record.Id).Should().Contain(earlier.Select(record => record.Id));
    }

    // A re-create retires the configuration of the deleted annotation: a created event and a configuration event.
    [Fact]
    public async Task Recreate_RecordsRecreatedAndTheRetiredConfiguration()
    {
        const string project = "chg-ann-recreate";
        var key = Key("rst.r", project);
        await Annotations.CreateAnnotationAsync(Organization, Model("rst.r", project));
        await Configurations.CreateOrUpdateConfigurationAsync(key, JObject.Parse("""{ "a": 1 }"""), Editor);
        var deletion = await Annotations.DeleteAnnotationAsync(key, Editor);
        var (annotations, _) = CreateService();

        var records = await NewRecordsAsync(key, () => annotations.CreateAnnotationAsync(Organization, Model("rst.r", project), Editor));

        records.Entries().Should().Equal(
            Annotation("rst.r", ChangeOperations.Recreated, ChangeCause.Direct, deletion.Deletion.DeletionId),
            ChangeEntry.ForConfiguration("rst.r", ChangeOperations.Deleted, ChangeCause.Direct, deletionId: deletion.Deletion.DeletionId));
        ShouldBeTheRecordsOfTheWrite(project, records);
    }

    [Fact]
    public async Task BulkWriter_RecordsEveryKeyItCreatesOnce()
    {
        const string project = "chg-ann-bulk";
        var (annotations, _) = CreateService();
        IAnnotationBulkWriter writer = annotations;
        IReadOnlyList<Annotation> models = [Model(UnitOfExecution, project), Model("rst.other", project), Model("sbt.s", project)];

        var result = await writer.CreateMissingAnnotationsAsync(Organization, project, View, models, Editor);

        var records = await Context.ReadProjectChangeRecordsAsync(project);
        records.Entries().Select(entry => entry.Key).Should().OnlyHaveUniqueItems()
            .And.BeEquivalentTo(models.Select(model => model.AnnotationKey.ToString()).Concat(result.AncestorsCreated));
        records.Entries().Should().OnlyContain(entry => entry.Kind == ChangeKind.Annotation && entry.Operation == ChangeOperations.Created);
        records.Entries().Where(entry => entry.Cause == ChangeCause.Ancestor).Select(entry => entry.Key).Should().BeEquivalentTo(result.AncestorsCreated);
        ShouldBeTheRecordsOfTheWrite(project, records);

        // a second run creates nothing, so it records nothing
        await writer.CreateMissingAnnotationsAsync(Organization, project, View, models, Editor);
        (await Context.ReadProjectChangeRecordsAsync(project)).Should().HaveCount(records.Count);
    }

    // The units of a cascade are never split, and each batch keeps one operation for its record: no batch above 100
    // operations, one record per batch, every node once.
    [Fact]
    public async Task LargeCascade_WritesOneRecordPerBatch()
    {
        const string project = "chg-ann-large";
        var units = Enumerable.Range(0, 120).Select(index => Model($"unt.big.u{index:000}", project)).ToList();
        await ((IAnnotationBulkWriter)Annotations).CreateMissingAnnotationsAsync(Organization, project, View, units, Editor);
        var root = Key("rst.big", project);
        var (annotations, storage) = CreateService();

        AnnotationDeletionResult? result = null;
        var records = await NewRecordsAsync(root, async () => result = await annotations.DeleteAnnotationAsync(root, Editor));

        var recorded = storage.Interceptor.Batches.Where(batch => batch.HasChangeRecord).ToList();
        recorded.Should().HaveCountGreaterThan(2, "120 units do not fit one batch");
        recorded.Should().OnlyContain(batch => batch.Operations.Count <= MaxBatchOperations);
        recorded.Select(batch => batch.RecordIdOf()).Should().BeEquivalentTo(records.Select(record => record.Id));
        records.Entries().Select(entry => entry.Key).Should().OnlyHaveUniqueItems().And.BeEquivalentTo(result!.DeletedKeys);
        records.Should().HaveCount(recorded.Count, "a cascade of 121 nodes writes a record per batch, not per node");
    }

    [Fact]
    public async Task Patch_RecordsUpdated()
    {
        const string project = "chg-ann-patch";
        var key = Key("rst.r", project);
        await Annotations.CreateAnnotationAsync(Organization, Model("rst.r", project));
        var (annotations, storage) = CreateService();
        var patch = AnnotationPatch.Merge(JsonNode.Parse("""{ "Title": "patched" }""")!.AsObject());

        var records = await NewRecordsAsync(key, () => annotations.PatchAnnotationAsync(key, patch, Editor, AnnotationWriteCondition.None));

        var record = records.Should().ContainSingle().Subject;
        record.Changes.Should().Equal(Annotation("rst.r", ChangeOperations.Updated, ChangeCause.Direct));
        ShouldBeTheRecordsOfTheWrite(project, records);
        storage.Interceptor.Batches.Should().ContainSingle().Which.RecordIdOf().Should().Be(record.Id);
    }

    // A restore creates an ancestor that is gone (Created, Ancestor). No operation removes an ancestor while a
    // descendant stays, so the test deletes the items of the execution itself.
    [Fact]
    public async Task Restore_RecordsAMissingAncestorItCreates()
    {
        const string project = "chg-ann-restore-gone";
        await Annotations.CreateAnnotationsFromStringAsync(Organization, project, View, [UnitOfExecution], Editor);
        var target = Key(UnitOfExecution, project);
        var deletion = await Annotations.DeleteAnnotationAsync(target, Editor);
        var container = Context.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Organization).Container;
        await container.DeleteItemAsync<JObject>(AnnotationItemIds.Annotation(View, "exe.s.r.c"), target.GetCosmosPartitionKey());
        await container.DeleteItemAsync<JObject>(AnnotationItemIds.Audit(View, "exe.s.r.c"), target.GetCosmosPartitionKey());
        var (annotations, _) = CreateService();

        AnnotationRestoreResult? result = null;
        var records = await NewRecordsAsync(target, async () => result = await annotations.RestoreAnnotationsAsync(Organization, project, View, [target.Annotation], Editor));

        result!.Failed.Should().BeEmpty();
        result.CreatedKeys.Should().Equal("exe.s.r.c");
        records.Entries().Should().BeEquivalentTo(new[]
        {
            Annotation("exe.s.r.c", ChangeOperations.Created, ChangeCause.Ancestor),
            Annotation(UnitOfExecution, ChangeOperations.Restored, ChangeCause.Direct, deletion.Deletion.DeletionId),
        });
        ShouldBeTheRecordsOfTheWrite(project, records);
    }

    // A batch that only its record pushes above the request limit runs again without it, its streams read from their
    // start, and the record follows on its own: every item is written whole and every key recorded once.
    [Fact]
    public async Task BatchAboveTheRequestLimitWithItsRecord_CommitsWithoutItAndRecordsAfter()
    {
        const string project = "chg-ann-413";
        var (annotations, storage) = CreateService();
        storage.Interceptor.BeforeBatch = batch => Task.FromResult<HttpStatusCode?>(batch.HasChangeRecord ? HttpStatusCode.RequestEntityTooLarge : null);

        await annotations.CreateAnnotationsFromStringAsync(Organization, project, View, [UnitOfExecution], Editor);

        var records = await Context.ReadProjectChangeRecordsAsync(project);
        var failed = storage.Interceptor.Batches.Where(batch => batch.HasChangeRecord).ToList();
        failed.Should().NotBeEmpty().And.OnlyContain(batch => batch.StatusCode == HttpStatusCode.RequestEntityTooLarge);
        records.Select(record => record.Id).Should().BeEquivalentTo(failed.Select(batch => batch.RecordIdOf()), "each record follows its batch once");
        records.Entries().Select(entry => entry.Key).Should().OnlyHaveUniqueItems()
            .And.BeEquivalentTo([UnitOfExecution, "sbt.s", "rst.r", "cnt.s.c", "usg.s.r", "unt.r.u", "exe.s.r.c"]);
        ShouldBeTheRecordsOfTheWrite(project, records);

        foreach (var key in records.Entries().Select(entry => entry.Key))
        {
            (await Annotations.GetAnnotationAsync(Key(key, project))).Should().NotBeNull();
            (await Annotations.GetAnnotationHistoryAsync(Key(key, project)))!.Entries.Should().ContainSingle()
                .Which.Action.Should().Be(AnnotationAuditAction.Created, "the audit stream was read again from its start");
        }
    }

    // A batch too large without its record too refuses the write as before change events, and records nothing.
    [Fact]
    public async Task BatchAboveTheRequestLimitWithoutItsRecord_RefusesTheWrite()
    {
        const string project = "chg-ann-413-both";
        var (annotations, storage) = CreateService();
        storage.Interceptor.BeforeBatch = _ => Task.FromResult<HttpStatusCode?>(HttpStatusCode.RequestEntityTooLarge);

        var create = () => annotations.CreateAnnotationAsync(Organization, Model("rst.r", project), Editor);

        (await create.Should().ThrowAsync<InvalidInputException>()).Which.ErrorCode.Should().Be(ErrorCodes.BodyTooLarge);
        storage.Interceptor.Batches.Should().HaveCount(2, "the batch with its record, then without it");
        (await Context.ReadProjectChangeRecordsAsync(project)).Should().BeEmpty();
    }

    private static ChangeEntry Annotation(string key, string operation, ChangeCause cause, string? deletionId = null)
    {
        return ChangeEntry.ForAnnotation(key, operation, cause, deletionId);
    }

    // The entries of a cascade: the root Direct and the others Cascade, all of one deletion, and a configuration entry for
    // each node of CreateTreeWithConfigurationsAsync that has a configuration.
    private static IEnumerable<ChangeEntry> CascadeOf(IEnumerable<string> keys, string operation, string deletionId, string configurationOperation, string root)
    {
        foreach (var key in keys)
        {
            var cause = key == root ? ChangeCause.Direct : ChangeCause.Cascade;
            yield return Annotation(key, operation, cause, deletionId);

            if (key is "rst.r" or "unt.r.u" or UnitOfExecution)
            {
                yield return ChangeEntry.ForConfiguration(key, configurationOperation, cause, deletionId: deletionId);
            }
        }
    }

    private static FullKey Key(string annotationKey, string project)
    {
        return FullKey.Create(AnnotationKey.Parse(annotationKey), Organization, project, View);
    }

    private static Annotation Model(string annotationKey, string project)
    {
        return AnnotationFactory.CreateDefault(AnnotationKey.Parse(annotationKey), project, View);
    }

    // The records of a write by the editor: no origin, the editor without the display name, and every key in the
    // partition the record is stored in.
    private static void ShouldBeTheRecordsOfTheWrite(string project, IReadOnlyList<ChangeRecordEntity> records)
    {
        records.Should().NotBeEmpty();

        foreach (var record in records)
        {
            record.Organization.Should().Be(Organization);
            record.Project.Should().Be(project);
            record.View.Should().Be(View);
            record.Origin.Should().BeNull();
            record.Actor.Should().Be(ChangeActor.From(Editor));
            record.Changes.Should().OnlyContain(entry => Key(entry.Key, project).GetPartitionKey() == record.PartitionKey);
        }
    }

    private (CosmosAnnotationService Annotations, InterceptedRepositoryProvider Storage) CreateService()
    {
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        return (ActivatorUtilities.CreateInstance<CosmosAnnotationService>(Context.Services, storage, ChangeRecordTestHelpers.EnabledRecorder()), storage);
    }

    // The tree of a unit of execution, with configurations on the responsibility, the unit and the unit of execution;
    // returns the responsibility.
    private async Task<FullKey> CreateTreeWithConfigurationsAsync(string project)
    {
        await Annotations.CreateAnnotationsFromStringAsync(Organization, project, View, [UnitOfExecution], Editor);

        foreach (var key in new[] { "rst.r", "unt.r.u", UnitOfExecution })
        {
            await Configurations.CreateOrUpdateConfigurationAsync(Key(key, project), JObject.Parse("""{ "a": 1 }"""), Editor);
        }

        return Key("rst.r", project);
    }

    // The records the action left in the partition of the key.
    private async Task<IReadOnlyList<ChangeRecordEntity>> NewRecordsAsync(FullKey key, Func<Task> action)
    {
        var before = (await Context.ReadChangeRecordsAsync(key)).Select(record => record.Id).ToHashSet(StringComparer.Ordinal);
        await action();
        return (await Context.ReadChangeRecordsAsync(key)).Where(record => !before.Contains(record.Id)).ToList();
    }
}
