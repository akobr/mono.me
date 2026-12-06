#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The change records of the cache invalidation (spec 424-49, 2.5): every batch of patches carries one record of exactly
// the keys it patched (Invalidated, Inherited), with the write that caused it as the origin, in the partition of the
// batch; a batch holds 99 patches and its record. The service under test runs over an InterceptedRepositoryProvider,
// the setup goes through the shared services; every test has its own project.
public class InvalidationChangeRecordTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string View = Constants.DefaultViewName;

    // Cosmos DB's limit of operations in one transactional batch.
    private const int MaxBatchOperations = 100;

    private static readonly AuditActor Writer = AuditActor.Account("user_inv_writer", "Invalidation Writer");

    private IAnnotationService Annotations => Context.Services.GetRequiredService<IAnnotationService>();

    private IConfigurationService Configurations => Context.Services.GetRequiredService<IConfigurationService>();

    private IConfigurationTemplateService Templates => Context.Services.GetRequiredService<IConfigurationTemplateService>();

    [Fact]
    public async Task ResponsibilityWrite_RecordsEveryPatchedKeyOnceWithTheBatchOfItsPatch()
    {
        var (responsibility, unitOfExecution) = await CreateTreeAsync("chg-inv-many");
        await Configurations.CreateOrUpdateConfigurationAsync(responsibility, JObject.Parse("""{ "a": 1 }"""), AuditActor.System);
        await Configurations.GetRawConfigurationAsync(unitOfExecution);

        // more cached executions in the responsibility's partition than one batch holds
        var executions = await InsertCachedExecutionsAsync(responsibility, MaxBatchOperations + 50);
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        var configs = ActivatorUtilities.CreateInstance<CosmosConfigurationService>(Context.Services, storage, ChangeRecordTestHelpers.EnabledRecorder());

        await configs.CreateOrUpdateConfigurationAsync(responsibility, JObject.Parse("""{ "a": 2 }"""), Writer);

        var invalidations = storage.Interceptor.Batches.Where(batch => batch.IsInvalidation).ToList();
        var records = (await Context.ReadChangeRecordsAsync(responsibility)).ToDictionary(record => record.Id, StringComparer.Ordinal);

        invalidations.Should().NotBeEmpty();
        invalidations.Should().OnlyContain(batch => batch.Operations.Count <= MaxBatchOperations && batch.Writes.Count <= MaxBatchOperations - 1);
        invalidations.Should().Contain(batch => batch.Writes.Count == MaxBatchOperations - 1, "the executions fill a batch: 99 patches and the record");

        foreach (var batch in invalidations)
        {
            var record = records[batch.RecordIdOf()];
            record.Changes.Select(entry => entry.Key).Should().Equal(batch.PatchedKeys(View), "a record names exactly the keys of its batch's patches");
            record.Changes.Should().OnlyContain(entry => entry.Kind == ChangeKind.Configuration
                                                         && entry.Operation == ChangeOperations.Invalidated
                                                         && entry.Cause == ChangeCause.Inherited
                                                         && entry.Version == null
                                                         && entry.DeletionId == null);
            record.Origin.Should().Be(ChangeOrigin.Configuration(responsibility.Annotation.ToString()));
            record.Actor.Should().Be(ChangeActor.From(Writer), "the invalidation records the actor of the write that caused it");
            record.PartitionKey.Should().Be(responsibility.GetPartitionKey());
            record.Project.Should().Be(responsibility.ProjectName);
            record.View.Should().Be(View);
        }

        var invalidated = invalidations.SelectMany(batch => records[batch.RecordIdOf()].Changes).Select(entry => entry.Key).ToList();
        invalidated.Should().OnlyHaveUniqueItems().And.BeEquivalentTo(invalidations.SelectMany(batch => batch.PatchedKeys(View)));
        invalidated.Should().Contain(executions.Select(id => id[$"{View}.cnf.".Length..]));
        invalidated.Should().Contain(unitOfExecution.Annotation.ToString());
        invalidated.Should().NotContain(responsibility.Annotation.ToString(), "the write clears its own cache");

        // the write itself has its own record, outside of the invalidation
        var write = storage.Interceptor.Batches.Single(batch => batch.Contains(BatchOperationKind.Replace, RowId(responsibility)));
        records[write.RecordIdOf()].Changes.Should().Equal(ChangeEntry.ForConfiguration(responsibility.Annotation.ToString(), ChangeOperations.Written, ChangeCause.Direct, 2));
    }

    // A subject's descendants live in two partitions: its contexts beside it, its usages and what is below them in the
    // partitions of their responsibilities. Each partition gets the records of its own keys.
    [Fact]
    public async Task SubjectWrite_RecordsInThePartitionOfEachBatch()
    {
        var (responsibility, unitOfExecution) = await CreateTreeAsync("chg-inv-cross");
        var subject = FullKey.Create(unitOfExecution.Annotation.GetSubjectKey(), unitOfExecution);
        await Configurations.CreateOrUpdateConfigurationAsync(subject, JObject.Parse("""{ "a": 1 }"""), AuditActor.System);
        await Configurations.GetRawConfigurationAsync(unitOfExecution);
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        var configs = ActivatorUtilities.CreateInstance<CosmosConfigurationService>(Context.Services, storage, ChangeRecordTestHelpers.EnabledRecorder());

        await configs.CreateOrUpdateConfigurationAsync(subject, JObject.Parse("""{ "a": 2 }"""), Writer);

        var subjectRecords = (await Context.ReadChangeRecordsAsync(subject)).Where(record => record.Origin is not null).ToList();
        var responsibilityRecords = (await Context.ReadChangeRecordsAsync(responsibility)).Where(record => record.Origin is not null).ToList();
        var origin = ChangeOrigin.Configuration(subject.Annotation.ToString());

        subjectRecords.Entries().Select(entry => entry.Key).Should().BeEquivalentTo([unitOfExecution.Annotation.GetContextKey().ToString()]);
        responsibilityRecords.Entries().Select(entry => entry.Key).Should().BeEquivalentTo(
        [
            unitOfExecution.Annotation.GetUsageKey().ToString(),
            unitOfExecution.Annotation.GetExecutionKey().ToString(),
            unitOfExecution.Annotation.ToString(),
        ]);

        foreach (var record in subjectRecords.Concat(responsibilityRecords))
        {
            record.Origin.Should().Be(origin);
            record.Actor.Should().Be(ChangeActor.From(Writer));

            // every key of a record belongs to the partition the record is stored in
            record.Changes.Should().OnlyContain(entry => subject.GetPartitionKey(AnnotationKey.Parse(entry.Key)) == record.PartitionKey);
        }

        foreach (var batch in storage.Interceptor.Batches.Where(batch => batch.IsInvalidation))
        {
            var records = await Context.ReadRawChangeRecordsAsync(PartitionOf(batch, subject));
            records.Should().ContainSingle(record => record.Value<string>("id") == batch.RecordIdOf(), "the record is stored with its batch's patches");
        }
    }

    // A template write records the configurations it invalidates with the template as their origin; the template's own
    // batch writes no record (no template events yet).
    [Fact]
    public async Task TemplateWrite_RecordsTheTemplateAsTheOrigin()
    {
        var project = "chg-inv-template";
        var (responsibility, unitOfExecution) = await CreateTreeAsync(project);
        var unit = FullKey.Create(unitOfExecution.Annotation.GetUnitKey(), unitOfExecution);

        // a read caches the rows below a stored document, which the template's invalidation then patches
        await Configurations.CreateOrUpdateConfigurationAsync(responsibility, JObject.Parse("""{ "a": 1 }"""), AuditActor.System);
        await Configurations.GetRawConfigurationAsync(unitOfExecution);
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        var templates = ActivatorUtilities.CreateInstance<CosmosConfigurationTemplateService>(Context.Services, storage, ChangeRecordTestHelpers.EnabledRecorder());

        await templates.CreateOrUpdateTemplateAsync(TestConstants.Organization, project, View, AnnotationTypeCodes.Unit, JObject.Parse("""{ "t": 1 }"""), Writer);

        var invalidations = storage.Interceptor.Batches.Where(batch => batch.IsInvalidation).ToList();
        var records = (await Context.ReadChangeRecordsAsync(responsibility)).Where(record => record.Origin is not null).ToList();

        invalidations.Should().NotBeEmpty();
        records.Select(record => record.Id).Should().BeEquivalentTo(invalidations.Select(batch => batch.RecordIdOf()));
        records.Entries().Select(entry => entry.Key).Should().BeEquivalentTo(invalidations.SelectMany(batch => batch.PatchedKeys(View)));
        records.Entries().Select(entry => entry.Key).Should().Contain([unit.Annotation.ToString(), unitOfExecution.Annotation.ToString()]);
        records.Should().OnlyContain(record => record.Origin == ChangeOrigin.Template(AnnotationTypeCodes.Unit) && record.Actor == ChangeActor.From(Writer));
        storage.Interceptor.Batches.Where(batch => !batch.IsInvalidation).Should().OnlyContain(batch => !batch.HasChangeRecord, "a template write records no change of its own");
        (await Context.ReadRawChangeRecordsAsync($"{project}.template")).Should().BeEmpty();
    }

    // A template delete invalidates as its write does; its records carry the actor of the delete (spec 424-49, 2.6).
    [Fact]
    public async Task TemplateDelete_RecordsTheActorOfTheDelete()
    {
        var project = "chg-inv-template-del";
        var (responsibility, unitOfExecution) = await CreateTreeAsync(project);
        var unit = FullKey.Create(unitOfExecution.Annotation.GetUnitKey(), unitOfExecution);
        await Configurations.CreateOrUpdateConfigurationAsync(responsibility, JObject.Parse("""{ "a": 1 }"""), AuditActor.System);
        await Templates.CreateOrUpdateTemplateAsync(TestConstants.Organization, project, View, AnnotationTypeCodes.Unit, JObject.Parse("""{ "t": 1 }"""), AuditActor.System);
        await Configurations.GetRawConfigurationAsync(unitOfExecution);
        var before = (await Context.ReadChangeRecordsAsync(responsibility)).Select(record => record.Id).ToHashSet(StringComparer.Ordinal);
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        var templates = ActivatorUtilities.CreateInstance<CosmosConfigurationTemplateService>(Context.Services, storage, ChangeRecordTestHelpers.EnabledRecorder());

        (await templates.DeleteTemplateAsync(TestConstants.Organization, project, View, AnnotationTypeCodes.Unit, Writer)).Should().BeTrue();

        var invalidations = storage.Interceptor.Batches.Where(batch => batch.IsInvalidation).ToList();
        var records = (await Context.ReadChangeRecordsAsync(responsibility)).Where(record => !before.Contains(record.Id)).ToList();

        invalidations.Should().NotBeEmpty();
        records.Select(record => record.Id).Should().BeEquivalentTo(invalidations.Select(batch => batch.RecordIdOf()));
        records.Entries().Select(entry => entry.Key).Should().Contain([unit.Annotation.ToString(), unitOfExecution.Annotation.ToString()]);
        records.Should().OnlyContain(record => record.Origin == ChangeOrigin.Template(AnnotationTypeCodes.Unit) && record.Actor == ChangeActor.From(Writer));
    }

    // A batch that meets a deleted item commits nothing, its record included; the chunk is then patched item by item and
    // its record follows alone, with the keys the fallback patched.
    [Fact]
    public async Task FallbackAfterADeletedItem_RecordsThePatchedKeysAfterThePatches()
    {
        var (responsibility, unitOfExecution) = await CreateTreeAsync("chg-inv-fallback");
        await Configurations.CreateOrUpdateConfigurationAsync(responsibility, JObject.Parse("""{ "a": 1 }"""), AuditActor.System);
        await Configurations.GetRawConfigurationAsync(unitOfExecution);
        var before = (await Context.ReadChangeRecordsAsync(responsibility)).Select(record => record.Id).ToHashSet(StringComparer.Ordinal);
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        var configs = ActivatorUtilities.CreateInstance<CosmosConfigurationService>(Context.Services, storage, ChangeRecordTestHelpers.EnabledRecorder());
        storage.Interceptor.BeforeBatch = batch => Task.FromResult<HttpStatusCode?>(batch.IsInvalidation ? HttpStatusCode.NotFound : null);

        await configs.CreateOrUpdateConfigurationAsync(responsibility, JObject.Parse("""{ "a": 2 }"""), Writer);

        var failed = storage.Interceptor.Batches.Where(batch => batch.IsInvalidation).ToList();
        var records = (await Context.ReadChangeRecordsAsync(responsibility))
            .Where(record => !before.Contains(record.Id) && record.Origin is not null)
            .ToList();

        failed.Should().NotBeEmpty().And.OnlyContain(batch => batch.StatusCode == HttpStatusCode.NotFound);
        records.Select(record => record.Id).Should().NotIntersectWith(failed.Select(batch => batch.RecordIdOf()), "a failed batch commits no record");
        records.Should().HaveCount(failed.Count, "one record follows each chunk the fallback patched");
        records.Entries().Select(entry => entry.Key).Should().OnlyHaveUniqueItems().And.BeEquivalentTo(failed.SelectMany(batch => batch.PatchedKeys(View)));
        records.Should().OnlyContain(record => record.Origin == ChangeOrigin.Configuration(responsibility.Annotation.ToString()) && record.Actor == ChangeActor.From(Writer));
        (await Configurations.GetRawConfigurationAsync(unitOfExecution))!.Content["a"]!.Value<int>().Should().Be(2);
    }

    // Without change events the invalidation patches 100 items a batch and records nothing, as before them.
    [Fact]
    public async Task WithoutChangeEvents_PatchesFullBatchesAndRecordsNothing()
    {
        var (responsibility, unitOfExecution) = await CreateTreeAsync("chg-inv-off");
        await Configurations.CreateOrUpdateConfigurationAsync(responsibility, JObject.Parse("""{ "a": 1 }"""), AuditActor.System);
        await Configurations.GetRawConfigurationAsync(unitOfExecution);
        await InsertCachedExecutionsAsync(responsibility, MaxBatchOperations + 50);
        var before = (await Context.ReadRawChangeRecordsAsync(responsibility.GetPartitionKey())).Count;
        var storage = new InterceptedRepositoryProvider(Context.Services.GetRequiredService<IContainerRepositoryProvider>());
        var configs = ActivatorUtilities.CreateInstance<CosmosConfigurationService>(Context.Services, storage, ChangeRecordTestHelpers.DisabledRecorder());

        await configs.CreateOrUpdateConfigurationAsync(responsibility, JObject.Parse("""{ "a": 2 }"""), Writer);

        var invalidations = storage.Interceptor.Batches.Where(batch => batch.IsInvalidation).ToList();
        invalidations.Should().Contain(batch => batch.Operations.Count == MaxBatchOperations);
        storage.Interceptor.Batches.Should().OnlyContain(batch => !batch.HasChangeRecord);
        (await Context.ReadRawChangeRecordsAsync(responsibility.GetPartitionKey())).Should().HaveCount(before);
        (await Configurations.GetRawConfigurationAsync(unitOfExecution))!.Content["a"]!.Value<int>().Should().Be(2);
    }

    private static string RowId(FullKey key)
    {
        return $"{key.ViewName}.cnf.{key.Annotation}";
    }

    // The partition of a batch's patches, from the key of its first patch.
    private static string PartitionOf(RecordedBatch batch, FullKey anyKey)
    {
        return anyKey.GetPartitionKey(AnnotationKey.Parse(batch.PatchedKeys(View)[0]));
    }

    private async Task<(FullKey Responsibility, FullKey UnitOfExecution)> CreateTreeAsync(string project)
    {
        var annotationKey = AnnotationKey.CreateUnitOfExecution("s", "r", "c", "u");
        await Annotations.CreateAnnotationsFromStringAsync(TestConstants.Organization, project, View, [annotationKey.ToString()], AnnotationServiceTestExtensions.TestActor);
        var unitOfExecution = FullKey.Create(annotationKey, TestConstants.Organization, project, View);
        return (FullKey.Create(annotationKey.GetResponsibilityKey(), unitOfExecution), unitOfExecution);
    }

    // Cached rows of executions without annotations, as CosmosConfigurationInvalidationOrderTests writes them: the
    // invalidation needs only their id, project and view.
    private async Task<List<string>> InsertCachedExecutionsAsync(FullKey responsibility, int count)
    {
        var container = Context.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(TestConstants.Organization).Container;
        var ids = Enumerable.Range(0, count)
            .Select(index => $"{View}.cnf.exe.raw{index}.{responsibility.Annotation.Name}.c")
            .ToList();

        foreach (var chunk in ids.Chunk(MaxBatchOperations))
        {
            var batch = container.CreateTransactionalBatch(responsibility.GetCosmosPartitionKey());

            foreach (var id in chunk)
            {
                batch.UpsertItem(new JObject
                {
                    ["id"] = id,
                    ["PartitionKey"] = responsibility.GetPartitionKey(),
                    ["Organization"] = responsibility.OrganizationName,
                    ["AnnotationKey"] = id[$"{View}.cnf.".Length..],
                    ["Name"] = "c",
                    ["ProjectName"] = responsibility.ProjectName,
                    ["ViewName"] = View,
                    ["Version"] = 0,
                    ["AffectedCounter"] = 0,
                    ["Content"] = new JObject(),
                    ["CalculatedContent"] = JObject.Parse("""{ "a": 1 }"""),
                    ["CalculatedContentHash"] = "00000000",
                    ["Modified"] = JObject.FromObject(AuditStamp.Of(AuditActor.System, DateTimeOffset.UtcNow)),
                });
            }

            using var response = await batch.ExecuteAsync();
            response.IsSuccessStatusCode.Should().BeTrue();
        }

        return ids;
    }
}
