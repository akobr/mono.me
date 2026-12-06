using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Deleting;

// The deletion state of a target from its access points in core: the organization's and the project's point in one
// ReadMany. Machines and background writers may take a copy of up to a minute (allowCached), as they take the machine
// and key/value policies; users always read fresh. Every read refreshes the copy of the instance.
public sealed class CosmosDeletionStateReader : IDeletionStateReader
{
    private readonly IContainerRepositoryProvider _repositoryProvider;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly IMemoryCache _cache;

    public CosmosDeletionStateReader(
        IContainerRepositoryProvider repositoryProvider,
        IOptions<JsonSerializerOptions> serializerOptions,
        IMemoryCache cache)
    {
        _repositoryProvider = repositoryProvider;
        _serializerOptions = serializerOptions.Value;
        _cache = cache;
    }

    // The key of an instance's copy of the state: del:{organization} or del:{organization}.{project}.
    public static string GetCacheKey(string organization, string? project)
    {
        return string.IsNullOrWhiteSpace(project) ? $"del:{organization}" : $"del:{organization}.{project}";
    }

    public async Task<DeletionState> GetStateAsync(string organization, string? project, bool allowCached, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);

        project = string.IsNullOrWhiteSpace(project) ? null : project;

        // An organization's name never holds a dot. A dotted one (from a route) would read another target's points ("a.b"
        // with "c" is "a" with "b.c") and share its cache key, so it is a missing organization, and nothing is cached.
        if (IsDotted(organization))
        {
            return ToState(null, null, isProjectRead: project is not null);
        }

        var cacheKey = GetCacheKey(organization, project);

        if (allowCached && _cache.TryGetValue(cacheKey, out DeletionState? cached) && cached is not null)
        {
            return cached;
        }

        var state = await ReadStateAsync(_repositoryProvider.GetCore().Container, organization, project, _serializerOptions, cancellationToken);

        _cache.Set(cacheKey, state, DeletionTiming.StateCacheDuration);
        return state;
    }

    public async Task<IReadOnlySet<string>> GetDeletedKeysAsync(IEnumerable<string> accessPointKeys, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(accessPointKeys);

        return await FindDeletedKeysAsync(_repositoryProvider.GetCore().Container, accessPointKeys, _serializerOptions, cancellationToken);
    }

    // The organization's point and, with a project, the project's point, read fresh in one ReadMany: the state for a
    // writer of this assembly that reads no point itself (no copy of the instance is taken or kept).
    internal static async Task<DeletionState> ReadStateAsync(
        Container core,
        string organization,
        string? project,
        JsonSerializerOptions serializerOptions,
        CancellationToken cancellationToken)
    {
        var projectKey = string.IsNullOrWhiteSpace(project) ? null : $"{organization}.{project}";

        // a dotted organization is missing (see GetStateAsync), never the points of another target
        if (IsDotted(organization))
        {
            return ToState(null, null, isProjectRead: projectKey is not null);
        }

        var points = await AccessPointDocuments.ReadManyAsync(
            core,
            projectKey is null ? [organization] : [organization, projectKey],
            serializerOptions,
            cancellationToken);

        return ToState(
            points.GetValueOrDefault(organization)?.Entity,
            projectKey is null ? null : points.GetValueOrDefault(projectKey)?.Entity,
            isProjectRead: projectKey is not null);
    }

    // The keys among the given ones whose point, or whose organization's point, carries a stamp; read fresh.
    internal static async Task<IReadOnlySet<string>> FindDeletedKeysAsync(
        Container core,
        IEnumerable<string> accessPointKeys,
        JsonSerializerOptions serializerOptions,
        CancellationToken cancellationToken)
    {
        var keys = accessPointKeys
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var deleted = new HashSet<string>(StringComparer.Ordinal);

        if (keys.Count == 0)
        {
            return deleted;
        }

        // The points themselves and their organizations' points: a project of a deleted organization is deleted too.
        var organizations = keys.Select(OrganizationOf);
        var points = await AccessPointDocuments.ReadManyAsync(
            core,
            keys.Concat(organizations),
            serializerOptions,
            cancellationToken);

        foreach (var key in keys)
        {
            if (points.GetValueOrDefault(key)?.Entity.Deletion is not null
                || points.GetValueOrDefault(OrganizationOf(key))?.Entity.Deletion is not null)
            {
                deleted.Add(key);
            }
        }

        return deleted;
    }

    // The state of the points as read; a stub (purged, its name not free yet) is deleted like a stamped point.
    internal static DeletionState ToState(AccessPointEntity? organization, AccessPointEntity? project, bool isProjectRead)
    {
        return new DeletionState(
            organization?.ToDeletionNotice(),
            project?.ToDeletionNotice(),
            project?.ToViewDeletionNotices() ?? new Dictionary<string, DeletionNotice>(StringComparer.Ordinal))
        {
            OrganizationExists = organization is not null,
            ProjectExists = !isProjectRead || project is not null,
            OrganizationCreatedAt = organization?.CreatedAt,
            ProjectCreatedAt = project?.CreatedAt,
            ProjectInstance = project?.Instance,
        };
    }

    // The organization of an access point key: the key itself for an organization, its first segment for a project.
    internal static string OrganizationOf(string key)
    {
        var separator = key.IndexOf('.', StringComparison.Ordinal);
        return separator < 0 ? key : key[..separator];
    }

    private static bool IsDotted(string organization)
    {
        return organization.Contains('.', StringComparison.Ordinal);
    }
}
