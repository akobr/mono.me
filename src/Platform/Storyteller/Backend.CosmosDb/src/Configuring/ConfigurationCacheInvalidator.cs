using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Entities;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using _42.Platform.Storyteller.Entities.Configurations;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Cosmos.Linq;
using PartitionKey = Microsoft.Azure.Cosmos.PartitionKey;

namespace _42.Platform.Storyteller.Configuring;

internal static class ConfigurationCacheInvalidator
{
    // Cosmos DB limit of operations in one transactional batch
    public const int MaxBatchOperations = 100;

    private const int MaxParallelBatches = 8;

    // Configuration types which merge the template of the key type (the type itself and all its descendants, see BuildInheritanceGraph)
    private static readonly IReadOnlyDictionary<string, string[]> TemplateAffectedTypeCodes
        = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            {
                AnnotationTypeCodes.Responsibility,
                [AnnotationTypeCodes.Responsibility, AnnotationTypeCodes.Unit, AnnotationTypeCodes.Usage, AnnotationTypeCodes.Execution, AnnotationTypeCodes.UnitOfExecution]
            },
            { AnnotationTypeCodes.Unit, [AnnotationTypeCodes.Unit, AnnotationTypeCodes.UnitOfExecution] },
            {
                AnnotationTypeCodes.Subject,
                [AnnotationTypeCodes.Subject, AnnotationTypeCodes.Usage, AnnotationTypeCodes.Context, AnnotationTypeCodes.Execution, AnnotationTypeCodes.UnitOfExecution]
            },
            { AnnotationTypeCodes.Usage, [AnnotationTypeCodes.Usage, AnnotationTypeCodes.Execution, AnnotationTypeCodes.UnitOfExecution] },
            { AnnotationTypeCodes.Context, [AnnotationTypeCodes.Context, AnnotationTypeCodes.Execution, AnnotationTypeCodes.UnitOfExecution] },
            { AnnotationTypeCodes.Execution, [AnnotationTypeCodes.Execution, AnnotationTypeCodes.UnitOfExecution] },
            { AnnotationTypeCodes.UnitOfExecution, [AnnotationTypeCodes.UnitOfExecution] },
        };

    // The levels of BuildInheritanceGraph: every ancestor of a configuration is on a lower level
    private static readonly IReadOnlyDictionary<string, int> Levels
        = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { AnnotationTypeCodes.Responsibility, 0 },
            { AnnotationTypeCodes.Subject, 0 },
            { AnnotationTypeCodes.Unit, 1 },
            { AnnotationTypeCodes.Usage, 1 },
            { AnnotationTypeCodes.Context, 1 },
            { AnnotationTypeCodes.Execution, 2 },
            { AnnotationTypeCodes.UnitOfExecution, 3 },
        };

    // Set to null instead of remove, a remove of a missing property fails the whole batch
    private static readonly IReadOnlyList<PatchOperation> InvalidationPatch =
    [
        PatchOperation.Set<object?>($"/{nameof(ConfigurationEntity.CalculatedContent)}", null),
        PatchOperation.Set<object?>($"/{nameof(ConfigurationEntity.CalculatedContentHash)}", null),
        PatchOperation.Increment($"/{nameof(ConfigurationEntity.AffectedCounter)}", 1),
    ];

    public static IReadOnlyCollection<string> GetTemplateAffectedTypeCodes(string typeCode)
    {
        return TemplateAffectedTypeCodes.TryGetValue(typeCode, out var codes)
            ? codes
            : throw new ArgumentOutOfRangeException(nameof(typeCode), typeCode, "Unknown annotation type code.");
    }

    /// <summary>
    /// Invalidates cached calculations of all configurations in the view which merge the view template of the given type.
    /// The change records name the template of the type as their origin.
    /// </summary>
    public static Task InvalidateForTemplateAsync(
        OrganizationContainer repository,
        string projectName,
        string viewName,
        string typeCode,
        ChangeActor? actor = null,
        ChangeRecorder? recorder = null)
    {
        var targets = GetTemplateAffectedTypeCodes(typeCode)
            .Select(code => new InvalidationTarget(code, BuildTemplatePredicate(projectName, viewName, [code])))
            .ToList();

        return InvalidateAsync(repository, projectName, viewName, targets, ChangeOrigin.Template(typeCode), actor, recorder);
    }

    /// <summary>
    /// Invalidates cached calculations level by level, from the roots to the units of execution. A level is queried
    /// only after every item of the levels above it is patched, so a calculation that reads its item after the patch
    /// reads only ancestors that are patched already, and an item created after its level was queried was created
    /// after them. A failure stops before the next level.
    /// With change events on, every batch of patches carries the change record of its keys (Invalidated, Inherited,
    /// the origin and the actor of the write that caused the invalidation); the targets are in the project and view of
    /// that write.
    /// </summary>
    public static async Task InvalidateAsync(
        OrganizationContainer repository,
        string projectName,
        string viewName,
        IReadOnlyCollection<InvalidationTarget> targets,
        ChangeOrigin origin,
        ChangeActor? actor = null,
        ChangeRecorder? recorder = null)
    {
        var recording = recorder?.IsEnabled == true
            ? new InvalidationRecording(recorder, projectName, viewName, origin, actor)
            : null;

        foreach (var level in targets.GroupBy(target => GetLevel(target.TypeCode)).OrderBy(level => level.Key))
        {
            var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            foreach (var target in level)
            {
                await CollectAsync(repository, target, groups);
            }

            await PatchAsync(repository, groups, recording);
        }
    }

    // A code without a level goes after every known level. Throwing would come after the write committed and leave its
    // invalidation pending for every later request.
    private static int GetLevel(string typeCode)
    {
        return Levels.TryGetValue(typeCode, out var level)
            ? level
            : int.MaxValue;
    }

    private static async Task CollectAsync(OrganizationContainer repository, InvalidationTarget target, Dictionary<string, List<string>> groups)
    {
        // a target across partitions is routed by the organization's key prefix; the predicate on the organization
        // keeps the items of other organizations out, the prefix alone does not guarantee it
        var organization = repository.Organization;
        var feed = repository.Container.GetItemLinqQueryable<ConfigurationEntity>(
                requestOptions: new QueryRequestOptions
                {
                    PartitionKey = target.PartitionKey ?? repository.Prefix,
                    MaxItemCount = CosmosConstants.MaxItemCountPerPage,
                })
            .Where(config => config.Organization == organization)
            .Where(target.Predicate)
            .Where(config => !config.AnnotationDeletionId.IsDefined())
            .Select(config => new EntityIndices { PartitionKey = config.PartitionKey, Id = config.Id })
            .ToFeedIterator();

        while (feed.HasMoreResults)
        {
            foreach (var indices in await feed.ReadNextAsync())
            {
                AddToGroup(groups, indices.PartitionKey, indices.Id);
            }
        }
    }

    // The groups are keyed by the partition of their items, which is also the partition of their change records.
    private static async Task PatchAsync(
        OrganizationContainer repository,
        Dictionary<string, List<string>> groups,
        InvalidationRecording? recording)
    {
        using var throttler = new SemaphoreSlim(MaxParallelBatches);
        var tasks = new List<Task>();

        // a change record takes one operation of every batch
        var chunkSize = recording is null ? MaxBatchOperations : MaxBatchOperations - 1;

        foreach (var (partitionKeyValue, ids) in groups)
        {
            foreach (var chunk in ids.Chunk(chunkSize))
            {
                tasks.Add(PatchChunkAsync(repository, partitionKeyValue, chunk, recording, throttler));
            }
        }

        await Task.WhenAll(tasks);
    }

    private static async Task PatchChunkAsync(
        OrganizationContainer repository,
        string partitionKeyValue,
        string[] ids,
        InvalidationRecording? recording,
        SemaphoreSlim throttler)
    {
        await throttler.WaitAsync();

        try
        {
            var container = repository.Container;
            var partitionKey = repository.Key(partitionKeyValue);
            var batch = container.CreateTransactionalBatch(partitionKey);
            foreach (var id in ids)
            {
                batch.PatchItem(id, InvalidationPatch);
            }

            // the record of the chunk is the last operation, so it commits only with every patch of the chunk
            recording?.Recorder.Add(batch, recording.CreateRecord(repository.Organization, partitionKeyValue, ids));

            using var response = await batch.ExecuteAsync();
            if (response.IsSuccessStatusCode)
            {
                return;
            }

            if (!response.Any(result => result.StatusCode == HttpStatusCode.NotFound))
            {
                throw new ConfigurationStorageException(
                    $"Invalidation of cached configurations failed in partition {partitionKey} with status {response.StatusCode}: {response.ErrorMessage}",
                    response.StatusCode);
            }

            // an item has been deleted meanwhile, fall back to one-by-one patching (deleted items are skipped)
            var patchedIds = new List<string>(ids.Length);

            foreach (var id in ids)
            {
                using var itemResponse = await container.PatchItemStreamAsync(id, partitionKey, InvalidationPatch);
                if (!itemResponse.IsSuccessStatusCode && itemResponse.StatusCode != HttpStatusCode.NotFound)
                {
                    throw new ConfigurationStorageException(
                        $"Invalidation of cached configuration '{id}' failed with status {itemResponse.StatusCode}: {itemResponse.ErrorMessage}",
                        itemResponse.StatusCode);
                }

                if (itemResponse.IsSuccessStatusCode)
                {
                    patchedIds.Add(id);
                }
            }

            if (recording is not null && patchedIds.Count > 0)
            {
                await WriteFallbackRecordAsync(repository, partitionKeyValue, patchedIds, recording);
            }
        }
        finally
        {
            throttler.Release();
        }
    }

    // One record of the keys the fallback patched, after the patches. Its failure fails the invalidation, which then
    // stays pending and runs again: the keys get their events twice rather than never.
    private static async Task WriteFallbackRecordAsync(
        OrganizationContainer repository,
        string partitionKeyValue,
        IReadOnlyList<string> patchedIds,
        InvalidationRecording recording)
    {
        var record = recording.CreateRecord(repository.Organization, partitionKeyValue, patchedIds);

        if (record is null)
        {
            return;
        }

        try
        {
            await recording.Recorder.WriteAsync(repository, record);
        }
        catch (CosmosException exception)
        {
            throw new ConfigurationStorageException(
                $"The change record of the invalidated configurations in partition {partitionKeyValue} failed with status {exception.StatusCode}.",
                exception.StatusCode);
        }
    }

    private static void AddToGroup(Dictionary<string, List<string>> groups, string partitionKey, string id)
    {
        if (!groups.TryGetValue(partitionKey, out var ids))
        {
            ids = [];
            groups[partitionKey] = ids;
        }

        ids.Add(id);
    }

    private static Expression<Func<ConfigurationEntity, bool>> BuildTemplatePredicate(string projectName, string viewName, IEnumerable<string> typeCodes)
    {
        var config = Expression.Parameter(typeof(ConfigurationEntity), "config");
        var startsWith = typeof(string).GetMethod(nameof(string.StartsWith), [typeof(string)])!;
        var annotationKey = Expression.Property(config, nameof(Entity.AnnotationKey));

        Expression? anyType = null;
        foreach (var typeCode in typeCodes)
        {
            var isType = Expression.Call(annotationKey, startsWith, Expression.Constant($"{typeCode}."));
            anyType = anyType is null ? isType : Expression.OrElse(anyType, isType);
        }

        // only configuration items of the view ({view}.cnf.{annotationKey}), never history or annotation items
        var body = Expression.AndAlso(
            Expression.AndAlso(
                Expression.AndAlso(
                    Expression.Equal(Expression.Property(config, nameof(Entity.ProjectName)), Expression.Constant(projectName)),
                    Expression.Equal(Expression.Property(config, nameof(Entity.ViewName)), Expression.Constant(viewName))),
                Expression.Call(Expression.Property(config, nameof(Entity.Id)), startsWith, Expression.Constant($"{viewName}.{EntityIdPrefixTypes.Configuration}."))),
            anyType ?? Expression.Constant(false));

        return Expression.Lambda<Func<ConfigurationEntity, bool>>(body, config);
    }

    // The records of one invalidation: its view, origin and actor, and the recorder that writes them.
    private sealed record class InvalidationRecording(ChangeRecorder Recorder, string Project, string View, ChangeOrigin Origin, ChangeActor? Actor)
    {
        private readonly string _idPrefix = $"{View}.{EntityIdPrefixTypes.Configuration}.";

        // The record of the configuration items: each id is "{view}.cnf.{annotationKey}".
        public ChangeRecordEntity? CreateRecord(string organization, string partitionKeyValue, IReadOnlyList<string> ids)
        {
            var entries = ids
                .Select(id => ChangeEntry.ForConfiguration(GetAnnotationKey(id), ChangeOperations.Invalidated, ChangeCause.Inherited))
                .ToList();

            return Recorder.Create(organization, partitionKeyValue, Project, View, entries, Actor, Origin);
        }

        private string GetAnnotationKey(string id)
        {
            return id.StartsWith(_idPrefix, StringComparison.Ordinal) ? id[_idPrefix.Length..] : id;
        }
    }
}
