using _42.Platform.Storyteller.KeyValues;

namespace _42.Platform.Storyteller.Features;

// What the plan of an organization and its add-ons include. Asked after IDeploymentAvailability and before the settings
// of the project: a feature works only when all three allow it.
public interface IOrganizationPlans
{
    // As known now, at most a minute old. Never fails: what can't be read is a state of the answer.
    ValueTask<OrganizationPlan> GetAsync(string organization, CancellationToken cancellationToken = default);

    // The same for a caller that has just read the type of the organization: what is known of it as another type is out of
    // date, so it is read again. Only the last known plan, while the documents can't be read, may still be one of the
    // other type.
    ValueTask<OrganizationPlan> GetAsync(string organization, string type, CancellationToken cancellationToken = default) => GetAsync(organization, cancellationToken);

    // For something new that needs the feature: a plan that doesn't include it is read again first, so one that was just
    // bought counts at once. When the feature is one of machines, the plan is also recorded before this returns, because
    // the time a machine goes on after the end of its feature depends on it.
    ValueTask<OrganizationPlan> GetForNewAsync(string organization, string feature, CancellationToken cancellationToken = default);
}

public static class OrganizationPlansExtensions
{
    // For a new machine, a new shared certificate, and a kind that a project enables.
    public static ValueTask EnsureIncludedAsync(this IOrganizationPlans plans, string organization, MachineCredentialKind kind, CancellationToken cancellationToken = default)
    {
        return EnsureIncludedAsync(plans, organization, PlatformFeatures.Of(kind), FeatureErrors.Describe(kind), cancellationToken);
    }

    // For a new secret, an existing one that changes its level, and a level that a project enables.
    public static ValueTask EnsureIncludedAsync(this IOrganizationPlans plans, string organization, KeyValueProtection protection, CancellationToken cancellationToken = default)
    {
        return PlatformFeatures.Of(protection) is { } feature
            ? EnsureIncludedAsync(plans, organization, feature, $"the protection level '{protection}'", cancellationToken)
            : ValueTask.CompletedTask;
    }

    // For an existing machine that signs in: it goes on for a time after its feature ended.
    public static async ValueTask EnsureMachineWorksAsync(this IOrganizationPlans plans, string organization, MachineCredentialKind kind, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plans);
        var feature = PlatformFeatures.Of(kind);

        if (!PlatformFeatures.IsDecidedByPlan(feature))
        {
            return;
        }

        var plan = await plans.GetAsync(organization, cancellationToken);

        if (plan.Find(feature) is { IsIncluded: false, WorksUntil: { } worksUntil } && worksUntil <= plan.EvaluatedAt)
        {
            throw FeatureErrors.EndedWithPlan(organization, kind, worksUntil);
        }
    }

    private static async ValueTask EnsureIncludedAsync(IOrganizationPlans plans, string organization, string feature, string description, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plans);

        if (PlatformFeatures.IsDecidedByPlan(feature)
            && !(await plans.GetForNewAsync(organization, feature, cancellationToken)).Includes(feature))
        {
            throw FeatureErrors.NotInPlan(organization, feature, description);
        }
    }
}
