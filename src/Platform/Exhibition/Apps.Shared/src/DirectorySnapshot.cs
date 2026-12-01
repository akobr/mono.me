namespace _42.Platform.Exhibition.Apps.Shared;

// One read of the directory: the Solution and its tenants, by key, ordinally.
internal sealed class DirectorySnapshot
{
    private readonly Dictionary<string, Tenant> _byKey;
    private readonly HashSet<string> _readable;

    public DirectorySnapshot(SolutionInfo solution, IReadOnlyList<Tenant> tenants, DateTimeOffset readAt, Func<Tenant, IReadOnlyList<string>> extraKeys)
    {
        Solution = solution;
        Tenants = tenants;
        ReadAt = readAt;
        _byKey = tenants.ToDictionary(tenant => tenant.Key, StringComparer.Ordinal);
        _readable = new HashSet<string>(tenants.Select(tenant => tenant.Key).Concat(tenants.SelectMany(extraKeys)), StringComparer.Ordinal);
    }

    public SolutionInfo Solution { get; }

    public IReadOnlyList<Tenant> Tenants { get; }

    public DateTimeOffset ReadAt { get; }

    // By the exact key, as a caller must give it.
    public Tenant? Find(string key)
    {
        return _byKey.GetValueOrDefault(key);
    }

    // Whether the application may read the configuration of the key: a tenant's, or one that the application reads
    // for a tenant. No other key ever reaches the platform.
    public bool IsReadable(string key)
    {
        return _readable.Contains(key);
    }
}
