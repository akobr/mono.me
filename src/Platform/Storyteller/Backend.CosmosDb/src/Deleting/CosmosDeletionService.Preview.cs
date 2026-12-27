using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.Entities.Annotations;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Caching.Memory;

namespace _42.Platform.Storyteller.Deleting;

// What a deletion would remove, counted before the delete. The counts are organization-wide queries (always with the
// predicate on c.Organization) and cost request units, so each instance keeps them for a few minutes, keyed by the
// target and the identity of its point: a later target of the same name is counted anew.
public partial class CosmosDeletionService
{
    private const string PreviewCachePrefix = "delpreview:";

    public async Task<DeletionPreview> PreviewAccessPointAsync(string key, CancellationToken cancellationToken = default)
    {
        var target = AccessPointTarget.Parse(key);
        var points = await ReadPointsAsync(target.Organization, target.Project, cancellationToken);
        var point = EnsureTargetExists(target, points);
        EnsureAncestorActive(target, points);

        if (point.Entity.ToDeletionNotice() is { } notice)
        {
            throw new TargetDeletedException(notice);
        }

        var cacheKey = GetPreviewCacheKey(target.Key, point.Entity);

        if (_cache.TryGetValue(cacheKey, out DeletionPreview? cached) && cached is not null)
        {
            return cached;
        }

        var preview = target.IsProject
            ? await CountProjectAsync(target, point.Entity, cancellationToken)
            : await CountOrganizationAsync(target, point.Entity, cancellationToken);

        _cache.Set(cacheKey, preview, DeletionTiming.PreviewCacheDuration);
        return preview;
    }

    public async Task<DeletionPreview> PreviewViewAsync(string organization, string project, string view, CancellationToken cancellationToken = default)
    {
        var target = ViewTarget.Create(organization, project, view);
        var points = await ReadPointsAsync(target.Organization, target.Project, cancellationToken);
        var point = EnsureProjectExists(target, points);
        EnsureProjectActive(points);

        if (point.Entity.ToViewDeletionNotices().GetValueOrDefault(target.View) is { } notice)
        {
            throw new TargetDeletedException(notice);
        }

        if (target.View == Constants.DefaultViewName)
        {
            throw new ConflictException($"The view '{target.View}' always exists; it is never deleted.", ErrorCodes.DefaultViewProtected);
        }

        var cacheKey = GetPreviewCacheKey(target.ProjectKey, point.Entity, target.View);

        if (_cache.TryGetValue(cacheKey, out DeletionPreview? cached) && cached is not null)
        {
            return cached;
        }

        var siblings = await ListDottedSiblingsAsync(target.Organization, target.Project, cancellationToken);
        var (isFound, _) = await FindViewAsync(target, siblings, cancellationToken);

        if (!isFound)
        {
            throw new NotFoundException($"The {target.Noun} doesn't exist.");
        }

        var data = await CountDataAsync(target.Organization, target.Project, target.View, siblings, cancellationToken);
        var preview = new DeletionPreview
        {
            Kind = DeletionTargetKind.View,
            Key = $"{target.ProjectKey}.{target.View}",
            Views = 1,
            Annotations = data.Annotations,
            Configurations = data.Configurations,
            KeyValues = data.KeyValues,
            Secrets = data.Secrets,
            CountedAt = _timeProvider.GetUtcNow(),
        };

        _cache.Set(cacheKey, preview, DeletionTiming.PreviewCacheDuration);
        return preview;
    }

    // The key of an instance's copy of a preview: the access point's key, the identity of its point and, for a view, the
    // view; the purge evicts it when it ends.
    internal static string GetPreviewCacheKey(string accessPointKey, AccessPointEntity point, string? view = null)
    {
        return view is null
            ? $"{PreviewCachePrefix}{accessPointKey}:{IdentityOf(point)}"
            : $"{PreviewCachePrefix}{accessPointKey}:{IdentityOf(point)}:{view}";
    }

    // The identity of a point for the keys of its caches: a project's instance, else when it was created; "-" for a
    // point created before either was recorded.
    private static string IdentityOf(AccessPointEntity point)
    {
        return point.Instance
            ?? point.CreatedAt?.UtcTicks.ToString(CultureInfo.InvariantCulture)
            ?? "-";
    }

    private static IEnumerable<string> MembersOf(AccessPointEntity point)
    {
        return point.AccessMap.Where(pair => pair.Value > AccountRole.None).Select(pair => pair.Key);
    }

