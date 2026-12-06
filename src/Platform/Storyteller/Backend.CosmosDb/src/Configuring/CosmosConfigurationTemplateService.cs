using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Entities;
using _42.Platform.Storyteller.Entities.Configurations;
using _42.Platform.Storyteller.Json;
using _42.Platform.Storyteller.Transferring;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Cosmos.Linq;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PartitionKey = Microsoft.Azure.Cosmos.PartitionKey;

namespace _42.Platform.Storyteller.Configuring;

public class CosmosConfigurationTemplateService : IConfigurationTemplateService
{
    private const int MaxRetries = 3;

    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly JsonSerializerSettings _serializerOptions;
    private readonly JsonContentDiffer _differ;
    private readonly TimeProvider _timeProvider;
    private readonly ChangeRecorder? _changeRecorder;

    // A template write records no change of its own (no template events yet); the invalidation it causes records the
    // configurations it touches, with the template as their origin, unless change events are off.
    public CosmosConfigurationTemplateService(
        IContainerRepositoryProvider repositoryProvider,
        IJsonSerializationSettingsProvider jsonSettingsProvider,
        IOptions<JsonSerializerSettings> serializerOptions,
        TimeProvider? timeProvider = null,
        ChangeRecorder? changeRecorder = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _changeRecorder = changeRecorder;
        _repositoryProvider = repositoryProvider;
        _serializerOptions = serializerOptions.Value;
        _differ = new JsonContentDiffer(jsonSettingsProvider);
    }

    public async Task<IReadOnlyList<ConfigurationTemplateSummary>> ListTemplatesAsync(string organization, string project, string view)
    {
        // Current templates only: "{view}.gen." excludes the state ("gns") and history ("gnv") items.
        var prefix = $"{view}.{EntityIdPrefixTypes.GenerateTemplate}.";
        var query = new QueryDefinition("SELECT c.id, c.Version, c.Modified FROM c WHERE STARTSWITH(c.id, @prefix)")
            .WithParameter("@prefix", prefix);

        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        using var iterator = repository.Container.GetItemQueryIterator<DocumentListingRow>(
            query,
            requestOptions: new QueryRequestOptions { PartitionKey = PartitionKeys.GetCosmosTemplate(organization, project) });

        var summaries = new List<ConfigurationTemplateSummary>();

        while (iterator.HasMoreResults)
        {
            summaries.AddRange((await iterator.ReadNextAsync()).Select(row => new ConfigurationTemplateSummary
            {
                AnnotationType = row.Id[prefix.Length..],
                Version = row.Version,
                Modified = row.Modified,
            }));
        }

        return summaries.OrderBy(summary => summary.AnnotationType, StringComparer.Ordinal).ToList();
    }

    public async Task<ConfigurationTemplate?> GetTemplateAsync(string organization, string project, string view, string annotationType)
    {
        annotationType = NormalizeAnnotationType(annotationType);
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var entity = await repository.Container.TryReadItemAsync(
            GetTemplateId(view, annotationType),
            PartitionKeys.GetCosmosTemplate(organization, project),
            stream => stream.DeserializeNewtonsoft<GenerateTemplateEntity>(_serializerOptions));

        return entity?.ToConfigurationTemplate();
    }

    public async Task<ConfigurationTemplate> CreateOrUpdateTemplateAsync(
        string organization,
        string project,
        string view,
        string annotationType,
        JObject value,
        AuditActor actor)
    {
        var template = await WriteTemplateAsync(organization, project, view, NormalizeAnnotationType(annotationType), value, actor, merge: true);
        return template.ToConfigurationTemplate();
    }

