using _42.Platform.Storyteller.KeyValues;

namespace _42.Platform.Storyteller.Features;

// The features that a deployment can turn off or a plan can leave out, by the names the plans, the API and its clients
// use. Existing values never change: they are stored in the definitions of the plans and on the organizations.
public static class PlatformFeatures
{
    public const string ApiKeys = "ApiKeys";
    public const string ClientCredentials = "ClientCredentials";
    public const string FederatedMachines = "FederatedMachines";
    public const string Certificates = "Certificates";
    public const string Hsm = "Hsm";
    public const string Byok = "Byok";
    public const string Hyok = "Hyok";

    // Neither exists yet: they have a place in the plans, and no deployment offers them.
    public const string ExternalStores = "ExternalStores";
    public const string Sso = "Sso";

    public static IReadOnlyList<string> All { get; } =
        [ApiKeys, ClientCredentials, FederatedMachines, Certificates, Hsm, Byok, Hyok, ExternalStores, Sso];

    // What a plan decides. API keys are in every plan, and client credentials are only a matter of the deployment.
    public static IReadOnlyList<string> DecidedByPlan { get; } =
        [FederatedMachines, Certificates, Hsm, Byok, Hyok, ExternalStores, Sso];

    public static bool IsDecidedByPlan(string feature)
    {
        return DecidedByPlan.Contains(feature, StringComparer.Ordinal);
    }

    // The features whose end the existing machines outlive for a time.
    public static bool IsOfMachines(string feature)
    {
        return feature is FederatedMachines or Certificates;
    }

    // The name as written in DecidedByPlan, whatever its case; null for anything else.
    public static string? FindDecidedByPlan(string? feature)
    {
        return DecidedByPlan.FirstOrDefault(known => string.Equals(known, feature, StringComparison.OrdinalIgnoreCase));
    }

    public static string Of(MachineCredentialKind kind)
    {
        return kind switch
        {
            MachineCredentialKind.Federated => FederatedMachines,
            MachineCredentialKind.Certificate or MachineCredentialKind.CertificateAndApiKey => Certificates,
            MachineCredentialKind.ClientCredentials => ClientCredentials,
            _ => ApiKeys,
        };
    }

    // Null for Public and Standard, which every deployment and every plan has.
    public static string? Of(KeyValueProtection protection)
    {
        return protection switch
        {
            KeyValueProtection.Hsm => Hsm,
            KeyValueProtection.Byok => Byok,
            KeyValueProtection.Hyok => Hyok,
            _ => null,
        };
    }
}