    private async Task<DeletionPreview> CountProjectAsync(AccessPointTarget target, AccessPointEntity point, CancellationToken cancellationToken)
    {
        // what the purge removes: the partitions of a legacy sibling ("web.v2" of "web") are not the project's
        var siblings = await ListDottedSiblingsAsync(target.Organization, target.Project!, cancellationToken);
        var data = await CountDataAsync(target.Organization, target.Project, view: null, siblings, cancellationToken);

        return new DeletionPreview
        {
            Kind = DeletionTargetKind.Project,
            Key = target.Key,
            Views = await CountViewsAsync(target.Organization, target.Project!, point, siblings, cancellationToken),
            Annotations = data.Annotations,
            Configurations = data.Configurations,
            KeyValues = data.KeyValues,
            Secrets = data.Secrets,
            Machines = await CountMachinesAsync(target.Organization, target.Project, cancellationToken),
            Members = MembersOf(point).Count(),
            Invitations = await CountPendingInvitationsAsync(target, cancellationToken),
            CountedAt = _timeProvider.GetUtcNow(),
        };
    }

    private async Task<DeletionPreview> CountOrganizationAsync(AccessPointTarget target, AccessPointEntity point, CancellationToken cancellationToken)
    {
        // Every project of the organization, members or not (decision 3 of the issue), the deleted ones included: the
        // organization's purge removes them too.
        var projects = await ListProjectPointsAsync(target.Organization, cancellationToken);
        var data = await CountDataAsync(target.Organization, project: null, view: null, siblings: [], cancellationToken);
        var names = projects.Select(project => project.Key.Split('.', 2)[1]).ToList();
        var views = 0;

        // each project's views without those of its legacy siblings, which are counted as theirs
        foreach (var (project, name) in projects.Zip(names))
        {
            views += await CountViewsAsync(target.Organization, name, project, DottedSiblings.Of(name, names), cancellationToken);
        }

        return new DeletionPreview
        {
            Kind = DeletionTargetKind.Organization,
            Key = target.Key,
            Projects = projects.Select(project => project.Key).ToList(),
            Views = views,
            Annotations = data.Annotations,
            Configurations = data.Configurations,
            KeyValues = data.KeyValues,
            Secrets = data.Secrets,
            Machines = await CountMachinesAsync(target.Organization, project: null, cancellationToken),
            Members = MembersOf(point).Concat(projects.SelectMany(MembersOf)).Distinct(StringComparer.Ordinal).Count(),
            Invitations = await CountPendingInvitationsAsync(target, cancellationToken),
            CountedAt = _timeProvider.GetUtcNow(),
        };
    }

    // The data of an organization, of a project (its partitions "{project}.*" without those of its legacy siblings) or of
    // one view of a project: annotations and configurations that are not soft-deleted, and the key/value pairs that are
    // not, public ones apart from secrets.
    private async Task<DataCounts> CountDataAsync(
        string organization,
        string? project,
        string? view,
        IReadOnlyList<string> siblings,
        CancellationToken cancellationToken)
    {
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var scope = project is null
            ? string.Empty
            : $" AND STARTSWITH(c.PartitionKey, @projectPrefix){DottedSiblings.Conditions(siblings.Count)}";

        if (view is not null)
        {
            scope += " AND c.ViewName = @view";
        }

        // The pairs live in "{project}.kv.{view}"; the id prefix alone is not a type (a view named "kv").
        var pairs = scope
            + (project is null ? " AND CONTAINS(c.PartitionKey, @keyValueInfix)" : " AND STARTSWITH(c.PartitionKey, @keyValuePrefix)")
            + " AND STARTSWITH(c.id, @keyValueId) AND IS_DEFINED(c.Content.Protection) AND NOT IS_DEFINED(c.Deleted.At)";
        var parameters = new List<(string Name, object? Value)>
        {
            ("@projectPrefix", $"{project}."),
            ("@view", view),
            ("@keyValueInfix", $".{PartitionKeys.KeyValuesPartitionInfix}."),
            ("@keyValuePrefix", $"{project}.{PartitionKeys.KeyValuesPartitionInfix}."),
            ("@keyValueId", $"{Entities.EntityIdPrefixTypes.KeyValue}."),
            ("@public", nameof(KeyValueProtection.Public)),
        };

        if (project is not null)
        {
            parameters.AddRange(DottedSiblings.Parameters(project, siblings));
        }

        return new DataCounts(
            Annotations: await CountAsync(repository, $"{scope} AND IS_DEFINED(c.AnnotationType) AND NOT IS_DEFINED(c.Deletion)", parameters, cancellationToken),
            Configurations: await CountAsync(
                repository,
                $"{scope} AND IS_DEFINED(c.AffectedCounter) AND IS_DEFINED(c.Content) AND NOT IS_DEFINED(c.AnnotationDeletionId)",
                parameters,
                cancellationToken),
            KeyValues: await CountAsync(repository, $"{pairs} AND c.Content.Protection = @public", parameters, cancellationToken),
            Secrets: await CountAsync(repository, $"{pairs} AND c.Content.Protection != @public", parameters, cancellationToken));
    }