    public async Task<ConfigurationTemplate> PatchTemplateAsync(
        string organization,
        string project,
        string view,
        string annotationType,
        JArray patchOperations,
        AuditActor actor)
    {
        annotationType = NormalizeAnnotationType(annotationType);
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var partitionKey = PartitionKeys.GetCosmosTemplate(organization, project);
        var id = GetTemplateId(view, annotationType);

        for (var attempt = 0; attempt <= MaxRetries; attempt++)
        {
            var (existing, etag) = await ReadTemplateAsync(repository, partitionKey, id);
            var (state, stateEtag) = await ReadStateAsync(repository, partitionKey, view, annotationType);

            if (existing is null)
            {
                await CompletePendingInvalidationAsync(repository, partitionKey, project, view, annotationType, state, stateEtag);
                throw new TemplateNotFoundException(project, view, annotationType);
            }

            var newContent = await existing.Content.ApplyPatch(patchOperations);

            if (JToken.DeepEquals(existing.Content, newContent))
            {
                await CompletePendingInvalidationAsync(repository, partitionKey, project, view, annotationType, state, stateEtag);
                return existing.ToConfigurationTemplate();
            }

            var updated = await TryWriteNextVersionAsync(repository, partitionKey, project, existing, etag!, state, stateEtag, newContent, AuditStamp.Of(actor, _timeProvider.GetUtcNow()));
            if (updated is null)
            {
                continue;
            }

            return updated.ToConfigurationTemplate();
        }

        throw new TemplateConcurrencyException(project, view, annotationType, MaxRetries);
    }

    public async Task<bool> DeleteTemplateAsync(string organization, string project, string view, string annotationType, AuditActor? actor = null)
    {
        annotationType = NormalizeAnnotationType(annotationType);
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var partitionKey = PartitionKeys.GetCosmosTemplate(organization, project);
        var id = GetTemplateId(view, annotationType);

        for (var attempt = 0; attempt <= MaxRetries; attempt++)
        {
            var (existing, etag) = await ReadTemplateAsync(repository, partitionKey, id);
            var (state, stateEtag) = await ReadStateAsync(repository, partitionKey, view, annotationType);

            if (existing is null)
            {
                // already deleted, but finish an invalidation of an earlier committed deletion
                await CompletePendingInvalidationAsync(repository, partitionKey, project, view, annotationType, state, stateEtag);
                return false;
            }

            // save history of the deleted version together with the deletion atomically
            var batch = repository.Container.CreateTransactionalBatch(partitionKey);
            batch.CreateItem(existing.ToHistory());
            batch.DeleteItem(id, new TransactionalBatchItemRequestOptions { IfMatchEtag = etag });
            AddStateWrite(batch, existing, state, stateEtag, existing.Version);
            var newStateEtag = await TryExecuteWriteAsync(batch, id);
            if (newStateEtag is null)
            {
                continue;
            }

            await InvalidateAsync(repository, partitionKey, project, view, annotationType, newStateEtag, ChangeActor.From(actor));
            return true;
        }

        throw new TemplateConcurrencyException(project, view, annotationType, MaxRetries);
    }

    public async Task<IReadOnlyCollection<ConfigurationVersion>> GetTemplateVersionsAsync(string organization, string project, string view, string annotationType)
    {
        annotationType = NormalizeAnnotationType(annotationType);
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var partitionKey = PartitionKeys.GetCosmosTemplate(organization, project);

        // TODO: [P3] optimize the query to ignore Content
        var feed = repository.Container.GetItemLinqQueryable<GenerateTemplateHistoryEntity>(
                requestOptions: new QueryRequestOptions { PartitionKey = partitionKey })
            .Where(history => history.Id.StartsWith(GetTemplateVersionIdPrefix(view, annotationType)))
            .OrderBy(history => history.Version)
            .ToFeedIterator();

        var versions = new List<ConfigurationVersion>();
        while (feed.HasMoreResults)
        {
            var results = await feed.ReadNextAsync();
            versions.AddRange(results.Select(entity => entity.ToConfigurationVersion()));
        }

        var template = await repository.Container.TryReadItemAsync(
            GetTemplateId(view, annotationType),
            partitionKey,
            stream => stream.DeserializeNewtonsoft<GenerateTemplateEntity>(_serializerOptions));

        if (template is not null)
        {
            versions.Add(template.ToConfigurationVersion());
        }

        return versions;
    }

