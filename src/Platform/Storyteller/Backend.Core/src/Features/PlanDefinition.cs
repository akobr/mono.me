namespace _42.Platform.Storyteller.Features;

// One plan: for which type of an organization it is, what it includes, and what can be added to it. Only an add-on that
// an organization has counts; the ones of a plan say what is on offer.
public sealed record PlanDefinition(
    string Name,
    string Title,
    string OrganizationType,
    bool IsFree,
    IReadOnlyList<string> Included,
    IReadOnlyList<string> AddOns);
