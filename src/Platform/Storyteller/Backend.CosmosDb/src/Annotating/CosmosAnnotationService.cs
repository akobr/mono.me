using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Binding;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.Entities;
using _42.Platform.Storyteller.Entities.Annotations;
using _42.Platform.Storyteller.Entities.Configurations;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Cosmos.Linq;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;

using PartitionKey = Microsoft.Azure.Cosmos.PartitionKey;

namespace _42.Platform.Storyteller.Annotating;

// Annotations in the organization container. Every write records its audit entry in the same transactional batch
// (and, with change events on, the change record of its keys), and a soft-deleted annotation is invisible to every read
// except the reads of deleted annotations.
public partial class CosmosAnnotationService : IAnnotationService
{
    private const int MaxAttempts = 3;

    // waves of a batch plan (see BatchPlan): the relation arrays of other annotations are written last
    private const int RelationsWave = 10;

    // the answer to a continuation token whose Cosmos DB part Cosmos DB rejects, for every list of annotations
    private const string InvalidContinuationTokenMessage = "The continuation token is not valid; list again without it.";

    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly AnnotationItemSerializer _serializer;
    private readonly AnnotationAuditStore _audit;
    private readonly AnnotationOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ChangeRecorder? _changeRecorder;

    // Without a change recorder (or with change events off) the writes record no changes.
    public CosmosAnnotationService(
        IContainerRepositoryProvider repositoryProvider,
        AnnotationItemSerializer serializer,
        AnnotationAuditStore audit,
        IOptions<AnnotationOptions> options,
        TimeProvider timeProvider,
        ChangeRecorder? changeRecorder = null)
    {
        _repositoryProvider = repositoryProvider;
        _serializer = serializer;
        _audit = audit;
        _options = options.Value;
        _timeProvider = timeProvider;
        _changeRecorder = changeRecorder;
    }

    private enum PendingKind
    {
        Create = 0,
        Restore,
    }

    // The most items a page of an annotation list reads per type, and the count after which a page ends at a type
    // boundary. A test sets a small one to page through a few items.
    internal int PageSize { get; init; } = CosmosConstants.MaxItemCountPerPage;

    public async Task<bool> ExistAnnotationAsync(FullKey fullKey)
    {
        var node = await Store(fullKey.OrganizationName).LoadAsync(fullKey, withConfiguration: false, withAudit: false);
        return node.State == AnnotationItemState.Active;
    }

    public async Task<Annotation?> GetAnnotationAsync(FullKey fullKey)
    {
        return (await GetAnnotationWithMarkerAsync(fullKey)).Value;
    }

    // The marker is the ETag of the annotation item in any state, and absent without an item.
    public async Task<MarkedRead<Annotation>> GetAnnotationWithMarkerAsync(FullKey fullKey)
    {
        var node = await Store(fullKey.OrganizationName).LoadAsync(fullKey, withConfiguration: false, withAudit: false);
        var annotation = node.State == AnnotationItemState.Active ? node.Entity!.ToModel() : null;
        return new MarkedRead<Annotation>(annotation, node.Entity is null ? BindingDependency.Absent : node.ETag);
    }

    public async Task<AnnotationsResponse> GetAnnotationsAsync(AnnotationsRequest request)
    {
        var model = new RequestProcessModel(request) { Now = _timeProvider.GetUtcNow() };

        var processFunctionsInOrder = new Func<RequestProcessModel, Task>[]
        {
            m => GetAnnotationsAsync<Responsibility, ResponsibilityEntity>(m, AnnotationType.Responsibility, model.PartitionKey),
            m => GetAnnotationsAsync<Subject, SubjectEntity>(m, AnnotationType.Subject, model.PartitionKey),
            m => GetAnnotationsAsync<Usage, UsageEntity>(m, AnnotationType.Usage, model.PartitionKey),
            m => GetAnnotationsAsync<Context, ContextEntity>(m, AnnotationType.Context, model.PartitionKey),
            m => GetAnnotationsAsync<Execution, ExecutionEntity>(m, AnnotationType.Execution, model.PartitionKey),
            m => GetAnnotationsAsync<Unit, UnitEntity>(m, AnnotationType.Unit, model.PartitionKey),
            m => GetAnnotationsAsync<UnitOfExecution, UnitOfExecutionEntity>(m, AnnotationType.UnitOfExecution, model.PartitionKey),
        };

        foreach (var processFunction in processFunctionsInOrder)
        {
            await processFunction(model);

            if (model.OutputContinuationToken is not null)
            {
                break;
            }
        }

        return new AnnotationsResponse
        {
            ContinuationToken = model.OutputContinuationToken?.ToString(),
            Annotations = model.Annotations,
            Count = model.TotalCount,
        };
    }