    public async Task<ConfigurationTemplate?> GetTemplateVersionContentAsync(string organization, string project, string view, string annotationType, uint version)
    {
        annotationType = NormalizeAnnotationType(annotationType);
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var partitionKey = PartitionKeys.GetCosmosTemplate(organization, project);
        var versionEntity = await repository.Container.TryReadItemAsync(
            $"{GetTemplateVersionIdPrefix(view, annotationType)}{version}",
            partitionKey,
            stream => stream.DeserializeNewtonsoft<GenerateTemplateHistoryEntity>(_serializerOptions));

        if (versionEntity is not null)
        {
            return versionEntity.ToConfigurationTemplate();
        }

        var template = await repository.Container.TryReadItemAsync(
            GetTemplateId(view, annotationType),
            partitionKey,
            stream => stream.DeserializeNewtonsoft<GenerateTemplateEntity>(_serializerOptions));

        if (template is null
            || template.Version != version)
        {
            return null;
        }

        return template.ToConfigurationTemplate();
    }

    public Task<DiffResult> GetTemplateVersionChangesAsync(string organization, string project, string view, string annotationType, uint version)
    {
        return GetTemplateVersionChangesAsync(organization, project, view, annotationType, version == 0 ? 0 : version - 1, version);
    }

    public Task<DiffResult> GetTemplateVersionChangesAsync(string organization, string project, string view, string annotationType, uint fromVersion, uint toVersion)
    {
        return _differ.GetChangesAsync(
            async () => fromVersion == 0 ? new JObject() : (await GetTemplateVersionContentAsync(organization, project, view, annotationType, fromVersion))?.Content,
            async () => toVersion == 0 ? new JObject() : (await GetTemplateVersionContentAsync(organization, project, view, annotationType, toVersion))?.Content,
            $"Unknown version {fromVersion} of the template for {annotationType} in view {view}.",
            $"Unknown version {toVersion} of the template for {annotationType} in view {view}.");
    }

    // Stores the content of a version as a new version, whole and as stored: no merge, and a stored "$remove" or
    // "$patch" stays a property. A deleted template is created again. Every attempt reads the template and its state
    // with their ETags and writes guarded by them, as a write does.
    public async Task<VersionRestoreResult> RestoreTemplateVersionAsync(string organization, string project, string view, string annotationType, uint version, AuditActor actor)
    {
        annotationType = NormalizeAnnotationType(annotationType);
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var partitionKey = PartitionKeys.GetCosmosTemplate(organization, project);
        var id = GetTemplateId(view, annotationType);

        // history items are written once, so the requested one is read once; the template is read again by every attempt
        GenerateTemplateHistoryEntity? history = null;
        var isHistoryRead = false;

        for (var attempt = 0; attempt <= MaxRetries; attempt++)
        {
            var (existing, etag) = await ReadTemplateAsync(repository, partitionKey, id);
            var (state, stateEtag) = await ReadStateAsync(repository, partitionKey, view, annotationType);

            if (existing is not null && existing.Version == version)
            {
                // no change, but finish an invalidation of an earlier committed change
                await CompletePendingInvalidationAsync(repository, partitionKey, project, view, annotationType, state, stateEtag);
                return VersionRestoreResult.Unchanged(version, existing.Version, existing.Modified);
            }

            if (!isHistoryRead)
            {
                history = await repository.Container.TryReadItemAsync(
                    $"{GetTemplateVersionIdPrefix(view, annotationType)}{version}",
                    partitionKey,
                    stream => stream.DeserializeNewtonsoft<GenerateTemplateHistoryEntity>(_serializerOptions));
                isHistoryRead = true;
            }

            if (history is null)
            {
                throw new NotFoundException(
                    $"The template for {annotationType} in view {view} has no version {version}: it was never written, or it has expired.",
                    ErrorCodes.VersionNotFound);
            }

            // an equal document writes nothing, as every write
            if (existing is not null && JToken.DeepEquals(existing.Content, history.Content))
            {
                await CompletePendingInvalidationAsync(repository, partitionKey, project, view, annotationType, state, stateEtag);
                return VersionRestoreResult.Unchanged(version, existing.Version, existing.Modified);
            }

            var content = (JObject)history.Content.DeepClone();
            var modified = AuditStamp.Of(actor, _timeProvider.GetUtcNow());
            var written = existing is null
                ? await TryCreateVersionAsync(repository, project, view, annotationType, state, stateEtag, content, modified, restoredFrom: version)
                : await TryWriteNextVersionAsync(repository, partitionKey, project, existing, etag!, state, stateEtag, content, modified, restoredFrom: version);

            if (written is null)
            {
                continue;
            }

            return VersionRestoreResult.Restored(version, written.Version, written.Modified);
        }

        throw new TemplateConcurrencyException(project, view, annotationType, MaxRetries);
    }

