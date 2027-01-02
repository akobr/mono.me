namespace _42.Crumble;

/// <summary>
/// Keeps the crumbs that are left for a message in the memory of a host of one process. After a restart all crumbs of the
/// message run again, which the contract of an event allows.
/// </summary>
/// <param name="visibilityTimeout">After what time a message with a failure comes again.</param>
/// <param name="time">The clock.</param>
internal sealed class MessageProgressInMemory(TimeSpan visibilityTimeout, TimeProvider time) : IMessageProgress
{
    // a search looks at all entries, and there are many after an outage that made all messages fail
    private static readonly TimeSpan SearchInterval = TimeSpan.FromHours(1);

    // a message that has not come again by then, also with a backlog in its queue, was taken by somebody else
    private readonly TimeSpan _lifetime = visibilityTimeout + TimeSpan.FromDays(1);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, (string[] CrumbsLeft, long SavedAt)> _entries = new(StringComparer.Ordinal);
    private long _searchedAt = time.GetTimestamp();

    public Task<string[]?> GetCrumbsLeft(string key)
    {
        lock (_lock)
        {
            return Task.FromResult(_entries.TryGetValue(key, out var entry) ? entry.CrumbsLeft : null);
        }
    }

    public Task SaveCrumbsLeft(string key, string[] crumbKeys)
    {
        lock (_lock)
        {
            DropAbandoned();
            _entries[key] = (crumbKeys, time.GetTimestamp());
        }

        return Task.CompletedTask;
    }

    public Task Clear(string key)
    {
        lock (_lock)
        {
            _entries.Remove(key);
        }

        return Task.CompletedTask;
    }

    /// <summary>Drops the entries that nobody will clear. Without it they would stay until the process ends.</summary>
    private void DropAbandoned()
    {
        if (time.GetElapsedTime(_searchedAt) < SearchInterval)
        {
            return;
        }

        _searchedAt = time.GetTimestamp();

        foreach (var (key, entry) in _entries)
        {
            if (time.GetElapsedTime(entry.SavedAt) > _lifetime)
            {
                _entries.Remove(key);
            }
        }
    }
}
