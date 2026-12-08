using System.Collections.Concurrent;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;

namespace _42.Platform.Storyteller.KeyValues.Azure.KeyVault.IntegrationTests;

internal sealed class InMemoryPolicyStore : IKeyValuePolicyStore
{
    private readonly ConcurrentDictionary<string, KeyValuePolicy> _policies = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _instances = new(StringComparer.Ordinal);

    public Task<KeyValuePolicy> GetAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_policies.GetValueOrDefault($"{organization}.{project}") ?? new KeyValuePolicy());
    }

    public Task<KeyValuePolicy> GetCurrentAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        return GetAsync(organization, project, cancellationToken);
    }

    public Task<KeyValueScope> GetScopeAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new KeyValueScope(organization, project, _instances.GetValueOrDefault($"{organization}.{project}")));
    }

    // The instance of a project, as its access point would carry it; none by default (a project created before instances).
    public void SetInstance(string organization, string project, string? instance)
    {
        if (instance is null)
        {
            _instances.TryRemove($"{organization}.{project}", out _);
        }
        else
        {
            _instances[$"{organization}.{project}"] = instance;
        }
    }

    public Task<KeyValuePolicy> SetAsync(string organization, string project, KeyValuePolicy policy, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        _policies[$"{organization}.{project}"] = policy;
        return Task.FromResult(policy);
    }

    public Task<IReadOnlyList<(string Organization, string Project, KeyValuePolicy Policy, KeyValueScope Scope)>> ListAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<(string, string, KeyValuePolicy, KeyValueScope)> list = _policies
            .Select(entry =>
            {
                var segments = entry.Key.Split('.', 2);
                var scope = new KeyValueScope(segments[0], segments[1], _instances.GetValueOrDefault(entry.Key));
                return (segments[0], segments[1], entry.Value, scope);
            })
            .ToList();
        return Task.FromResult(list);
    }
}