    public async Task<IReadOnlyList<TemplateHistory>> GetTemplateHistoriesAsync(
        string organization,
        string project,
        string view,
        CancellationToken cancellationToken = default)
    {
        // one query of the partition: "{view}.gen.{type}" and "{view}.gnv.{type}.{n}", without the state items "gns"
        var currentPrefix = $"{view}.{EntityIdPrefixTypes.GenerateTemplate}.";
        var historyPrefix = $"{view}.{EntityIdPrefixTypes.GenerateTemplateVersion}.";
        var query = new QueryDefinition(
                "SELECT c.id, c.Version, c.Content, c.Modified FROM c WHERE STARTSWITH(c.id, @currentPrefix) OR STARTSWITH(c.id, @historyPrefix)")
            .WithParameter("@currentPrefix", currentPrefix)
            .WithParameter("@historyPrefix", historyPrefix);

        var container = _repositoryProvider.GetOrganizationContainer(organization).Container;
        var histories = new DocumentHistories<string>(StringComparer.Ordinal);
        using var iterator = container.GetItemQueryStreamIterator(
            query,
            requestOptions: new QueryRequestOptions { PartitionKey = PartitionKeys.GetCosmosTemplate(organization, project) });

        while (iterator.HasMoreResults)
        {
            using var response = await iterator.ReadNextAsync(cancellationToken);
            response.EnsureSuccessStatusCode();
            var page = response.Content.DeserializeNewtonsoft<QueryPage<DocumentArchiveRow>>(_serializerOptions);

            foreach (var row in page?.Documents ?? [])
            {
                var isCurrent = row.Id?.StartsWith(currentPrefix, StringComparison.Ordinal) == true;
                string? type = null;

                if (isCurrent)
                {
                    type = row.Id![currentPrefix.Length..];
                }
                else if (row.Id?.StartsWith(historyPrefix, StringComparison.Ordinal) == true)
                {
                    // "{type}.{n}"
                    type = row.Id[historyPrefix.Length..].Split('.')[0];
                }

                if (type is not null && IsTypeCode(type))
                {
                    histories.Add(type, row, isCurrent);
                }
            }
        }

        return histories.Build()
            .OrderBy(history => history.Identity, StringComparer.Ordinal)
            .Select(history => new TemplateHistory { AnnotationType = history.Identity, Versions = history.Versions, Current = history.Current })
            .ToList();
    }

    public async Task<ViewImportResult> ImportTemplateAsync(
        string organization,
        string project,
        string view,
        string annotationType,
        JObject content,
        ViewImportOptions options)
    {
        annotationType = NormalizeAnnotationType(annotationType);
        JObject document;

        try
        {
            // the directives apply to the document alone, as on a create
            document = await ((JObject)content.DeepClone()).RemoveRequested().ApplyPatchRequested();
        }
        catch (JsonPatchException exception)
        {
            return new ViewImportResult(ViewImportOutcome.Failed, ErrorCode: exception.ErrorCode, Message: exception.Message);
        }

        if (!document.HasValues)
        {
            return new ViewImportResult(
                ViewImportOutcome.Skipped,
                ErrorCode: ErrorCodes.EmptyDocument,
                Message: "An empty document is not imported; delete the template to clear it.");
        }

        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var partitionKey = PartitionKeys.GetCosmosTemplate(organization, project);
        var (existing, _) = await ReadTemplateAsync(repository, partitionKey, GetTemplateId(view, annotationType));

        // an empty template is no document, as in an export
        var hasContent = existing?.Content.HasValues == true;

        if (hasContent && JToken.DeepEquals(existing!.Content, document))
        {
            if (!options.DryRun)
            {
                // finish an invalidation of an earlier committed change, for example of an interrupted import
                var (state, stateEtag) = await ReadStateAsync(repository, partitionKey, view, annotationType);
                await CompletePendingInvalidationAsync(repository, partitionKey, project, view, annotationType, state, stateEtag);
            }

            return new ViewImportResult(ViewImportOutcome.Unchanged, existing.Version);
        }

        if (hasContent && options.Existing == ViewImportExisting.Skip)
        {
            return new ViewImportResult(
                ViewImportOutcome.Skipped,
                ErrorCode: ErrorCodes.DocumentExists,
                Message: $"The view has a different template {annotationType}, and Skip keeps it.");
        }

        var outcome = hasContent ? ViewImportOutcome.Updated : ViewImportOutcome.Created;

        if (options.DryRun)
        {
            return new ViewImportResult(outcome);
        }

        var written = await WriteTemplateAsync(organization, project, view, annotationType, document, options.Actor, merge: false);
        return new ViewImportResult(outcome, written.Version);
    }

