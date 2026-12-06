using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.KeyValues.Protection;

namespace _42.Platform.Storyteller.KeyValues.Policy;

// The policy of a project, with the defaults when none was stored. Cached briefly.
public interface IKeyValuePolicyStore
{
    Task<KeyValuePolicy> GetAsync(string organization, string project, CancellationToken cancellationToken = default);

    // The stored policy past the cache, which it refreshes: for the policy endpoints and every change of the policy, so an
    // instance that still caches an older copy never answers with it, nor rejects the current version as stale.
    Task<KeyValuePolicy> GetCurrentAsync(string organization, string project, CancellationToken cancellationToken = default);

    // The scope of the project's key-encryption keys, with the project's instance: from the same cached read of the access
    // point as GetAsync. A project without an access point, or created before instances, has no instance.
    Task<KeyValueScope> GetScopeAsync(string organization, string project, CancellationToken cancellationToken = default);

    // Replaces the policy; a concurrent change (the stored version differs from policy.Version - 1) fails with PolicyVersionMismatch.
    // A change of what decides access (AccessAuditValues.KeyValuePolicy) writes the caller's access audit record with it.
    Task<KeyValuePolicy> SetAsync(string organization, string project, KeyValuePolicy policy, AccessCaller caller, CancellationToken cancellationToken = default);

    // Every project that has a stored policy, with the scope of its keys, for the maintenance runs: an Administrator saved
    // it, or the project's first Standard write recorded its Standard key.
    Task<IReadOnlyList<(string Organization, string Project, KeyValuePolicy Policy, KeyValueScope Scope)>> ListAsync(CancellationToken cancellationToken = default);
}

public static class KeyValuePolicyDefaults
{
    public static KeyValuePolicy Create() => new();
}
