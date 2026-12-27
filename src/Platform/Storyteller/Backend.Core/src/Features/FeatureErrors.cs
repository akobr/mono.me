using _42.Platform.Storyteller.KeyValues;

namespace _42.Platform.Storyteller.Features;

// The refusals of a feature that exists but can't be used here. A 409, not a 501 or a 403: the clients read a 501 as a
// failure of the API and a 403 as a missing role, and neither is the case.
public static class FeatureErrors
{
    public static ConflictException NotOffered(MachineCredentialKind kind)
    {
        return new ConflictException(
            $"This deployment doesn't offer {Describe(kind)} ({kind}).",
            ErrorCodes.FeatureNotOffered);
    }

    public static ConflictException NotOffered(KeyValueProtection protection)
    {
        return new ConflictException(
            $"This deployment doesn't offer the protection level '{protection}' now. The stored values are kept, but none can be read or written.",
            ErrorCodes.FeatureNotOffered);
    }

    public static string Describe(MachineCredentialKind kind)
    {
        return kind switch
        {
            MachineCredentialKind.ApiKey => "machines with an API key",
            MachineCredentialKind.Certificate => "machines with a certificate",
            MachineCredentialKind.CertificateAndApiKey => "machines with a certificate and an API key",
            MachineCredentialKind.ClientCredentials => "machines with client credentials",
            MachineCredentialKind.Federated => "federated machines",
            _ => "this machine credential kind",
        };
    }
}