    internal static string GetTemplateId(string view, string annotationType)
    {
        return $"{view}.{EntityIdPrefixTypes.GenerateTemplate}.{annotationType}";
    }

    internal static string GetTemplateStateId(string view, string annotationType)
    {
        return $"{view}.{EntityIdPrefixTypes.GenerateTemplateState}.{annotationType}";
    }

    private static string GetTemplateVersionIdPrefix(string view, string annotationType)
    {
        return $"{view}.{EntityIdPrefixTypes.GenerateTemplateVersion}.{annotationType}.";
    }

    private Task<(GenerateTemplateEntity? Item, string? ETag)> ReadTemplateAsync(OrganizationContainer repository, PartitionKey partitionKey, string id)
    {
        return repository.Container.TryReadItemWithETagAsync(
            id,
            partitionKey,
            stream => stream.DeserializeNewtonsoft<GenerateTemplateEntity>(_serializerOptions));
    }

    private Task<(GenerateTemplateStateEntity? Item, string? ETag)> ReadStateAsync(OrganizationContainer repository, PartitionKey partitionKey, string view, string annotationType)
    {
        return repository.Container.TryReadItemWithETagAsync(
            GetTemplateStateId(view, annotationType),
            partitionKey,
            stream => stream.DeserializeNewtonsoft<GenerateTemplateStateEntity>(_serializerOptions));
    }

    // Merges the value into the stored template, or replaces the template with it (an import). The directives apply to
    // the merged document, or to the value alone on a create or a replacement. An equal result writes nothing. The
    // type code is normalized.
    private async Task<GenerateTemplateEntity> WriteTemplateAsync(
        string organization,
        string project,
        string view,
        string annotationType,
        JObject value,
        AuditActor actor,
        bool merge)
    {
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var partitionKeyValue = PartitionKeys.GetTemplate(project);
        var partitionKey = repository.Key(partitionKeyValue);
        var id = GetTemplateId(view, annotationType);

        for (var attempt = 0; attempt <= MaxRetries; attempt++)
        {
            var (existing, etag) = await ReadTemplateAsync(repository, partitionKey, id);
            var (state, stateEtag) = await ReadStateAsync(repository, partitionKey, view, annotationType);

            // the input is mutated by the requested operations, each attempt works on a fresh copy
            var input = (JObject)value.DeepClone();

            if (existing is null)
            {
                // create a new template if there is nothing yet
                input = input.RemoveRequested();
                input = await input.ApplyPatchRequested();

                var template = await TryCreateVersionAsync(repository, project, view, annotationType, state, stateEtag, input, AuditStamp.Of(actor, _timeProvider.GetUtcNow()));
                if (template is null)
                {
                    continue;
                }

                return template;
            }

            JObject newContent;

            if (merge)
            {
                newContent = (JObject)existing.Content.DeepClone();
                newContent.MergeInto(input);
                newContent = newContent.RemoveRequested();
                newContent = await newContent.ApplyPatchRequested();
            }
            else
            {
                newContent = input.RemoveRequested();
                newContent = await newContent.ApplyPatchRequested();
            }

            if (JToken.DeepEquals(existing.Content, newContent))
            {
                // no change, but finish an invalidation of an earlier committed change
                await CompletePendingInvalidationAsync(repository, partitionKey, project, view, annotationType, state, stateEtag);
                return existing;
            }

            var updated = await TryWriteNextVersionAsync(repository, partitionKey, project, existing, etag!, state, stateEtag, newContent, AuditStamp.Of(actor, _timeProvider.GetUtcNow()));
            if (updated is null)
            {
                continue;
            }

            return updated;
        }

        throw new TemplateConcurrencyException(project, view, annotationType, MaxRetries);
    }

