using System.Text.Json;

namespace _42.Platform.Storyteller.Features;

// What the operator assigned to an organization: the member Subscription of the configuration of
// usg.{organization}.storyteller.
//
//   { "Subscription": { "Plan": "CommercialBusiness", "ExpiresAt": "2027-12-31T00:00:00Z",
//       "AddOns": { "Hsm": { "ExpiresAt": "2027-03-01T00:00:00Z" } } } }
//
// Plan: null for add-ons on top of the free plan. ExpiresAt: null without an end.
public sealed record PlanSubscription(
    string? Plan,
    DateTimeOffset? ExpiresAt,
    IReadOnlyDictionary<string, DateTimeOffset?> AddOns,
    DateTimeOffset? ModifiedAt)
{
    public const string MemberName = "Subscription";

    public static PlanSubscription None { get; } = new(null, null, new Dictionary<string, DateTimeOffset?>(), null);

    // What was ignored: add-ons that this version of the API doesn't know.
    public IReadOnlyList<string> Problems { get; init; } = [];

    // A document without the member assigns nothing, but the time it was saved still says when the plan went away.
    // FormatException says what is wrong, and the last known plan decides.
    public static PlanSubscription Parse(JsonElement content, DateTimeOffset? modifiedAt)
    {
        if (!PlanJson.TryGet(content, MemberName, path: null, out var subscription))
        {
            return None with { ModifiedAt = modifiedAt };
        }

        if (subscription.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException($"{MemberName} must be an object.");
        }

        var addOns = new Dictionary<string, DateTimeOffset?>(StringComparer.Ordinal);
        var problems = new List<string>();

        if (PlanJson.TryGet(subscription, nameof(AddOns), MemberName, out var entries))
        {
            if (entries.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException($"{MemberName}.{nameof(AddOns)} must be an object by the names of the features.");
            }

            foreach (var entry in entries.EnumerateObject())
            {
                var path = $"{MemberName}.{nameof(AddOns)}.{entry.Name}";

                if (entry.Value.ValueKind != JsonValueKind.Object)
                {
                    throw new FormatException($"{path} must be an object, with an {nameof(ExpiresAt)} or empty.");
                }

                var expiresAt = PlanJson.GetTime(entry.Value, nameof(ExpiresAt), path);

                if (PlatformFeatures.FindDecidedByPlan(entry.Name) is not { } known)
                {
                    problems.Add($"{path} is no feature that a plan decides, so it is ignored.");
                }
                else if (!addOns.TryAdd(known, expiresAt))
                {
                    throw PlanJson.GivenTwice($"{MemberName}.{nameof(AddOns)}.{known}");
                }
            }
        }

        return new PlanSubscription(
            PlanJson.GetText(subscription, nameof(Plan), MemberName),
            PlanJson.GetTime(subscription, nameof(ExpiresAt), MemberName),
            addOns,
            modifiedAt)
        {
            Problems = problems,
        };
    }
}
