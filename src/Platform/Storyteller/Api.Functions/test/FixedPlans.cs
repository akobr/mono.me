using _42.Platform.Storyteller.Features;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The plan of every organization, set by the test: everything until a feature is taken out of it.
internal sealed class FixedPlans : IOrganizationPlans
{
    public static readonly DateTimeOffset Now = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly Dictionary<string, PlanFeature> _features = PlatformFeatures.DecidedByPlan
        .ToDictionary(name => name, name => new PlanFeature(name, IsIncluded: true), StringComparer.Ordinal);

    public PlanState State { get; init; } = PlanState.Current;

    public string? Name { get; init; } = "CommercialFree";

    public string? Title { get; init; } = "Commercial Free";

    public DateTimeOffset? ExpiresAt { get; init; }

    // The features asked for something new.
    public List<(string Organization, string Feature)> AskedForNew { get; } = [];

    public FixedPlans With(PlanFeature feature)
    {
        _features[feature.Name] = feature;
        return this;
    }

    public FixedPlans Without(string feature, DateTimeOffset? worksUntil = null)
    {
        return With(new PlanFeature(feature, IsIncluded: false, WorksUntil: worksUntil));
    }

    public ValueTask<OrganizationPlan> GetAsync(string organization, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(new OrganizationPlan(organization, State, Now, _features.Values) { Name = Name, Title = Title, ExpiresAt = ExpiresAt });
    }

    public ValueTask<OrganizationPlan> GetForNewAsync(string organization, string feature, CancellationToken cancellationToken = default)
    {
        AskedForNew.Add((organization, feature));
        return GetAsync(organization, cancellationToken);
    }
}
