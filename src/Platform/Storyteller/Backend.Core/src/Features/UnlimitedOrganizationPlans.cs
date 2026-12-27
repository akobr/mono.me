namespace _42.Platform.Storyteller.Features;

// No plans at all: for the tools next to the API and wherever no store of the plans is registered.
public sealed class UnlimitedOrganizationPlans : IOrganizationPlans
{
    public static UnlimitedOrganizationPlans Instance { get; } = new();

    public ValueTask<OrganizationPlan> GetAsync(string organization, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(OrganizationPlan.Unlimited(organization));
    }

    public ValueTask<OrganizationPlan> GetForNewAsync(string organization, string feature, CancellationToken cancellationToken = default)
    {
        return GetAsync(organization, cancellationToken);
    }
}
