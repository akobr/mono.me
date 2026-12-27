namespace _42.Platform.Storyteller.Features;

public enum PlanState
{
    // No plan decides here: a deployment without plans, or the operator's own organization. Every feature is included.
    None = 0,

    // The documents were read, and they decide.
    Current,

    // A document can't be read or has a mistake: what the organization had last decides.
    LastKnown,

    // The same, and nothing is known about the organization: something new follows the free plan of its type, and what
    // exists goes on.
    Unknown,
}

// The plan of one organization at one moment, with its add-ons. Immutable: one decision reads one of them.
public sealed class OrganizationPlan
{
    private readonly Dictionary<string, PlanFeature> _features;

    // evaluatedAt: the moment the answer is for.
    public OrganizationPlan(string organization, PlanState state, DateTimeOffset evaluatedAt, IEnumerable<PlanFeature> features)
    {
        Organization = organization;
        State = state;
        EvaluatedAt = evaluatedAt;
        _features = features.ToDictionary(feature => feature.Name, StringComparer.Ordinal);
    }

    public string Organization { get; }

    public PlanState State { get; }

    public DateTimeOffset EvaluatedAt { get; }

    // The name and the title of the plan; null with the state None.
    public string? Name { get; init; }

    public string? Title { get; init; }

    // When the plan ends; null without an end.
    public DateTimeOffset? ExpiresAt { get; init; }

    // A document assigns the plan or an add-on, also one that is over; without it the organization has the free plan.
    public bool IsAssigned { get; init; }

    // The features that a plan decides, in the order of PlatformFeatures.
    public IReadOnlyCollection<PlanFeature> Features => _features.Values;

    public static OrganizationPlan Unlimited(string organization)
    {
        return new OrganizationPlan(
            organization,
            PlanState.None,
            default,
            PlatformFeatures.DecidedByPlan.Select(feature => new PlanFeature(feature, IsIncluded: true)));
    }

    // Null for a feature that no plan decides, which every organization has.
    public PlanFeature? Find(string? feature)
    {
        return feature is not null && _features.TryGetValue(feature, out var found) ? found : null;
    }

    // Whether something new that needs the feature can be created.
    public bool Includes(string? feature)
    {
        return Find(feature)?.IsIncluded ?? true;
    }
}

// One feature of an organization. IsAddOn: it comes, or could come, from an add-on and not from the plan itself.
// ExpiresAt: when it ends, for an included one with an end. WorksUntil: how long the machines that need it go on, for one
// that isn't included; null when nobody knows when it ended, and then they go on.
public sealed record PlanFeature(
    string Name,
    bool IsIncluded,
    bool IsAddOn = false,
    DateTimeOffset? ExpiresAt = null,
    DateTimeOffset? WorksUntil = null);
