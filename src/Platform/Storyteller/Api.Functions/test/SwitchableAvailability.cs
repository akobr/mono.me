using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// What the deployment offers, switched by the test while everything that asks for it goes on.
internal sealed class SwitchableAvailability(MachineAuthenticationOptions? options = null) : IDeploymentAvailability
{
    private readonly MachineAuthenticationOptions _options = options ?? new MachineAuthenticationOptions();
    private MachineCredentialKind? _arriving;

    public DeploymentAvailability Current { get; private set; } = new(options ?? new MachineAuthenticationOptions());

    public void TurnOff(params MachineCredentialKind[] kinds) => Current = new DeploymentAvailability(_options, turnedOffKinds: kinds);

    public void TurnOff(params KeyValueProtection[] protections) => Current = new DeploymentAvailability(_options, protections);

    // As in the first seconds of an instance: only whoever asks for the kind waits for what the platform says.
    public void TurnOffOnceAskedFor(MachineCredentialKind kind) => _arriving = kind;

    public void TurnEverythingOn() => Current = new DeploymentAvailability(_options);

    public ValueTask<DeploymentAvailability> GetForAsync(MachineCredentialKind kind, CancellationToken cancellationToken = default)
    {
        if (kind == _arriving)
        {
            TurnOff(kind);
        }

        return ValueTask.FromResult(Current);
    }

    public ValueTask<DeploymentAvailability> GetForAsync(KeyValueProtection protection, CancellationToken cancellationToken = default) => ValueTask.FromResult(Current);
}