    public async Task<IReadOnlyList<Annotation>> GetViewAnnotationsAsync(
        string organization,
        string project,
        string view,
        CancellationToken cancellationToken = default)
    {
        // Read as the point reads read the items (System.Text.Json), so Values keep the text Cosmos DB answers and an
        // exported annotation compares equal when it is imported back. The LINQ queries of GetAnnotationsAsync read
        // them with the SDK's Newtonsoft serializer, which turns numbers into doubles and date strings into local
        // dates. Every partition of the project; only annotation items carry AnnotationType. A disabled, scheduled or
        // expired annotation is exported as well: only a deleted one is not in the view. An organization-wide query: the
        // store adds @organization and the organization's key prefix.
        var query = new QueryDefinition(
                $"SELECT * FROM c WHERE c.Organization = {OrganizationContainer.OrganizationParameter} "
                + "AND STARTSWITH(c.PartitionKey, @projectPrefix) AND c.ProjectName = @project "
                + "AND c.ViewName = @view AND IS_DEFINED(c.AnnotationType) AND NOT IS_DEFINED(c.Deletion)")
            .WithParameter("@projectPrefix", $"{project}.")
            .WithParameter("@project", project)
            .WithParameter("@view", view);

        var store = Store(organization);
        var annotations = new List<Annotation>();
        string? continuationToken = null;

        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (entities, nextToken) = await store.QueryPageAsync(query, continuationToken);
            annotations.AddRange(entities.Select(entity => entity.ToModel()));
            continuationToken = nextToken;
        }
        while (continuationToken is not null);