    private static async Task<ulong> GetMaxHistoryVersionAsync(OrganizationContainer repository, PartitionKey partitionKey, string view, string annotationType)
    {
        // fallback for templates written before the state record existed
        var maxVersionResponse = await repository.Container.GetItemLinqQueryable<GenerateTemplateHistoryEntity>(
                requestOptions: new QueryRequestOptions { PartitionKey = partitionKey })
            .Where(history => history.Id.StartsWith(GetTemplateVersionIdPrefix(view, annotationType)))
            .Select(history => history.Version)
            .MaxAsync();

        return maxVersionResponse.Resource;
    }

    // Creates the template of a type that has none, as the version after the last one ever allocated. Returns null when
    // another writer changed the template or its state meanwhile. restoredFrom marks a restore.
    private async Task<GenerateTemplateEntity?> TryCreateVersionAsync(
        OrganizationContainer repository,
        string project,
        string view,
        string annotationType,
        GenerateTemplateStateEntity? state,
        string? stateEtag,
        JObject content,
        AuditStamp modified,
        ulong? restoredFrom = null)
    {
        var partitionKeyValue = PartitionKeys.GetTemplate(project);
        var partitionKey = repository.Key(partitionKeyValue);
        var id = GetTemplateId(view, annotationType);

        // the state keeps the last version even after a deletion and an expiration of the history
        var lastVersion = state?.LastVersion ?? await GetMaxHistoryVersionAsync(repository, partitionKey, view, annotationType);
        var template = new GenerateTemplateEntity
        {
            PartitionKey = partitionKeyValue,
            Organization = repository.Organization,
            Id = id,
            AnnotationKey = annotationType,
            Name = annotationType,
            ProjectName = project,
            ViewName = view,
            Content = content,
            Modified = modified,
            Version = lastVersion + 1,
            RestoredFrom = restoredFrom,
        };

        // the version allocation and the creation are atomic, guarded by the state etag
        var createBatch = repository.Container.CreateTransactionalBatch(partitionKey);
        createBatch.CreateItem(template);
        AddStateWrite(createBatch, template, state, stateEtag, template.Version);
        var createdStateEtag = await TryExecuteWriteAsync(createBatch, id);
        if (createdStateEtag is null)
        {
            return null;
        }

        await InvalidateAsync(repository, partitionKey, project, view, annotationType, createdStateEtag, ChangeActor.From(modified.By));
        return template;
    }

    // Archives the stored version and writes the next one, guarded by the ETags of the template and its state. Returns
    // null on a concurrent change. restoredFrom marks a restore; any other write clears the mark.
    private async Task<GenerateTemplateEntity?> TryWriteNextVersionAsync(
        OrganizationContainer repository,
        PartitionKey partitionKey,
        string project,
        GenerateTemplateEntity existing,
        string etag,
        GenerateTemplateStateEntity? state,
        string? stateEtag,
        JObject newContent,
        AuditStamp modified,
        ulong? restoredFrom = null)
    {
        var updated = existing with
        {
            Version = Math.Max(existing.Version, state?.LastVersion ?? 0) + 1,
            Content = newContent,
            Modified = modified,
            RestoredFrom = restoredFrom,
        };

        // save history of the previous version together with the next version atomically
        var batch = repository.Container.CreateTransactionalBatch(partitionKey);
        batch.CreateItem(existing.ToHistory());
        batch.ReplaceItem(existing.Id, updated, new TransactionalBatchItemRequestOptions { IfMatchEtag = etag });
        AddStateWrite(batch, existing, state, stateEtag, updated.Version);
        var newStateEtag = await TryExecuteWriteAsync(batch, existing.Id);
        if (newStateEtag is null)
        {
            return null;
        }

        await InvalidateAsync(repository, partitionKey, project, existing.ViewName, existing.Name, newStateEtag, ChangeActor.From(modified.By));
        return updated;
    }

