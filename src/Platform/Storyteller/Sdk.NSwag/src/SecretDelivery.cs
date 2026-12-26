using System;
using System.Collections.Generic;
using System.Linq;

namespace _42.Platform.Storyteller.Sdk;

// "Only these machines get secrets" of the key/value policy, for clients that show it: the machines a project chose
// (KeyValuePolicy.SecretDeliveryKinds) and which credential kinds of machines they stand for. The API decides; this only
// explains. A credential kind is given by its name, because the generated code has one enum of the kinds per model.
public static class SecretDelivery
{
    private static readonly string[] CertificateMachines = [nameof(MachineCredentialKind.Certificate), nameof(MachineCredentialKind.CertificateAndApiKey)];
    private static readonly string[] FederatedMachines = [nameof(MachineCredentialKind.Federated)];

    // The chosen machines; empty: every machine whose scopes allow it. An API from before SecretDeliveryKinds answers only
    // RequireMtlsForSecretDelivery, which then means the machines with a certificate.
    public static IReadOnlyList<SecretDeliveryKinds> Of(KeyValuePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (policy.SecretDeliveryKinds is { } kinds)
        {
            return [.. kinds];
        }

        return policy.RequireMtlsForSecretDelivery ? [SecretDeliveryKinds.Certificate] : [];
    }

    // Whether an update that chose machines stored nothing, by the policy it answered. An API from before SecretDeliveryKinds
    // stores no choice that equals its own default, the machines with a certificate, while the project has no stored policy;
    // after an upgrade of the API such a project gives its secrets to every machine.
    public static bool IsNotStored(KeyValuePolicy updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        return updated.SecretDeliveryKinds is null && updated.Version == 0;
    }

    // The names of the credential kinds whose machines a choice stands for.
    public static IReadOnlyList<string> CredentialKindsOf(SecretDeliveryKinds kind)
    {
        return kind switch
        {
            SecretDeliveryKinds.Certificate => CertificateMachines,
            SecretDeliveryKinds.Federated => FederatedMachines,
            _ => [],
        };
    }

    // Whether a machine of the credential kind gets secrets, as far as the policy decides: it needs a Secrets scope too.
    public static bool Accepts(IReadOnlyCollection<SecretDeliveryKinds> kinds, string credentialKind)
    {
        ArgumentNullException.ThrowIfNull(kinds);

        return kinds.Count < 1 || kinds.Any(kind => CredentialKindsOf(kind).Contains(credentialKind, StringComparer.Ordinal));
    }

    // The choices that none of the given credential kinds serves: no machine of the project can get secrets through them.
    public static IReadOnlyList<SecretDeliveryKinds> WithoutCredentialKind(IReadOnlyCollection<SecretDeliveryKinds> kinds, IEnumerable<string> credentialKinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentNullException.ThrowIfNull(credentialKinds);

        var enabled = credentialKinds.ToHashSet(StringComparer.Ordinal);
        return [.. kinds.Where(kind => !CredentialKindsOf(kind).Any(enabled.Contains))];
    }

    // The machines in words, as the API's messages name them.
    public static string Describe(IReadOnlyCollection<SecretDeliveryKinds> kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);

        return kinds.Count < 1
            ? "every machine whose scopes allow it"
            : string.Join(" and ", kinds.Distinct().Order().Select(Describe));
    }

    public static string Describe(SecretDeliveryKinds kind)
    {
        return kind switch
        {
            SecretDeliveryKinds.Certificate => "machines with a certificate",
            SecretDeliveryKinds.Federated => "federated machines",
            _ => kind.ToString(),
        };
    }
}
