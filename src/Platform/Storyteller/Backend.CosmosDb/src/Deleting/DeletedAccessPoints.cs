using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller.Deleting;

// "Deleted" for the readers and writers of core "access" that read access points themselves: a point is deleted when it,
// or for a project its organization's point, carries a stamp (a stub of a purged target included), ancestor first, as
// DeletionState decides it for everyone else.
internal static class DeletedAccessPoints
{
    public static bool IsProjectKey(string key) => key.Contains('.');

    // The state of a point as read, with its organization's point (none for an organization's own point).
    public static DeletionState StateOf(AccessPointEntity point, AccessPointEntity? organization)
    {
        return IsProjectKey(point.Key)
            ? CosmosDeletionStateReader.ToState(organization, point, isProjectRead: true)
            : CosmosDeletionStateReader.ToState(point, null, isProjectRead: false);
    }

    // Whether a point is deleted, by its own stamp or its organization's, among points read together with their
    // organizations' points (by key); a project whose organization's point was not read counts by its own stamp only.
    public static bool IsDeleted(AccessPointEntity point, IReadOnlyDictionary<string, AccessPointEntity> pointsByKey)
    {
        var organization = IsProjectKey(point.Key)
            ? pointsByKey.GetValueOrDefault(CosmosDeletionStateReader.OrganizationOf(point.Key))
            : null;
        return StateOf(point, organization).IsDeleted();
    }

    // Throws TargetDeletedException (404, or 409 with asConflict) when the point or its organization's point is deleted.
    // A project's organization point is read fresh for it; the caller has already read the point itself.
    public static async Task EnsureActiveAsync(
        Container core,
        AccessPointEntity point,
        JsonSerializerOptions serializerOptions,
        CancellationToken cancellationToken = default,
        bool asConflict = false)
    {
        var organization = IsProjectKey(point.Key)
            ? await ReadAsync(core, CosmosDeletionStateReader.OrganizationOf(point.Key), serializerOptions, cancellationToken)
            : null;
        StateOf(point, organization).EnsureActive(asConflict: asConflict);
    }

    public static Task<AccessPointEntity?> ReadAsync(
        Container core,
        string key,
        JsonSerializerOptions serializerOptions,
        CancellationToken cancellationToken = default)
    {
        return core.TryReadItemAsync(
            AccessPointDocuments.GetId(key),
            new PartitionKey(AccessPointEntity.Partition),
            stream => stream.DeserializeSystemTextJson<AccessPointEntity>(serializerOptions),
            cancellationToken: cancellationToken);
    }
}