    private static void AddStateWrite(
        TransactionalBatch batch,
        GenerateTemplateEntity template,
        GenerateTemplateStateEntity? state,
        string? stateEtag,
        ulong version)
    {
        // the state write is always the last operation of the batch, its etag is read from the response
        var newState = new GenerateTemplateStateEntity
        {
            PartitionKey = template.PartitionKey,
            Organization = template.Organization,
            Id = GetTemplateStateId(template.ViewName, template.Name),
            AnnotationKey = template.AnnotationKey,
            Name = template.Name,
            ProjectName = template.ProjectName,
            ViewName = template.ViewName,
            LastVersion = Math.Max(state?.LastVersion ?? 0, version),
            IsInvalidationPending = true,
        };

        if (state is null)
        {
            batch.CreateItem(newState);
        }
        else
        {
            batch.ReplaceItem(newState.Id, newState, new TransactionalBatchItemRequestOptions { IfMatchEtag = stateEtag });
        }
    }

    /// <summary>
    /// Executes a template write batch; returns the new etag of the state record, or null on a concurrent modification.
    /// </summary>
    private static async Task<string?> TryExecuteWriteAsync(TransactionalBatch batch, string id)
    {
        using var response = await batch.ExecuteAsync();

        // history of the version already archived or state created (409), template or state changed (412), or template deleted (404) by another writer
        if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new ConfigurationStorageException(
                $"Failed to write template '{id}' with status {response.StatusCode}: {response.ErrorMessage}",
                response.StatusCode);
        }

        return response[response.Count - 1].ETag;
    }

    // The actor of the write that left the invalidation pending is not known here.
    private Task CompletePendingInvalidationAsync(
        OrganizationContainer repository,
        PartitionKey partitionKey,
        string project,
        string view,
        string annotationType,
        GenerateTemplateStateEntity? state,
        string? stateEtag)
    {
        return state?.IsInvalidationPending == true
            ? InvalidateAsync(repository, partitionKey, project, view, annotationType, stateEtag!, actor: null)
            : Task.CompletedTask;
    }

    private async Task InvalidateAsync(
        OrganizationContainer repository,
        PartitionKey partitionKey,
        string project,
        string view,
        string annotationType,
        string stateEtag,
        ChangeActor? actor)
    {
        // a failure leaves the pending flag set, a repeated request completes the invalidation
        await ConfigurationCacheInvalidator.InvalidateForTemplateAsync(repository, project, view, annotationType, actor, _changeRecorder);

        // clear the flag only if nobody changed the template meanwhile, otherwise their invalidation is still pending
        using var response = await repository.Container.PatchItemStreamAsync(
            GetTemplateStateId(view, annotationType),
            partitionKey,
            [PatchOperation.Set($"/{nameof(GenerateTemplateStateEntity.IsInvalidationPending)}", false)],
            new PatchItemRequestOptions { IfMatchEtag = stateEtag });
    }

    private static string NormalizeAnnotationType(string annotationType)
    {
        var normalized = annotationType.ToLowerInvariant();

        return AnnotationTypeCodes.ValidCodes.ContainsKey(normalized)
            ? normalized
            : throw new ArgumentOutOfRangeException(nameof(annotationType), annotationType, "Unknown annotation type code.");
    }

    // A type code as the writes store it, lower-case.
    private static bool IsTypeCode(string annotationType)
    {
        return AnnotationTypeCodes.ValidCodes.ContainsKey(annotationType)
               && string.Equals(annotationType, annotationType.ToLowerInvariant(), StringComparison.Ordinal);
    }
}
