using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.KeyValues;

namespace _42.Platform.Storyteller.Features;

// What the deployment offers at one moment: its machine credential kinds and its secret levels, by the app settings (the
// hard limit) and what the platform turns off on top of them. Immutable: one decision reads one of them.
public sealed class DeploymentAvailability
{
    public DeploymentAvailability(
        MachineAuthenticationOptions machineAuthentication,
        IEnumerable<KeyValueProtection>? disabledProtections = null,
        IEnumerable<MachineCredentialKind>? turnedOffKinds = null)
    {
        ArgumentNullException.ThrowIfNull(machineAuthentication);
        MachineAuthentication = machineAuthentication.WithDisabledKinds(turnedOffKinds ?? []);
        DisabledProtections = (disabledProtections ?? []).Where(IsSwitchable).Distinct().Order().ToList();
    }

    // The machine settings of the deployment, whose DisabledCredentialKinds are everything that is turned off now.
    public MachineAuthenticationOptions MachineAuthentication { get; }

    // The secret levels that are turned off now, in enum order.
    public IReadOnlyList<KeyValueProtection> DisabledProtections { get; }

    // Public pairs and standard secrets are what the platform is, so no deployment turns them off.
    public static bool IsSwitchable(KeyValueProtection protection)
    {
        return PlatformFeatures.Of(protection) is not null;
    }

    public bool IsOffered(MachineCredentialKind kind)
    {
        return !MachineAuthentication.IsTurnedOff(kind);
    }

    public bool IsOffered(KeyValueProtection protection)
    {
        return !DisabledProtections.Contains(protection);
    }
}
