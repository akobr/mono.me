namespace _42.Platform.Storyteller.Api.V1.Models;

// What an organization can use here: what the deployment offers, narrowed by the plan of the organization and its
// add-ons. The settings of a project narrow it further. Names and states are texts, so a later value breaks no client.
public sealed record class OrganizationFeatures
{
    public required string Organization { get; init; }

    // Personal or Commercial (OrganizationTypes).
    public required string Type { get; init; }

    public required OrganizationPlanState Plan { get; init; }

    // Every feature by its name (PlatformFeatures).
    public required IReadOnlyList<FeatureState> Features { get; init; }

    // The same by machine credential kind and by secret level, for the clients that choose one of them.
    public required IReadOnlyList<FeatureState> MachineCredentialKinds { get; init; }

    public required IReadOnlyList<FeatureState> SecretProtections { get; init; }
}

public sealed record class OrganizationPlanState
{
    // None: no plan decides here. Current: as assigned. LastKnown: the plan can't be read now, so the last known one
    // decides. Unknown: neither is known, so new things follow the free plan and existing ones go on.
    public required string State { get; init; }

    public string? Name { get; init; }

    public string? Title { get; init; }

    // When the plan ends; null without an end.
    public DateTimeOffset? ExpiresAt { get; init; }
}

public sealed record class FeatureState
{
    public required string Name { get; init; }

    // Available, NotOffered (this deployment doesn't have it) or NotInPlan (the plan of the organization doesn't include
    // it, and there is no add-on for it).
    public required string State { get; init; }

    // Available: it comes from an add-on and not from the plan. NotInPlan: it can be added to the plan.
    public bool IsAddOn { get; init; }

    // When it ends, for an available one with an end.
    public DateTimeOffset? ExpiresAt { get; init; }

    // Until when the existing machines of the kind work, for a machine feature that isn't in the plan; null when they go
    // on because the plan is unknown.
    public DateTimeOffset? WorksUntil { get; init; }
}
