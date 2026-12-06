namespace _42.Platform.Storyteller.Deleting;

// The one definition of "deleted" for every reader and writer: the stamps of an organization, a project and its views,
// read from their access points.
public interface IDeletionStateReader
{
    // The organization's point and, with a project, the project's point, in one read. With allowCached (machines and
    // background writers) an instance may answer from a copy of up to DeletionTiming.StateCacheDuration; users always
    // read fresh, so a deletion is gone for people at once.
    Task<DeletionState> GetStateAsync(string organization, string? project, bool allowCached, CancellationToken cancellationToken = default);

    // The keys among the given access point keys that are deleted: by their own stamp, or by their organization's.
    Task<IReadOnlySet<string>> GetDeletedKeysAsync(IEnumerable<string> accessPointKeys, CancellationToken cancellationToken = default);
}
