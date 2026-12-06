namespace _42.Platform.Storyteller.Deleting;

public static class DeletionStateReader
{
    // A reader for which nothing is deleted (DeletionState.None): for tests and hosts without storage.
    public static IDeletionStateReader None { get; } = new NoDeletionStateReader();

    private sealed class NoDeletionStateReader : IDeletionStateReader
    {
        private static readonly IReadOnlySet<string> NoKeys = new HashSet<string>(StringComparer.Ordinal);

        public Task<DeletionState> GetStateAsync(string organization, string? project, bool allowCached, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(DeletionState.None);
        }

        public Task<IReadOnlySet<string>> GetDeletedKeysAsync(IEnumerable<string> accessPointKeys, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(NoKeys);
        }
    }
}
