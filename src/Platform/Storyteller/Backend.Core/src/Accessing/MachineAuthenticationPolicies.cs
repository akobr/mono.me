namespace _42.Platform.Storyteller.Accessing;

// A project enables a set of machine credential kinds; each machine uses one of them.
// A policy stored before that (only CredentialKind) enables just its one kind.
public static class MachineAuthenticationPolicies
{
    // The policy a project applies: the enabled kinds (distinct, in enum order, without the kinds the deployment turns
    // off), an enabled default kind and the default certificate lifetime within the deployment's bounds. A project that
    // asked for no kind gets the deployment's default. One whose kinds are all turned off gets none, and no default kind:
    // another kind would let in machines that nobody allowed, such as old API keys in a project of certificates.
    public static MachineAuthenticationPolicy Resolve(MachineAuthenticationPolicy? stored, MachineAuthenticationOptions options)
    {
        var requested = GetEnabledKinds(stored, options);
        var enabled = Order(requested.Where(kind => Enum.IsDefined(kind) && !options.IsTurnedOff(kind)));
        MachineCredentialKind? defaultKind = enabled.Count < 1 ? null
            : stored?.CredentialKind is { } kind && enabled.Contains(kind) ? kind
            : requested.First(enabled.Contains);

        return new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = enabled,
            CredentialKind = defaultKind,
            TurnedOffCredentialKinds = GetTurnedOffKinds(stored, options) is { Count: > 0 } turnedOff ? turnedOff : null,
            CertificateLifetimeDays = Math.Clamp(
                stored?.CertificateLifetimeDays ?? options.CertificateLifetimeDays,
                options.MinCertificateLifetimeDays,
                options.MaxCertificateLifetimeDays),
        };
    }

    public static async Task<MachineAuthenticationPolicy> GetEffectiveAsync(
        this IMachineAuthenticationPolicyStore store,
        string organization,
        string project,
        MachineAuthenticationOptions options)
    {
        var stored = await store.GetAsync(organization, project);
        return Resolve(stored, options);
    }

    // Null when the policy is well formed, else why not. Whether the deployment offers its kinds is another question
    // (FindNotOffered).
    public static string? Validate(MachineAuthenticationPolicy? requested, MachineAuthenticationOptions options)
    {
        if (requested is null)
        {
            return "The machine authentication policy is missing.";
        }

        var kinds = GetRequestedKinds(requested);

        if (kinds.Count < 1)
        {
            return "Enable at least one machine credential kind.";
        }

        var unknown = kinds.Where(kind => !Enum.IsDefined(kind)).ToList();

        if (unknown.Count > 0)
        {
            return $"The machine credential kind {unknown[0]:D} doesn't exist.";
        }

        if (requested.CredentialKind is { } defaultKind && !kinds.Contains(defaultKind))
        {
            return $"The default credential kind {defaultKind} is not one of the enabled kinds.";
        }

        if (requested.CertificateLifetimeDays is { } days
            && (days < options.MinCertificateLifetimeDays || days > options.MaxCertificateLifetimeDays))
        {
            return $"The certificate lifetime must be between {options.MinCertificateLifetimeDays} and {options.MaxCertificateLifetimeDays} days.";
        }

        return null;
    }

    // A valid requested policy as it is stored: the kinds distinct and in enum order, the default filled in.
    // The lifetime stays null when not given, so the project follows the deployment default.
    public static MachineAuthenticationPolicy Normalize(MachineAuthenticationPolicy requested)
    {
        var kinds = GetRequestedKinds(requested);

        return requested with
        {
            EnabledCredentialKinds = Order(kinds),
            CredentialKind = requested.CredentialKind ?? kinds[0],
            TurnedOffCredentialKinds = null,
        };
    }

    // The first kind of the policy that the deployment turned off and the project doesn't have: it can't be enabled now.
    // One the project has already may be named, since a client sends back what it read.
    public static MachineCredentialKind? FindNotOffered(MachineAuthenticationPolicy requested, MachineAuthenticationPolicy? stored, MachineAuthenticationOptions options)
    {
        var kept = GetRequestedKinds(stored);
        var refused = GetRequestedKinds(requested).Where(kind => options.IsTurnedOff(kind) && !kept.Contains(kind)).ToList();
        return refused.Count > 0 ? refused[0] : null;
    }

    // The kinds of the project that a save keeps whatever it enables: the ones that are turned off now, and the ones that the
    // client read as turned off and sends back, because the deployment may offer them again since that read. No client can
    // see either of them as enabled, so without this the next save of any setting would drop them.
    public static IReadOnlyList<MachineCredentialKind> GetKeptKinds(MachineAuthenticationPolicy requested, MachineAuthenticationPolicy? stored, MachineAuthenticationOptions options)
    {
        var read = requested.TurnedOffCredentialKinds ?? [];
        return Order(GetRequestedKinds(stored).Where(kind => options.IsTurnedOff(kind) || read.Contains(kind)));
    }

    public static MachineAuthenticationPolicy Keep(this MachineAuthenticationPolicy normalized, IReadOnlyList<MachineCredentialKind> kept)
    {
        return kept.Count < 1
            ? normalized
            : normalized with { EnabledCredentialKinds = Order(GetRequestedKinds(normalized).Concat(kept)) };
    }

    // The kinds a project enabled that the deployment has turned off, in enum order.
    public static IReadOnlyList<MachineCredentialKind> GetTurnedOffKinds(MachineAuthenticationPolicy? stored, MachineAuthenticationOptions options)
    {
        return Order(GetRequestedKinds(stored).Where(options.IsTurnedOff));
    }

    // The kinds a project asks for: the stored ones, or the deployment's default kind when it stored none.
    public static IReadOnlyList<MachineCredentialKind> GetEnabledKinds(MachineAuthenticationPolicy? stored, MachineAuthenticationOptions options)
    {
        var kinds = GetRequestedKinds(stored);
        return kinds.Count < 1 ? [options.DefaultCredentialKind] : kinds;
    }

    // Null when the deployment's settings are consistent, else why not: the kinds it turns off must exist, and the
    // default kind, which a project without a policy enables, must not be one of them.
    public static string? ValidateOptions(MachineAuthenticationOptions options)
    {
        var unknown = options.DisabledCredentialKinds.Where(kind => !Enum.IsDefined(kind)).ToList();

        if (unknown.Count > 0)
        {
            return $"MachineAuth:DisabledCredentialKinds names {unknown[0]:D}, which is not a machine credential kind.";
        }

        if (options.IsTurnedOff(options.DefaultCredentialKind))
        {
            return $"MachineAuth:DefaultCredentialKind {options.DefaultCredentialKind} is turned off by MachineAuth:DisabledCredentialKinds.";
        }

        return null;
    }

    public static bool IsTurnedOff(this MachineAuthenticationOptions options, MachineCredentialKind kind)
    {
        return options.DisabledCredentialKinds.Contains(kind);
    }

    // Whether this deployment issues and accepts client certificates at all: at least one of the kinds with a
    // certificate is on. Shared certificates need CertificateAndApiKey.
    public static bool AllowsCertificates(this MachineAuthenticationOptions options)
    {
        return Enum.GetValues<MachineCredentialKind>().Any(kind => kind.IssuesCertificate() && !options.IsTurnedOff(kind));
    }

    public static bool IsEnabled(this MachineAuthenticationPolicy policy, MachineCredentialKind kind)
    {
        return GetRequestedKinds(policy).Contains(kind);
    }

    // A shared certificate is the certificate half of a CertificateAndApiKey login, so it follows that kind:
    // a project issues and accepts shared certificates only while it enables CertificateAndApiKey.
    public static bool AllowsSharedCertificates(this MachineAuthenticationPolicy policy)
    {
        return policy.IsEnabled(MachineCredentialKind.CertificateAndApiKey);
    }

    public static bool IssuesCertificate(this MachineCredentialKind kind)
    {
        return kind is MachineCredentialKind.Certificate or MachineCredentialKind.CertificateAndApiKey;
    }

    // The kinds whose secret is an API key, stored as a hash in the machine document.
    public static bool HasApiKey(this MachineCredentialKind kind)
    {
        return kind is MachineCredentialKind.ApiKey or MachineCredentialKind.CertificateAndApiKey;
    }

    // Whether the presented credentials are what a machine of this kind has to send.
    // ClientCredentials machines send identity provider tokens and Federated machines Storyteller tokens,
    // never an API key or a certificate.
    public static bool IsSatisfiedBy(this MachineCredentialKind kind, bool hasCertificate, bool hasApiKey)
    {
        return kind switch
        {
            MachineCredentialKind.ApiKey => hasApiKey,
            MachineCredentialKind.Certificate => hasCertificate,
            MachineCredentialKind.CertificateAndApiKey => hasCertificate && hasApiKey,
            MachineCredentialKind.Federated => false,
            _ => false,
        };
    }

    private static IReadOnlyList<MachineCredentialKind> GetRequestedKinds(MachineAuthenticationPolicy? policy)
    {
        if (policy?.EnabledCredentialKinds is { Count: > 0 } kinds)
        {
            return kinds.Distinct().ToList();
        }

        return policy?.CredentialKind is { } kind ? [kind] : [];
    }

    private static List<MachineCredentialKind> Order(IEnumerable<MachineCredentialKind> kinds)
    {
        return kinds.Distinct().Order().ToList();
    }
}
