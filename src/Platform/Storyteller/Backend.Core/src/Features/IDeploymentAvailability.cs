using _42.Platform.Storyteller.KeyValues;

namespace _42.Platform.Storyteller.Features;

// The one place that says what the deployment offers. It is asked at every decision, never copied: the platform can turn
// a feature off while the API runs (section Availability of the API's own configuration).
public interface IDeploymentAvailability
{
    // What is known now. In the first seconds of an instance that is the app settings alone.
    DeploymentAvailability Current { get; }

    // For a decision about one kind or level: the same, but in the first seconds of an instance it waits for what the
    // platform says, when the platform could still turn that kind or level off. The wait is short and never fails.
    ValueTask<DeploymentAvailability> GetForAsync(MachineCredentialKind kind, CancellationToken cancellationToken = default);

    ValueTask<DeploymentAvailability> GetForAsync(KeyValueProtection protection, CancellationToken cancellationToken = default);
}

public static class DeploymentAvailabilityExtensions
{
    // For a decision about several kinds at once.
    public static async ValueTask<DeploymentAvailability> GetForAsync(this IDeploymentAvailability availability, IEnumerable<MachineCredentialKind> kinds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(availability);

        foreach (var kind in kinds)
        {
            await availability.GetForAsync(kind, cancellationToken);
        }

        return availability.Current;
    }

    public static async ValueTask EnsureOfferedAsync(this IDeploymentAvailability availability, MachineCredentialKind kind, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(availability);

        if (!(await availability.GetForAsync(kind, cancellationToken)).IsOffered(kind))
        {
            throw FeatureErrors.NotOffered(kind);
        }
    }

    public static async ValueTask EnsureOfferedAsync(this IDeploymentAvailability availability, KeyValueProtection protection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(availability);

        // No look at all for what can't be turned off: most values are public or standard.
        if (DeploymentAvailability.IsSwitchable(protection)
            && !(await availability.GetForAsync(protection, cancellationToken)).IsOffered(protection))
        {
            throw FeatureErrors.NotOffered(protection);
        }
    }
}
