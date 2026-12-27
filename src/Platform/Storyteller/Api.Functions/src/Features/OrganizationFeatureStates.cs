using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Federation;
using _42.Platform.Storyteller.Api.V1.Models;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Protection;

namespace _42.Platform.Storyteller.Api.Features;

// The state of every feature for one organization, by the same two questions that the writes ask: whether the deployment
// offers it (and has what it needs for it), and whether the plan includes it.
public sealed class OrganizationFeatureStates
{
    public const string Available = "Available";
    public const string NotOffered = "NotOffered";
    public const string NotInPlan = "NotInPlan";

    private static readonly MachineCredentialKind[] Kinds = Enum.GetValues<MachineCredentialKind>();
    private static readonly KeyValueProtection[] SecretLevels = Enum.GetValues<KeyValueProtection>().Where(level => level.IsSecret()).ToArray();

    private readonly IDeploymentAvailability _availability;
    private readonly IOrganizationPlans _plans;
    private readonly IEnumerable<IKeyEncryptionProvider> _providers;
    private readonly bool _hasIdentityProvider;
    private readonly bool _hasFederation;

    public OrganizationFeatureStates(
        IDeploymentAvailability availability,
        IOrganizationPlans plans,
        IEnumerable<IKeyEncryptionProvider> providers,
        IIdentityProviderMachineAccessService? identityProvider = null,
        IFederatedMachineAccessService? federation = null)
    {
        _availability = availability;
        _plans = plans;
        _providers = providers;
        _hasIdentityProvider = identityProvider is not null;
        _hasFederation = federation is not null;
    }

    public async Task<OrganizationFeatures> GetAsync(string organization, string type, CancellationToken cancellationToken = default)
    {
        var offered = await _availability.GetForAsync(Kinds, cancellationToken);

        foreach (var level in SecretLevels)
        {
            offered = await _availability.GetForAsync(level, cancellationToken);
        }

        var plan = await _plans.GetAsync(organization, type, cancellationToken);
        var kinds = Kinds.Where(kind => IsOffered(offered, kind)).ToHashSet();
        var levels = SecretLevels.Where(level => IsOffered(offered, level)).ToHashSet();
        var features = kinds.Select(PlatformFeatures.Of).Concat(levels.Select(PlatformFeatures.Of)).OfType<string>().ToHashSet(StringComparer.Ordinal);

        return new OrganizationFeatures
        {
            Organization = organization,
            Type = type,
            Plan = new OrganizationPlanState
            {
                State = plan.State.ToString(),
                Name = plan.Name,
                Title = plan.Title,
                ExpiresAt = plan.ExpiresAt,
            },
            Features = PlatformFeatures.All.Select(feature => ToState(feature, feature, features.Contains(feature), plan)).ToList(),
            MachineCredentialKinds = Kinds.Select(kind => ToState(kind.ToString(), PlatformFeatures.Of(kind), kinds.Contains(kind), plan)).ToList(),
            SecretProtections = SecretLevels.Select(level => ToState(level.ToString(), PlatformFeatures.Of(level), levels.Contains(level), plan)).ToList(),
        };
    }

    private static FeatureState ToState(string name, string? feature, bool isOffered, OrganizationPlan plan)
    {
        if (!isOffered)
        {
            return new FeatureState { Name = name, State = NotOffered };
        }

        return plan.Find(feature) switch
        {
            null => new FeatureState { Name = name, State = Available },
            { IsIncluded: true } included => new FeatureState { Name = name, State = Available, IsAddOn = included.IsAddOn, ExpiresAt = included.ExpiresAt },
            var missing => new FeatureState
            {
                Name = name,
                State = NotInPlan,
                IsAddOn = missing.IsAddOn,

                // Existing secrets go on without an end, so only the machines have a last day.
                WorksUntil = PlatformFeatures.IsOfMachines(missing.Name) ? missing.WorksUntil : null,
            },
        };
    }

    // A deployment that has nothing to issue the credentials of a kind with doesn't offer it either.
    private bool IsOffered(DeploymentAvailability offered, MachineCredentialKind kind)
    {
        return offered.IsOffered(kind) && kind switch
        {
            MachineCredentialKind.ClientCredentials => _hasIdentityProvider,
            MachineCredentialKind.Federated => _hasFederation,
            _ => true,
        };
    }

    // The client encrypts a Hyok value, so the API needs no provider for it.
    private bool IsOffered(DeploymentAvailability offered, KeyValueProtection level)
    {
        return offered.IsOffered(level) && (level == KeyValueProtection.Hyok || _providers.Any(provider => provider.Protection == level));
    }
}
