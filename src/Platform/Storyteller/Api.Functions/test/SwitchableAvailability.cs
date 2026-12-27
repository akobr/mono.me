using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// What the deployment offers, switched by the test while everything that asks for it goes on.
internal sealed class SwitchableAvailability(MachineAuthenticationOptions? options = null) : IDeploymentAvailability
{
    private readonly MachineAuthenticationOptions _options = options ?? new MachineAuthenticationOptions();

    public DeploymentAvailability Current { get; private set; } = new(options ?? new MachineAuthenticationOptions());

    public void TurnOff(params MachineCredentialKind[] kinds) => Current = new DeploymentAvailability(_options, turnedOffKinds: kinds);

    public void TurnOff(params KeyValueProtection[] protections) => Current = new DeploymentAvailability(_options, protections);

    public void TurnEverythingOn() => Current = new DeploymentAvailability(_options);

    public ValueTask<DeploymentAvailability> GetForAsync(MachineCredentialKind kind, CancellationToken cancellationToken = default) => ValueTask.FromResult(Current);

    public ValueTask<DeploymentAvailability> GetForAsync(KeyValueProtection protection, CancellationToken cancellationToken = default) => ValueTask.FromResult(Current);
}
