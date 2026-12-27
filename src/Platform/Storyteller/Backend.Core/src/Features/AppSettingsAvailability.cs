using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.KeyValues;

namespace _42.Platform.Storyteller.Features;

// The availability by the app settings alone (MachineAuth:DisabledCredentialKinds and KeyValues:DisabledProtections),
// fixed for the life of the process: for the tools next to the API, and for an API without its own configuration.
public sealed class AppSettingsAvailability : IDeploymentAvailability
{
    public AppSettingsAvailability(MachineAuthenticationOptions? machineOptions = null, KeyValueOptions? keyValueOptions = null)
    {
        Current = new DeploymentAvailability(machineOptions ?? new MachineAuthenticationOptions(), keyValueOptions?.DisabledProtections);
    }

    public DeploymentAvailability Current { get; }

    public ValueTask<DeploymentAvailability> GetForAsync(MachineCredentialKind kind, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(Current);
    }

    public ValueTask<DeploymentAvailability> GetForAsync(KeyValueProtection protection, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(Current);
    }
}
