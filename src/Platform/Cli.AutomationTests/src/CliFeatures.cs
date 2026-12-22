using _42.Testing.UI.Automation.Runtime.Users;

namespace _42.Platform.Cli.AutomationTests;

// The names of Target:Features, which [RequiresFeature("<name>")] asks for (mode X of the catalogue).
public static class CliFeatures
{
    // A customer key in an Azure Key Vault (BYOK): KeyValues:ByokKeyUri and KeyValues:ByokTenantId (KeyValueSettings).
    public const string Byok = "Byok";

    // The platform's BYOK application on the API (KeyValues:Protection:Byok of the deployment, or the Key Vault emulator
    // of the Aspire host), without a customer key: what kv policy byok-setup prints and what byok-verify verifies a
    // customer key with; without it the API answers both with 501 ProtectionNotConfigured. Byok implies it
    // (CliTarget.HasFeature).
    public const string ByokApplication = "ByokApplication";

    // HSM-backed keys.
    public const string Hsm = "Hsm";

    // An unregistered pool user whose account the run may create (account register).
    public const string Registration = "Registration";

    // A pool user in two WorkOS organizations.
    public const string MultiOrganization = "MultiOrganization";

    public static IReadOnlyList<string> All { get; } = [Byok, ByokApplication, Hsm, Registration, MultiOrganization];

    // The features a pool user stands for: the target marks that user with the feature's name among its Roles in
    // Users:Pool (e.g. { "Email": "…", "Roles": [ "Reader", "Registration" ] }). A [RequiresFeature] test of such a feature
    // leases that user (CliTest.FeatureUser), and no other test ever leases it (WithoutFeatureUsers).
    public static IReadOnlyList<string> OfUsers { get; } = [Registration, MultiOrganization];

    // The requirement, and the user stands for no feature (OfUsers) but one the requirement asks for itself
    // (CliTest.FeatureUser): what every lease of the suite goes through, a shared fixture's too.
    public static UserRequirement WithoutFeatureUsers(UserRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        return requirement.Except([.. OfUsers.Where(feature => !requirement.Roles.Contains(feature, StringComparer.OrdinalIgnoreCase))]);
    }
}
