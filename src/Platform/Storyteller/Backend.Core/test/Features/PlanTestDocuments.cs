using System.Text.Json;
using _42.Platform.Storyteller.Features;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Features;

internal static class PlanTestDocuments
{
    // The plans of the issue, as the data set "plans" seeds them.
    public const string Definitions = """
        {
          "Plans": {
            "PersonalFree": { "Title": "Free", "OrganizationType": "Personal", "IsFree": true, "Features": { "FederatedMachines": "Included" } },
            "PersonalPlus": { "Title": "Plus", "OrganizationType": "Personal", "Features": { "FederatedMachines": "Included", "Certificates": "Included", "Byok": "Included", "ExternalStores": "AddOn" } },
            "CommercialFree": { "Title": "Free", "OrganizationType": "Commercial", "IsFree": true, "Features": {} },
            "CommercialStarter": { "Title": "Starter", "OrganizationType": "Commercial", "Features": { "FederatedMachines": "Included" } },
            "CommercialBusiness": { "Title": "Business", "OrganizationType": "Commercial", "Features": { "FederatedMachines": "Included", "Certificates": "Included", "Byok": "Included", "Hyok": "Included", "Hsm": "AddOn", "Sso": "AddOn", "ExternalStores": "AddOn" } }
          }
        }
        """;

    public static JsonElement Read(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    public static PlanCatalog Catalog(DateTimeOffset? modifiedAt = null) => PlanCatalog.Parse(Read(Definitions), modifiedAt);

    public static string SubscriptionText(string? plan, DateTimeOffset? expiresAt = null, params (string Name, DateTimeOffset? ExpiresAt)[] addOns)
    {
        return JsonSerializer.Serialize(new
        {
            Subscription = new
            {
                Plan = plan,
                ExpiresAt = expiresAt,
                AddOns = addOns.ToDictionary(addOn => addOn.Name, addOn => new { addOn.ExpiresAt }),
            },
        });
    }

    public static PlanSubscription Subscription(string? plan, DateTimeOffset? modifiedAt = null, DateTimeOffset? expiresAt = null, params (string Name, DateTimeOffset? ExpiresAt)[] addOns)
    {
        return PlanSubscription.Parse(Read(SubscriptionText(plan, expiresAt, addOns)), modifiedAt);
    }
}
