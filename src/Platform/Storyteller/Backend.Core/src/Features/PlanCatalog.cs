using System.Text.Json;

namespace _42.Platform.Storyteller.Features;

// The plans that exist: the member Plans of the configuration of rst.storyteller.
//
//   { "Plans": { "CommercialStarter": { "Title": "Starter", "OrganizationType": "Commercial", "IsFree": false,
//       "Features": { "FederatedMachines": "Included", "Hsm": "AddOn" } } } }
public sealed class PlanCatalog
{
    public const string MemberName = "Plans";

    public const string Included = "Included";

    public const string AddOn = "AddOn";

    private readonly Dictionary<string, PlanDefinition> _plans;

    public PlanCatalog(IEnumerable<PlanDefinition> plans, DateTimeOffset? modifiedAt = null, IReadOnlyList<string>? problems = null)
    {
        _plans = plans.ToDictionary(plan => plan.Name, StringComparer.OrdinalIgnoreCase);
        ModifiedAt = modifiedAt;
        Problems = problems ?? [];
    }

    // What decides while the definitions can't be read, and for a type without a free plan of its own.
    public static PlanCatalog BuiltIn { get; } = new(
    [
        new PlanDefinition("PersonalFree", "Free", OrganizationTypes.Personal, IsFree: true, Included: [PlatformFeatures.FederatedMachines], AddOns: []),
        new PlanDefinition("CommercialFree", "Free", OrganizationTypes.Commercial, IsFree: true, Included: [], AddOns: []),
    ]);

    // When the definitions were saved last.
    public DateTimeOffset? ModifiedAt { get; }

    // What was ignored: features that this version of the API doesn't know.
    public IReadOnlyList<string> Problems { get; }

    public IReadOnlyCollection<PlanDefinition> Plans => _plans.Values;

    public PlanDefinition? Find(string? name)
    {
        return name is not null && _plans.TryGetValue(name, out var plan) ? plan : null;
    }

    public PlanDefinition FreeOf(string organizationType)
    {
        return _plans.Values.FirstOrDefault(plan => plan.IsFree && plan.OrganizationType == organizationType)
            ?? BuiltIn._plans.Values.First(plan => plan.OrganizationType == organizationType);
    }

    // Strict, unlike the section Availability: a definition that says something else than its author meant would take
    // features away from everybody on the plan. FormatException says what is wrong, and the last known plans decide.
    public static PlanCatalog Parse(JsonElement content, DateTimeOffset? modifiedAt)
    {
        if (!PlanJson.TryGet(content, MemberName, path: null, out var definitions) || definitions.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException($"There is no object {MemberName}.");
        }

        var plans = new List<PlanDefinition>();
        var problems = new List<string>();

        foreach (var definition in definitions.EnumerateObject())
        {
            plans.Add(ParsePlan(definition.Name, definition.Value, problems));
        }

        if (plans.GroupBy(plan => plan.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1) is { } same)
        {
            throw new FormatException($"The plan {same.Key} is defined more than once.");
        }

        if (plans.Where(plan => plan.IsFree).GroupBy(plan => plan.OrganizationType).FirstOrDefault(group => group.Count() > 1) is { } free)
        {
            throw new FormatException($"More than one plan is the free one of the type {free.Key}: {string.Join(", ", free.Select(plan => plan.Name))}.");
        }

        return new PlanCatalog(plans, modifiedAt, problems);
    }

    private static PlanDefinition ParsePlan(string name, JsonElement content, List<string> problems)
    {
        var path = $"{MemberName}.{name}";

        if (string.IsNullOrWhiteSpace(name) || content.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException($"{path} is no definition of a plan.");
        }

        var type = PlanJson.GetText(content, nameof(PlanDefinition.OrganizationType), path);

        if (type is not (OrganizationTypes.Personal or OrganizationTypes.Commercial))
        {
            throw new FormatException($"{path}.{nameof(PlanDefinition.OrganizationType)} must be {OrganizationTypes.Personal} or {OrganizationTypes.Commercial}.");
        }

        var included = new List<string>();
        var addOns = new List<string>();

        if (PlanJson.TryGet(content, "Features", path, out var features))
        {
            if (features.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException($"{path}.Features must be an object by the names of the features.");
            }

            foreach (var feature in features.EnumerateObject())
            {
                var list = feature.Value.ValueKind != JsonValueKind.String ? null : feature.Value.GetString() switch
                {
                    Included => included,
                    AddOn => addOns,
                    _ => null,
                };

                if (list is null)
                {
                    throw new FormatException($"{path}.Features.{feature.Name} must be {Included} or {AddOn}; a feature that the plan doesn't have is left out.");
                }

                if (PlatformFeatures.FindDecidedByPlan(feature.Name) is not { } known)
                {
                    problems.Add($"{path}.Features.{feature.Name} is no feature that a plan decides, so it is ignored.");
                    continue;
                }

                if (included.Contains(known) || addOns.Contains(known))
                {
                    throw PlanJson.GivenTwice($"{path}.Features.{known}");
                }

                list.Add(known);
            }
        }

        return new PlanDefinition(
            name,
            PlanJson.GetText(content, nameof(PlanDefinition.Title), path) ?? name,
            type,
            PlanJson.GetBoolean(content, nameof(PlanDefinition.IsFree), path) ?? false,
            included,
            addOns);
    }
}
