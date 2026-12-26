using _42.Platform.Storyteller.Accessing;

namespace _42.Platform.Storyteller.KeyValues.Policy;

// The rules of "Only these machines get secrets" (KeyValuePolicy.SecretDeliveryKinds), the same for reads and writes.
// Nothing chosen: every machine with the scope. A machine still needs its Secrets scope; this only takes away.
public static class SecretDelivery
{
    private static readonly MachineCredentialKind[] MachineKinds = Enum.GetValues<MachineCredentialKind>();

    // By the credential kind of a machine: who gets secrets, for hints, warnings and the checks of a change.
    public static bool Accepts(IReadOnlyList<SecretDeliveryKind> kinds, MachineCredentialKind machineKind)
    {
        return Accepts(kinds, machineKind.IssuesCertificate(), machineKind is MachineCredentialKind.Federated);
    }

    // By what a request proved: a validated certificate, a validated token of a federated machine.
    public static bool Accepts(IReadOnlyList<SecretDeliveryKind> kinds, bool hasCertificate, bool isFederated)
    {
        return kinds.Count < 1
            || (hasCertificate && kinds.Contains(SecretDeliveryKind.Certificate))
            || (isFederated && kinds.Contains(SecretDeliveryKind.Federated));
    }

    // Whether a change gives secrets to a kind of machine that didn't get them, also when it takes them from another one.
    public static bool Widens(IReadOnlyList<SecretDeliveryKind> before, IReadOnlyList<SecretDeliveryKind> after)
    {
        return MachineKinds.Any(kind => Accepts(after, kind) && !Accepts(before, kind));
    }

    // What an update asks for, distinct and in enum order; null when it says nothing about it. An older client sends only
    // RequireMtlsForSecretDelivery, which it was shown as true for any limit, so its true keeps a limit that is there.
    public static IReadOnlyList<SecretDeliveryKind>? Requested(KeyValuePolicy current, KeyValuePolicyUpdate update)
    {
        if (update.SecretDeliveryKinds is not { } kinds)
        {
            return update.RequireMtlsForSecretDelivery switch
            {
                null => null,
                false => [],
                true => current.SecretDeliveryKinds is { Count: > 0 } limit ? limit : [SecretDeliveryKind.Certificate],
            };
        }

        var unknown = kinds.Where(kind => !Enum.IsDefined(kind)).ToList();

        if (unknown.Count > 0)
        {
            throw new InvalidInputException(
                $"Secrets can't be limited to the machines '{unknown[0]:D}'; the known ones are {string.Join(" and ", Enum.GetNames<SecretDeliveryKind>())}.",
                ErrorCodes.InvalidSecretDelivery);
        }

        if (update.RequireMtlsForSecretDelivery is { } requireMtls && requireMtls != kinds.Count > 0)
        {
            throw new InvalidInputException(
                "SecretDeliveryKinds and RequireMtlsForSecretDelivery contradict each other: RequireMtlsForSecretDelivery is true exactly when SecretDeliveryKinds is not empty. Send SecretDeliveryKinds alone.",
                ErrorCodes.InvalidSecretDelivery);
        }

        return [.. kinds.Distinct().Order()];
    }

    // Per choice whether it can be made now, by the effective machine kinds of the project (MachineAuthenticationPolicies).
    // A choice that was made stays when its machine kinds go away, so secrets never open by themselves.
    public static IReadOnlyList<SecretDeliveryOption> Options(MachineAuthenticationPolicy effective, MachineAuthenticationOptions options)
    {
        return
        [
            .. Enum.GetValues<SecretDeliveryKind>().Select(kind => new SecretDeliveryOption
            {
                Kind = kind,
                Availability = GetAvailability(kind, effective, options),
            }),
        ];
    }

    private static SecretDeliveryAvailability GetAvailability(SecretDeliveryKind kind, MachineAuthenticationPolicy effective, MachineAuthenticationOptions options)
    {
        var offered = MachineKinds
            .Where(machineKind => Accepts([kind], machineKind) && !options.IsTurnedOff(machineKind))
            .ToList();

        return offered.Count < 1 ? SecretDeliveryAvailability.NotOffered
            : offered.Any(effective.IsEnabled) ? SecretDeliveryAvailability.Available
            : SecretDeliveryAvailability.NotEnabledInProject;
    }
}
