using System;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.Entities.Configurations;
using _42.Platform.Storyteller.Features;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Accessing;

// The documents of the plans, in process and one point read each: over HTTP, or through the composition of the effective
// configuration, the sign-in of a machine would wait for another read of the platform.
public sealed class CosmosOrganizationPlanSource : IOrganizationPlanSource
{
    private const string ResponsibilityName = "storyteller";

    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly PlanOptions _options;

    public CosmosOrganizationPlanSource(
        IContainerRepositoryProvider repositoryProvider,
        IOptions<JsonSerializerOptions> serializerOptions,
        IOptions<PlanOptions> options)
    {
        _repositoryProvider = repositoryProvider;
        _serializerOptions = serializerOptions.Value;
        _options = options.Value;
    }

    public Task<PlanDocument?> ReadDefinitionsAsync(CancellationToken cancellationToken = default)
    {
        return ReadConfigurationAsync(AnnotationKey.CreateResponsibility(ResponsibilityName), cancellationToken);
    }

    public Task<PlanDocument?> ReadSubscriptionAsync(string organization, CancellationToken cancellationToken = default)
    {
        return ReadConfigurationAsync(AnnotationKey.CreateUsage(organization, ResponsibilityName), cancellationToken);
    }

    public async Task<OrganizationPlanFacts?> ReadOrganizationAsync(string organization, CancellationToken cancellationToken = default)
    {
        using var response = await _repositoryProvider.GetCore().Container.ReadItemStreamAsync(
            $"{AccessPointEntity.IdPrefix}{organization}",
            new PartitionKey(AccessPointEntity.Partition),
            cancellationToken: cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var entity = response.Content.DeserializeSystemTextJson<AccessPointEntity>(_serializerOptions);

        return entity is null || !entity.IsOrganization()
            ? null
            : new OrganizationPlanFacts(OrganizationTypeRules.Of(entity.Type), entity.CreatedAt, entity.TypeChangedAt, entity.Plan)
            {
                ETag = response.Headers.ETag,
            };
    }

    // Only the member Plan: a patch leaves alone whatever a newer API keeps on the access point. With the ETag, so a
    // plan that was evaluated for a type which changed meanwhile is never recorded.
    public async Task<bool> TrySaveRecordAsync(string organization, OrganizationPlanFacts facts, OrganizationPlanRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(facts);
        using var response = await _repositoryProvider.GetCore().Container.PatchItemStreamAsync(
            $"{AccessPointEntity.IdPrefix}{organization}",
            new PartitionKey(AccessPointEntity.Partition),
            [PatchOperation.Set($"/{nameof(AccessPointEntity.Plan)}", record)],
            new PatchItemRequestOptions { IfMatchEtag = facts.ETag, EnableContentResponseOnWrite = false },
            cancellationToken);

        // Changed or deleted meanwhile: the caller reads the organization again.
        if (response.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        return true;
    }

    private async Task<PlanDocument?> ReadConfigurationAsync(AnnotationKey annotation, CancellationToken cancellationToken)
    {
        if (!_options.TryGetProject(out var organization, out var project))
        {
            throw new FormatException($"{PlanOptions.SectionName}:{nameof(PlanOptions.Project)} names no project.");
        }

        var key = FullKey.Create(annotation, organization, project, _options.View);
        using var response = await _repositoryProvider.GetOrganizationContainer(organization).Container.ReadItemStreamAsync(
            AnnotationItemIds.Configuration(key.ViewName, key.Annotation.ToString()),
            key.GetCosmosPartitionKey(),
            cancellationToken: cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        using var document = await JsonDocument.ParseAsync(response.Content, cancellationToken: cancellationToken);
        var root = document.RootElement;

        // The configuration of a deleted annotation waits for the end of its retention: nobody can see it.
        if (root.TryGetProperty(nameof(ConfigurationEntity.AnnotationDeletionId), out var deletion) && deletion.ValueKind != JsonValueKind.Null)
        {
            return null;
        }

        if (!root.TryGetProperty(nameof(ConfigurationEntity.Content), out var content))
        {
            return null;
        }

        return new PlanDocument(
            content.Clone(),
            root.TryGetProperty(nameof(ConfigurationEntity.Modified), out var modified)
                && modified.ValueKind == JsonValueKind.Object
                && modified.TryGetProperty(nameof(AuditStamp.At), out var at)
                && at.TryGetDateTimeOffset(out var modifiedAt)
                    ? modifiedAt
                    : null);
    }
}
