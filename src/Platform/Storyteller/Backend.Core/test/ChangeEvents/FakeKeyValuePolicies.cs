using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.KeyValues.Policy;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// One policy for every project (the defaults unless a test sets it), and the maintenance that records the Standard key.
internal sealed class FakeKeyValuePolicies : IKeyValuePolicyStore, IKeyValueMaintenanceService
{
    public KeyValuePolicy Policy { get; set; } = KeyValuePolicyDefaults.Create();

    public int StandardKeyRecords { get; private set; }

    public bool FailToRecordStandardKey { get; set; }

    public Task<KeyValuePolicy> GetAsync(string organization, string project, CancellationToken cancellationToken = default) => Task.FromResult(Policy);

    public Task<KeyValuePolicy> GetCurrentAsync(string organization, string project, CancellationToken cancellationToken = default) => Task.FromResult(Policy);

    public Task<KeyValuePolicy> SetAsync(string organization, string project, KeyValuePolicy policy, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        Policy = policy;
        return Task.FromResult(policy);
    }

    public Task<IReadOnlyList<(string Organization, string Project, KeyValuePolicy Policy)>> ListAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<(string, string, KeyValuePolicy)>>([]);

    public Task RunAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<RewrapStatus?> RewrapAsync(string organization, string project, KeyValueProtection protection, CancellationToken cancellationToken = default)
        => Task.FromResult<RewrapStatus?>(null);

    public Task<KeyValuePolicy> CheckKeysAsync(string organization, string project, bool force = false, CancellationToken cancellationToken = default)
        => Task.FromResult(Policy);

    public Task<KeyValuePolicy> RecordStandardKeyAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        StandardKeyRecords++;

        if (FailToRecordStandardKey)
        {
            throw new TimeoutException("The vault did not answer.");
        }

        return Task.FromResult(Policy);
    }
}