    // The machines of a project ("{project}.access") or of every project of an organization, without their certificate
    // records, shared certificates and access audit records.
    private async Task<int> CountMachinesAsync(string organization, string? project, CancellationToken cancellationToken)
    {
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var condition = (project is null ? " AND ENDSWITH(c.PartitionKey, @machinesSuffix)" : " AND c.PartitionKey = @machines")
            + " AND IS_DEFINED(c.ObjectId) AND IS_DEFINED(c.AccessKey) AND NOT STARTSWITH(c.id, @audit)";

        return await CountAsync(
            repository,
            condition,
            [
                ("@machinesSuffix", ".access"),
                ("@machines", $"{project}.access"),
                ("@audit", AccessAuditEntity.IdPrefix),
            ],
            cancellationToken);
    }

    // The views of a project as the view service lists them with discovery (registered, found in the data without the
    // partitions of its legacy siblings, and default), without its deleted views.
    private async Task<int> CountViewsAsync(
        string organization,
        string project,
        AccessPointEntity point,
        IReadOnlyList<string> siblings,
        CancellationToken cancellationToken)
    {
        var repository = _repositoryProvider.GetOrganizationContainer(organization);
        var names = new HashSet<string>(StringComparer.Ordinal) { Constants.DefaultViewName };

        var registered = new QueryDefinition("SELECT VALUE c.Name FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.Name) AND IS_DEFINED(c.Created)")
            .WithParameter("@prefix", ViewEntity.IdPrefix);
        names.UnionWith(await QueryOrganizationAsync<string>(repository, registered, repository.QueryOptions(ViewEntity.GetPartitionKey(project)), cancellationToken));

        var discovered = repository.WithOrganization(DottedSiblings.Apply(
            new QueryDefinition(
                $"SELECT DISTINCT VALUE c.ViewName FROM c WHERE c.Organization = {OrganizationContainer.OrganizationParameter} "
                + $"AND STARTSWITH(c.PartitionKey, @prefix) AND IS_DEFINED(c.ViewName){DottedSiblings.Conditions(siblings.Count)}"),
            project,
            siblings)
            .WithParameter("@prefix", $"{project}."));
        names.UnionWith((await QueryOrganizationAsync<string>(repository, discovered, repository.QueryOptions(), cancellationToken))
            .Where(name => !string.IsNullOrWhiteSpace(name)));

        if (point.DeletedViews is { Count: > 0 } deleted)
        {
            names.ExceptWith(deleted.Keys);
        }

        return names.Count;
    }

    // The pending invitations that have not expired: to the project, or to the organization and every project of it.
    private async Task<int> CountPendingInvitationsAsync(AccessPointTarget target, CancellationToken cancellationToken)
    {
        var query = new QueryDefinition(
                "SELECT VALUE c.ExpiresAt FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.AccessPointKey) AND c.Status = @pending AND "
                + (target.IsProject ? "c.AccessPointKey = @key" : "(c.AccessPointKey = @key OR STARTSWITH(c.AccessPointKey, @keyPrefix))"))
            .WithParameter("@prefix", InvitationEntity.IdPrefix)
            .WithParameter("@pending", nameof(InvitationStatus.Pending))
            .WithParameter("@key", target.Key)
            .WithParameter("@keyPrefix", $"{target.Key}.");
        var now = _timeProvider.GetUtcNow();

        return (await QueryCoreAsync<DateTimeOffset>(query, cancellationToken)).Count(expiresAt => expiresAt > now);
    }

    // The legacy siblings of a project ("web.v2" of "web"), whose partitions its queries leave out as its purge does.
    private Task<List<string>> ListDottedSiblingsAsync(string organization, string project, CancellationToken cancellationToken)
    {
        return DottedSiblings.ListAsync(Core, organization, project, _serializerOptions, pacer: null, cancellationToken);
    }

    private async Task<int> CountAsync(
        OrganizationContainer repository,
        string condition,
        IEnumerable<(string Name, object? Value)> parameters,
        CancellationToken cancellationToken)
    {
        var query = repository.WithOrganization(new QueryDefinition(
            $"SELECT VALUE COUNT(1) FROM c WHERE c.Organization = {OrganizationContainer.OrganizationParameter}{condition}"));

        foreach (var (name, value) in parameters)
        {
            query = query.WithParameter(name, value);
        }

        return (await QueryOrganizationAsync<int>(repository, query, repository.QueryOptions(), cancellationToken)).Sum();
    }

    private static async Task<List<T>> QueryOrganizationAsync<T>(
        OrganizationContainer repository,
        QueryDefinition query,
        QueryRequestOptions options,
        CancellationToken cancellationToken)
    {
        var items = new List<T>();

        try
        {
            using var iterator = repository.Container.GetItemQueryIterator<T>(query, requestOptions: options);

            while (iterator.HasMoreResults)
            {
                items.AddRange(await iterator.ReadNextAsync(cancellationToken));
            }
        }
        catch (CosmosException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            // No container organizations yet: nothing to count.
        }

        return items;
    }

    private sealed record DataCounts(int Annotations, int Configurations, int KeyValues, int Secrets);
}