        return annotations;
    }

    public async Task<Annotation> SetAnnotationAsync(string organization, Annotation annotation, AuditActor actor)
    {
        return (await SetAnnotationAsync(organization, annotation, actor, AnnotationWriteCondition.None)).Annotation;
    }

    public Task<AnnotationWriteResult> SetAnnotationAsync(string organization, Annotation annotation, AuditActor actor, AnnotationWriteCondition condition)
    {
        AnnotationRules.Validate(annotation);
        var fullKey = annotation.GetFullKey(organization);

        // The version of the key that an earlier attempt of this write committed. A create runs in waves, and a later
        // wave (the relation arrays of a parent) can lose to a concurrent change after the key's own batch committed.
        string? committed = null;

        return RetryAsync(async () =>
        {
            var store = Store(organization);
            var node = await store.LoadAsync(fullKey, withConfiguration: false, withAudit: false);
            var exists = node.State == AnnotationItemState.Active;

            // The original condition, on every attempt, against the item this attempt replaces under its ETag: a write
            // in between fails the batch, and the next attempt fails the condition instead of overwriting the write.
            // The version this write committed itself passed the condition already, so it is not checked again; the
            // relation arrays its failed wave did not write are completed instead.
            var isOwnCreate = committed is not null && string.Equals(node.ETag, committed, StringComparison.Ordinal);

            if (!isOwnCreate)
            {
                condition.Check(fullKey.Annotation, exists, node.ETag);
            }

            if (isOwnCreate)
            {
                await CompleteParentRelationsAsync(store, fullKey);
            }

            if (exists)
            {
                await store.LoadDetailsAsync(node, withConfiguration: false, withAudit: true);
                return await UpdateCoreAsync(store, node, annotation, actor);
            }

            // the create replaces (or creates) the very item the condition was checked against
            var created = await CreateCoreAsync(store, fullKey, annotation, actor, node, marker => committed = marker);
            return new AnnotationWriteResult(created.Annotations[^1], created.TargetMarker);
        });
    }

    public Task<AnnotationWriteResult> PatchAnnotationAsync(FullKey fullKey, AnnotationPatch patch, AuditActor actor, AnnotationWriteCondition condition)
    {
        return RetryAsync(async () =>
        {
            var store = Store(fullKey.OrganizationName);
            var node = await store.LoadAsync(fullKey, withConfiguration: false, withAudit: false);

            // A patch never creates or re-creates a key; the conditions do not apply to a key it cannot patch
            // (RFC 9110 §13.2.1), so these come first.
            switch (node.State)
            {
                case AnnotationItemState.Missing:
                    throw new NotFoundException($"The annotation '{fullKey.Annotation}' does not exist.", ErrorCodes.AnnotationNotFound);
                case AnnotationItemState.Deleted:
                    throw new NotFoundException($"The annotation '{fullKey.Annotation}' is deleted.", ErrorCodes.AnnotationDeleted);
            }

            // the original condition, and the patch, against the state of this attempt: a change in between fails the
            // batch, and the next attempt applies the patch to the changed annotation
            condition.Check(fullKey.Annotation, exists: true, node.ETag);
            var patched = patch.Apply(node.Entity!.ToModel());

            await store.LoadDetailsAsync(node, withConfiguration: false, withAudit: true);
            return await UpdateCoreAsync(store, node, patched, actor);
        });
    }

    public async Task<IEnumerable<Annotation>> CreateAnnotationAsync(string organization, Annotation annotation, AuditActor actor)
    {
        AnnotationRules.Validate(annotation);
        var fullKey = annotation.GetFullKey(organization);
        return (await RetryAsync(() => CreateCoreAsync(Store(organization), fullKey, annotation, actor))).Annotations;
    }

    public async Task UpdateAnnotationAsync(string organization, Annotation annotation, AuditActor actor)
    {
        AnnotationRules.Validate(annotation);
        var fullKey = annotation.GetFullKey(organization);
        await RetryAsync(async () =>
        {
            var store = Store(organization);
            return await UpdateCoreAsync(store, await store.LoadAsync(fullKey, withConfiguration: false), annotation, actor);
        });
    }

    public async Task<IEnumerable<Annotation>> CreateAnnotationsAsync(string organization, IEnumerable<Annotation> annotations, AuditActor actor)
    {
        var annotationsInOrder = annotations
            .OrderBy(a => a.AnnotationType)
            .ToList();

        AnnotationRules.ValidateAll(annotationsInOrder);

        var createdAnnotations = new List<Annotation>();
        var handled = new HashSet<string>(StringComparer.Ordinal);

        foreach (var annotation in annotationsInOrder)
        {
            var fullKey = annotation.GetFullKey(organization);

            if (!handled.Add(fullKey.ToString()) || await ExistAnnotationAsync(fullKey))
            {
                continue;
            }

            IReadOnlyList<Annotation> created;

            try
            {
                created = (await RetryAsync(() => CreateCoreAsync(Store(organization), fullKey, annotation, actor))).Annotations;
            }
            catch (ConflictException)
            {
                // created concurrently: a bulk create skips existing keys; retries exhausted by contention fail the request
                if (!await ExistAnnotationAsync(fullKey))
                {
                    throw;
                }

                continue;
            }

            foreach (var createdAnnotation in created)
            {
                handled.Add(createdAnnotation.GetFullKey(organization).ToString());
                createdAnnotations.Add(createdAnnotation);
            }
        }

        return createdAnnotations;
    }

    public async Task<IEnumerable<Annotation>> CreateAnnotationsFromStringAsync(string organization, string project, string view, IEnumerable<string> annotations, AuditActor actor)
    {
        var annotationsToProcess = new List<Annotation>();

        foreach (var input in annotations)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                continue;
            }

            var segments = input.Split(Constants.KeySeparators, StringSplitOptions.RemoveEmptyEntries);
            AnnotationKey? annotationKey = null;

            if (segments.Length > 0
                && segments[0].Length == 3
                && AnnotationTypeCodes.ValidCodes.ContainsKey(segments[0]))
            {
                if (AnnotationKey.TryParse(input, out var parsedKey))
                {
                    annotationKey = parsedKey;
                }
            }

            annotationKey ??= segments.Length switch
            {
                1 => AnnotationKey.CreateSubject(segments[0]),
                2 => AnnotationKey.CreateUsage(segments[0], segments[1]),
                3 => AnnotationKey.CreateExecution(segments[0], segments[1], segments[2]),
                4 => AnnotationKey.CreateUnitOfExecution(segments[0], segments[1], segments[2], segments[3]),
                _ => null,
            };

            if (annotationKey is null)
            {
                continue;
            }

            annotationsToProcess.Add(AnnotationFactory.CreateDefault(annotationKey, project, view));
        }

        return await CreateAnnotationsAsync(organization, annotationsToProcess, actor);
    }

    private static async Task<T> RetryAsync<T>(Func<Task<T>> operation)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await operation();
            }
            catch (AnnotationConcurrencyException exception)
            {
                if (attempt >= MaxAttempts)
                {
                    throw new ConflictException($"The annotations changed concurrently; try again. {exception.Message}");
                }
            }
        }
    }

    private static AnnotationEntity ToStoredEntity(Annotation model, string organization)
    {
        return model.ToEntity(organization) with { PartitionKey = PartitionKeys.GetKey(model) };
    }

    // organization: of the store the snapshot is written to, in the partition of the configuration
    private static ConfigurationHistoryEntity ToHistorySnapshot(ConfigurationEntity configuration, string organization)
    {
        return new ConfigurationHistoryEntity
        {
            PartitionKey = configuration.PartitionKey,
            Organization = organization,
            Id = AnnotationItemIds.ConfigurationVersion(configuration.ViewName, configuration.AnnotationKey, configuration.Version),
            AnnotationKey = configuration.AnnotationKey,
            Version = configuration.Version,
            Name = configuration.Name,
            ProjectName = configuration.ProjectName,
            ViewName = configuration.ViewName,
            Content = configuration.Content,
            Modified = configuration.Modified,
            RestoredFrom = configuration.RestoredFrom,
        };
    }

    // The size of a configuration version in a batch; its content dominates, the rest is a small allowance.
    private static long EstimateBytes(ConfigurationHistoryEntity snapshot)
    {
        return Encoding.UTF8.GetByteCount(snapshot.Content.ToString(Formatting.None)) + 1024;
    }

    private static AuditStamp Stamp(AuditActor actor, DateTimeOffset now)
    {
        return new AuditStamp { At = now, By = actor };
    }

    private static bool IsSameKey(AnnotationKey left, AnnotationKey right)
    {
        return string.Equals(left.ToString(), right.ToString(), StringComparison.Ordinal);
    }

    private AnnotationItemStore Store(string organization)
    {
        return new AnnotationItemStore(_repositoryProvider.GetOrganizationContainer(organization), _serializer);
    }

    private async Task<Dictionary<string, AnnotationNode>> LoadNodesAsync(AnnotationItemStore store, IEnumerable<FullKey> keys)
    {
        var nodes = await Task.WhenAll(keys.Select(key => store.LoadAsync(key)));
        return nodes.ToDictionary(node => node.KeyText, StringComparer.Ordinal);
    }

    // Creates the annotation and its ancestors that are not active. A missing key is created; a deleted one is
    // re-created: its item is replaced, its configuration goes to the versions, and its audit continues. loadedTarget:
    // the item of the key as the caller read it, so the write creates or replaces exactly that version (a change in
    // between fails the batch). targetCommitted: told the marker of the key's item as soon as its batch commits, also
    // when a later wave fails. Returns the written annotations, the key last, and the marker of the key's item.
    private async Task<CreateResult> CreateCoreAsync(
        AnnotationItemStore store,
        FullKey fullKey,
        Annotation input,
        AuditActor actor,
        AnnotationNode? loadedTarget = null,
        Action<string?>? targetCommitted = null)
    {
        var key = fullKey.Annotation;
        var target = AnnotationFactory.Normalize(input, key);
        var now = _timeProvider.GetUtcNow();
        var stamp = Stamp(actor, now);
        var keys = key.GetAllAncestorKeys().Append(key).ToList();

        // the annotation items decide what is written; an active ancestor needs nothing more than its item
        var loaded = await Task.WhenAll(keys.Select(k => loadedTarget is not null && IsSameKey(k, key)
            ? Task.FromResult(loadedTarget)
            : store.LoadAsync(FullKey.Create(k, fullKey), withConfiguration: false, withAudit: false)));
        var nodes = loaded.ToDictionary(node => node.KeyText, StringComparer.Ordinal);

        if (nodes[key.ToString()].State == AnnotationItemState.Active)
        {
            throw new ConflictException($"The annotation '{key}' already exists.");
        }

        // a missing key may still have an audit (it continues); a deleted one also has a configuration to retire
        await Task.WhenAll(loaded
            .Where(node => node.State != AnnotationItemState.Active)
            .Select(node => store.LoadDetailsAsync(node, withConfiguration: node.State == AnnotationItemState.Deleted, withAudit: true)));

        var writes = new List<PendingWrite>();

        foreach (var nodeKey in keys)
        {
            var node = nodes[nodeKey.ToString()];

            if (node.State == AnnotationItemState.Active)
            {
                continue;
            }

            var isTarget = IsSameKey(nodeKey, key);
            var model = isTarget
                ? target
                : AnnotationFactory.CreateDefault(nodeKey, target.ProjectName, target.ViewName, target);
            var entry = AnnotationAuditStore.NewEntry(
                node.State == AnnotationItemState.Deleted ? AnnotationAuditAction.Recreated : AnnotationAuditAction.Created,
                actor,
                now) with
            {
                Cause = isTarget ? null : new AnnotationAuditCause { Kind = AnnotationAuditCauseKind.Ancestor, Key = key },
                DeletionId = node.Entity?.Deletion?.DeletionId,
            };

            writes.Add(new PendingWrite(node, ToStoredEntity(model, store.Repository.Organization) with { Created = stamp, Modified = stamp }, entry, PendingKind.Create));
        }

        var relations = new Dictionary<string, AnnotationNode>(StringComparer.Ordinal);
        var updates = new Dictionary<string, AnnotationEntity>(StringComparer.Ordinal);
        AddToParents(writes, text => nodes.GetValueOrDefault(text), relations, updates);

        // the children deleted with a re-created annotation stay deleted and become roots of Deleted
        foreach (var write in writes.Where(w => w.Node.State == AnnotationItemState.Deleted))
        {
            await CollectDeletedChildrenAsync(store, write.Node, writes, nodes, relations, updates, now);
        }

        using var plan = new BatchPlan(store.Repository, changes: ChangeContext.For(_changeRecorder, fullKey, actor));
        string? targetMarker = null;

        foreach (var write in writes)
        {
            var node = write.Node;
            var operations = new List<BatchOperation>();
            var stream = plan.Keep(_serializer.WriteAnnotation(write.Entity));
            var payloadBytes = stream.Length;
            string? configurationChange = null;
            Action<string?> keepMarker = IsSameKey(node.Key.Annotation, key)
                ? etag =>
                {
                    targetMarker = etag;
                    targetCommitted?.Invoke(etag);
                }
                : _ => { };

            if (node.State == AnnotationItemState.Missing)
            {
                operations.Add(BatchOperation.KeepingETag(batch => batch.CreateItemStream(stream), keepMarker));
            }
            else
            {
                operations.Add(BatchOperation.KeepingETag(
                    batch => batch.ReplaceItemStream(node.AnnotationId, stream, new TransactionalBatchItemRequestOptions { IfMatchEtag = node.ETag }),
                    keepMarker));

                // a re-created annotation starts without configuration; the old content stays in the versions
                if (node.Configuration is { } configuration)
                {
                    if (configuration.Content.HasValues)
                    {
                        var snapshot = ToHistorySnapshot(configuration, store.Repository.Organization);
                        operations.Add(new BatchOperation(batch => batch.UpsertItem(snapshot)));
                        payloadBytes += EstimateBytes(snapshot);
                    }

                    operations.Add(new BatchOperation(batch => batch.DeleteItem(node.ConfigurationId)));
                    configurationChange = ChangeOperations.Deleted;
                }
            }

            var audit = plan.Keep(_audit.Prepare(node, [write.Entry], timeToLiveSeconds: null, out _));
            operations.Add(new BatchOperation(AnnotationAuditStore.Write(node, audit)));
            plan.Add(node.Key.Annotation.GetDepth(), node.PartitionKey, payloadBytes + audit.Length, operations, () => ChangesOf(node, write.Entry, configurationChange));
        }

        AddRelationUpdates(plan, relations, updates);

        try
        {
            await plan.ExecuteAsync();
        }
        catch (AnnotationConcurrencyException) when (targetMarker is not null)
        {
            // The keys committed and a later wave lost to a concurrent change, the relation arrays of a parent: the
            // create is done, so the arrays are completed under fresh ETags instead of retrying the whole create, which
            // would find the key existing and report it so (a bulk create skips it, an import calls it unchanged).
            await CompleteParentRelationsWithRetriesAsync(store, fullKey);
        }

        return new CreateResult(writes.Select(write => write.Entity.ToModel()).ToList(), targetMarker);
    }

    // CompleteParentRelationsAsync until it does not lose to a concurrent change; the last loss is rethrown.
    private async Task CompleteParentRelationsWithRetriesAsync(AnnotationItemStore store, FullKey fullKey)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await CompleteParentRelationsAsync(store, fullKey);
                return;
            }
            catch (AnnotationConcurrencyException) when (attempt < MaxAttempts)
            {
                // a parent changed again: read it again
            }
        }
    }

    // The active parents of the key and its ancestors list them in their relation arrays: what a create writes in its
    // last wave, which can lose to a concurrent change of a parent after the keys themselves committed. Each parent is
    // replaced under its ETag, so a change in between is retried.
    private async Task CompleteParentRelationsAsync(AnnotationItemStore store, FullKey fullKey)
    {
        var nodes = new Dictionary<string, AnnotationNode>(StringComparer.Ordinal);
        var updates = new Dictionary<string, AnnotationEntity>(StringComparer.Ordinal);

        foreach (var child in fullKey.Annotation.GetAllAncestorKeys().Append(fullKey.Annotation))
        {
            foreach (var (parent, array, value) in AnnotationRelations.GetParentRelations(child))
            {
                var parentText = parent.ToString();

                if (!nodes.TryGetValue(parentText, out var parentNode))
                {
                    parentNode = await store.LoadAsync(FullKey.Create(parent, fullKey), withConfiguration: false, withAudit: false);
                    nodes[parentText] = parentNode;
                }

                if (parentNode.State != AnnotationItemState.Active)
                {
                    continue;
                }

                var current = updates.GetValueOrDefault(parentText) ?? parentNode.Entity!;
                var updated = AnnotationRelations.Add(current, array, value);

                if (!ReferenceEquals(updated, current))
                {
                    updates[parentText] = updated;
                }
            }
        }

        if (updates.Count == 0)
        {
            return;
        }

        using var plan = new BatchPlan(store.Repository);
        AddRelationUpdates(plan, nodes, updates);
        await plan.ExecuteAsync();
    }

    // The node holds the annotation and its audit, read with their ETags. Returns the stored annotation with the marker
    // of its item: the read one for a write that changes nothing, else the one the replacement committed.
    private async Task<AnnotationWriteResult> UpdateCoreAsync(AnnotationItemStore store, AnnotationNode node, Annotation input, AuditActor actor)
    {
        var fullKey = node.Key;

        if (node.State != AnnotationItemState.Active)
        {
            throw new NotFoundException($"The annotation '{fullKey.Annotation}' does not exist.");
        }

        var before = node.Entity!.ToModel();
        var after = AnnotationFactory.Normalize(input, fullKey.Annotation);
        var changes = AnnotationAuditDiff.Compute(before, after, _audit.MaxValueLength);

        if (changes.IsEmpty)
        {
            return new AnnotationWriteResult(before, node.ETag);
        }

        var now = _timeProvider.GetUtcNow();
        var stored = node.Entity!;
        var entity = AnnotationRelations.CopyFrom(ToStoredEntity(after, store.Repository.Organization), stored) with
        {
            Created = stored.Created,
            Modified = Stamp(actor, now),
        };
        var entry = AnnotationAuditStore.NewEntry(AnnotationAuditAction.Updated, actor, now) with
        {
            Fields = changes.Fields.Count > 0 ? changes.Fields : null,
            Labels = changes.Labels,
            Values = changes.Values.Count > 0 ? changes.Values : null,
        };

        using var plan = new BatchPlan(store.Repository, changes: ChangeContext.For(_changeRecorder, fullKey, actor));
        var stream = plan.Keep(_serializer.WriteAnnotation(entity));
        var audit = plan.Keep(_audit.Prepare(node, [entry], timeToLiveSeconds: null, out _));
        string? marker = null;
        plan.Add(
            0,
            node.PartitionKey,
            stream.Length + audit.Length,
            [
                BatchOperation.KeepingETag(
                    batch => batch.ReplaceItemStream(node.AnnotationId, stream, new TransactionalBatchItemRequestOptions { IfMatchEtag = node.ETag }),
                    etag => marker = etag),
                new BatchOperation(AnnotationAuditStore.Write(node, audit)),
            ],
            () => ChangesOf(node, entry));
        await plan.ExecuteAsync();

        return new AnnotationWriteResult(entity.ToModel(), marker);
    }

    // Every written annotation joins the arrays of its parents. A parent written in the same operation gets the name
    // in memory; an active parent outside of it is updated with its ETag.
    private static void AddToParents(
        List<PendingWrite> writes,
        Func<string, AnnotationNode?> findNode,
        Dictionary<string, AnnotationNode> relations,
        Dictionary<string, AnnotationEntity> updates)
    {
        var written = writes.ToDictionary(write => write.Node.KeyText, StringComparer.Ordinal);

        foreach (var write in writes.ToList())
        {
            foreach (var (parent, array, value) in AnnotationRelations.GetParentRelations(write.Node.Key.Annotation))
            {
                var parentText = parent.ToString();

                if (written.TryGetValue(parentText, out var parentWrite))
                {
                    var index = writes.IndexOf(parentWrite);
                    parentWrite = parentWrite with { Entity = AnnotationRelations.Add(parentWrite.Entity, array, value) };
                    writes[index] = parentWrite;
                    written[parentText] = parentWrite;
                    continue;
                }

                var parentNode = findNode(parentText);

                if (parentNode?.State != AnnotationItemState.Active)
                {
                    continue;
                }

                var current = updates.GetValueOrDefault(parentText) ?? parentNode.Entity!;
                var updated = AnnotationRelations.Add(current, array, value);

                if (!ReferenceEquals(updated, current))
                {
                    relations[parentText] = parentNode;
                    updates[parentText] = updated;
                }
            }
        }
    }

    // Replaces the active annotations whose arrays (or root flag) changed, each guarded by its ETag.
    private void AddRelationUpdates(BatchPlan plan, Dictionary<string, AnnotationNode> nodes, Dictionary<string, AnnotationEntity> updates)
    {
        foreach (var (keyText, entity) in updates)
        {
            var node = nodes[keyText];
            var stream = plan.Keep(_serializer.WriteAnnotation(entity));
            plan.Add(
                RelationsWave,
                node.PartitionKey,
                stream.Length,
                batch => batch.ReplaceItemStream(node.AnnotationId, stream, new TransactionalBatchItemRequestOptions { IfMatchEtag = node.ETag }));
        }
    }

    // The children deleted together with a deleted annotation that becomes active alone (re-created, or restored
    // without descendants). They stay deleted: they leave its arrays, and they become roots of Deleted when no other
    // parent of theirs stays deleted. Returns them.
    private async Task<IReadOnlyList<AnnotationNode>> CollectDeletedChildrenAsync(
        AnnotationItemStore store,
        AnnotationNode node,
        List<PendingWrite> writes,
        Dictionary<string, AnnotationNode> known,
        Dictionary<string, AnnotationNode> relations,
        Dictionary<string, AnnotationEntity> updates,
        DateTimeOffset now)
    {
        var deletionId = node.Entity?.Deletion?.DeletionId;

        if (deletionId is null)
        {
            return [];
        }

        var key = node.Key.Annotation;
        var descendants = await store.LoadDescendantsAsync(node.Key);
        var written = writes.Select(write => write.Node.KeyText).ToHashSet(StringComparer.Ordinal);
        var children = descendants.Values
            .Where(child => child.State == AnnotationItemState.Deleted
                            && child.Entity!.Deletion!.DeletionId == deletionId
                            && !written.Contains(child.KeyText)
                            && child.Key.Annotation.GetDirectAncestorKeys().Any(parent => IsSameKey(parent, key)))
            .ToList();

        foreach (var child in children)
        {
            var deletion = child.Entity!.Deletion!;

            if (deletion.IsRoot)
            {
                continue;
            }

            var otherParents = child.Key.Annotation.GetDirectAncestorKeys().Where(parent => !IsSameKey(parent, key));
            var isRoot = true;

            foreach (var parent in otherParents)
            {
                var parentText = parent.ToString();

                if (written.Contains(parentText))
                {
                    continue;
                }

                var parentNode = known.GetValueOrDefault(parentText)
                                 ?? descendants.GetValueOrDefault(parentText)
                                 ?? await store.LoadAsync(FullKey.Create(parent, node.Key), withConfiguration: false, withAudit: false);

                if (parentNode.State != AnnotationItemState.Active)
                {
                    isRoot = false;
                    break;
                }
            }

            if (isRoot)
            {
                relations[child.KeyText] = child;
                updates[child.KeyText] = child.Entity with
                {
                    Deletion = deletion with { IsRoot = true },
                    TimeToLiveInSeconds = DeletionRetention.GetRemainingSeconds(deletion.DeletedAt, _options.DeletedRetentionDays, now),
                };
            }
        }

        return children;
    }

    private async Task GetAnnotationsAsync<TAnnotation, TEntity>(RequestProcessModel model, AnnotationType annotationType, PartitionKey? partitionKey = null)
        where TAnnotation : Annotation
        where TEntity : AnnotationEntity
    {
        var annotationTypeName = Enum.GetName(annotationType) ?? "Unknown";

        if (!model.TypesMap.Contains(annotationType)
            || model.InputContinuationToken is not null && model.InputContinuationToken.Type != annotationTypeName)
        {
            return;
        }

        // the token belongs to this type only, so the types after it start at their first page; the first-page
        // sentinel is not a Cosmos DB token
        var cosmosToken = model.InputContinuationToken is { IsFirstPage: false } input ? input.CosmosToken : null;
        model.InputContinuationToken = null;

        if (model.TotalCount >= PageSize)
        {
            model.OutputContinuationToken = ContinuationToken.CreateFirstPage(annotationTypeName);
            return;
        }

        // the conditions are over the models (a name query can be a regular expression, which Cosmos can't run), so
        // they filter the mapped page like the validity window
        var conditions = model.Request.CompileConditions<TAnnotation>();

        // descendants of a key: the scope gives the partition and the key prefix of this type; the prefix can cover
        // more (the units of execution of every unit of a responsibility), so the page is filtered by the graph
        var descendantsOf = model.Request.DescendantsOf;
        var organization = model.Request.Organization;
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        string? keyPrefix = null;
        string? partitionPrefix = null;

        if (descendantsOf is not null)
        {
            var typeCode = AnnotationTypeCodes.ValidCodes.First(pair => pair.Value == annotationType).Key;
            var root = FullKey.Create(descendantsOf, model.Request.Organization, model.Request.Project, model.Request.View);
            var scope = DescendantScope.Get(root)
                .Select(candidate => (Scope: candidate, Prefix: candidate.KeyPrefixes.FirstOrDefault(prefix => prefix.StartsWith($"{typeCode}.", StringComparison.Ordinal))))
                .FirstOrDefault(candidate => candidate.Prefix is not null);

            if (scope.Prefix is null)
            {
                return;
            }

            keyPrefix = scope.Prefix;
            partitionKey = scope.Scope.PartitionKey is null ? null : repository.Key(scope.Scope.PartitionKey);
            partitionPrefix = scope.Scope.PartitionKey is null ? scope.Scope.PartitionPrefix : null;
        }

        // one partition, or without one an organization-wide query: routed by the organization's key prefix and
        // isolated by the predicate on Organization
        var queryable = repository.Container.GetItemLinqQueryable<TEntity>(
            continuationToken: cosmosToken,
            requestOptions: new QueryRequestOptions
            {
                PartitionKey = partitionKey ?? repository.Prefix,
                MaxItemCount = PageSize,
            });

        var matches = queryable
            .Where(r => r.Organization == organization)
            .Where(r => r.AnnotationType == annotationType)
            .Where(r => r.ProjectName == model.Request.Project)
            .Where(r => r.ViewName == model.Request.View);

        // an absent Deletion is undefined in Cosmos, never null: the filters use IS_DEFINED
        matches = model.Request.Deleted switch
        {
            AnnotationDeletedFilter.Exclude => matches.Where(r => !r.Deletion.IsDefined()),
            AnnotationDeletedFilter.Only => matches.Where(r => r.Deletion.IsDefined()),
            _ => matches,
        };

        // an undefined IsDisabled fails every comparison in Cosmos, so "!= true" alone would drop it; the validity
        // window is checked on the page below: the dates keep the offset they were written with, so Cosmos can't
        // compare them as strings
        if (!model.Request.IncludeInactive)
        {
            matches = matches.Where(r => !r.IsDisabled.IsDefined() || r.IsDisabled == null || r.IsDisabled == false);
        }

        if (model.Request.DeletionRootsOnly)
        {
            matches = matches.Where(r => r.Deletion!.IsRoot);
        }

        if (!string.IsNullOrEmpty(model.Request.DeletionId))
        {
            var deletionId = model.Request.DeletionId;
            matches = matches.Where(r => r.Deletion!.DeletionId == deletionId);
        }

        if (keyPrefix is not null)
        {
            matches = matches.Where(r => r.AnnotationKey.StartsWith(keyPrefix));
        }

        if (partitionPrefix is not null)
        {
            matches = matches.Where(r => r.PartitionKey.StartsWith(partitionPrefix));
        }

        var feed = matches.ToFeedIterator();

        if (!feed.HasMoreResults)
        {
            return;
        }

        FeedResponse<TEntity> results;

        try
        {
            results = await feed.ReadNextAsync();
        }
        catch (CosmosException exception) when (cosmosToken is not null && exception.StatusCode == HttpStatusCode.BadRequest)
        {
            // the token decoded, but its Cosmos DB part is not one of this query: the client sent a bad token, the
            // store did not fail. The Cosmos DB message quotes the token and carries diagnostics, so none of it goes
            // into the answer.
            throw new InvalidInputException(InvalidContinuationTokenMessage, ErrorCodes.InvalidQuery);
        }

        var mapped = results
            .Where(entity => descendantsOf is null || (AnnotationKey.TryParse(entity.AnnotationKey, out var key) && key.IsDescendantOf(descendantsOf)))
            .Where(entity => model.Request.IncludeInactive
                             || AnnotationStatusExtensions.GetStatus(entity.IsDisabled, entity.ValidFrom, entity.ExpiresAt, model.Now) == AnnotationStatus.Active)
            .Select(entity => entity.ToModel<TEntity, TAnnotation>())
            .Where(conditions)
            .ToList();
        model.Annotations = model.Annotations.Concat(mapped);
        model.TotalCount += mapped.Count;

        if (feed.HasMoreResults)
        {
            model.OutputContinuationToken = new ContinuationToken(annotationTypeName, results.ContinuationToken);
        }
    }

    // An annotation the operation writes, with its new entity and audit entry.
    private sealed record PendingWrite(AnnotationNode Node, AnnotationEntity Entity, AnnotationAuditEntry Entry, PendingKind Kind);

    // The annotations a create wrote, the key last, and the marker of the key's item after the write.
    private sealed record CreateResult(IReadOnlyList<Annotation> Annotations, string? TargetMarker);
}
