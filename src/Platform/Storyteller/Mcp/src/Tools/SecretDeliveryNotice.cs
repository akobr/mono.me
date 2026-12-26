using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Mcp.Tools;

// "Only these machines get secrets" of a project (SecretDeliveryKinds of its key/value policy): what a change means for the
// machines that get no secrets, as a notice next to the result. The API decides; this only explains. What opens the
// secrets again is told as work of the person: an actor that may not reveal secrets can't do it.
public static class SecretDeliveryNotice
{
    public const string PropertyName = "SecretDeliveryNotice";

    private const string ChangeSetting = "changes which machines get secrets, in the admin UI or with sform.";

    // How long the read behind a notice may hold back the result of a change that is already done.
    private static readonly TimeSpan PolicyReadTimeout = TimeSpan.FromSeconds(10);

    // The policy after a change that is already done; null when it can't be read. Whatever goes wrong here, the result of
    // the change has to reach the person: the credentials of a new machine exist nowhere else.
    public static async Task<Sdk.KeyValuePolicy?> TryGetPolicyAsync(Sdk.IKeyValuesApiClient keyValues, string organization, string project, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(PolicyReadTimeout);

        try
        {
            return await keyValues.GetKeyValuePolicyAsync(organization, project, timeout.Token);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // A new machine with a Secrets scope whose credential kind the project leaves out; null when it gets the secrets.
    public static string? ForMachine(Sdk.KeyValuePolicy? policy, Sdk.MachineAccessCredentialKind credentialKind)
    {
        if (policy is null)
        {
            return null;
        }

        var kinds = Sdk.SecretDelivery.Of(policy);

        if (Sdk.SecretDelivery.Accepts(kinds, credentialKind.ToString()))
        {
            return null;
        }

        // Only machines that can be created now: a deployment may not offer certificates.
        var alternatives = kinds
            .Where(kind => AvailabilityOf(policy, kind) == Sdk.SecretDeliveryOptionAvailability.Available)
            .Select(kind => kind == Sdk.SecretDeliveryKinds.Federated ? "a federated machine" : "a machine with a certificate")
            .ToList();

        return $"The machine will not get secrets: this project gives them only to {Sdk.SecretDelivery.Describe(kinds)}, and this one has the credential kind {credentialKind}. "
            + (alternatives.Count < 1 ? "An Administrator " : $"Create {EnumNames.Join(alternatives)} instead, or an Administrator ")
            + ChangeSetting;
    }

    // Chosen machines that no enabled credential kind serves; null when each has one.
    public static string? ForEnabledKinds(Sdk.KeyValuePolicy? policy, IEnumerable<Sdk.MachineCredentialKind>? enabledKinds)
    {
        return policy is null
            ? null
            : ForClosed(policy, Sdk.SecretDelivery.WithoutCredentialKind(Sdk.SecretDelivery.Of(policy), (enabledKinds ?? []).Select(kind => kind.ToString())));
    }

    // The same from what the policy itself says about each choice; an older API says nothing.
    public static string? ForPolicy(Sdk.KeyValuePolicy policy)
    {
        return ForClosed(policy, [.. Sdk.SecretDelivery.Of(policy).Where(kind => AvailabilityOf(policy, kind) is not (null or Sdk.SecretDeliveryOptionAvailability.Available))]);
    }

    // The value with the notice as its last property; the value as it is without one.
    public static object AddTo(object value, string? notice)
    {
        if (notice is null)
        {
            return value;
        }

        var content = (JObject)ToolResults.ToToken(value);
        content.Add(new JProperty(PropertyName, notice));
        return content;
    }

    private static string? ForClosed(Sdk.KeyValuePolicy policy, IReadOnlyList<Sdk.SecretDeliveryKinds> closed)
    {
        if (closed.Count < 1)
        {
            return null;
        }

        var kinds = Sdk.SecretDelivery.Of(policy);

        // What the deployment does not offer can't be enabled, and an older API does not say what it offers.
        var toEnable = closed
            .Where(kind => AvailabilityOf(policy, kind) is not (null or Sdk.SecretDeliveryOptionAvailability.NotOffered))
            .SelectMany(Sdk.SecretDelivery.CredentialKindsOf)
            .ToList();

        return (closed.Count < kinds.Count
                ? $"The secrets stay closed for {Sdk.SecretDelivery.Describe(closed)}: no credential kind of such machines is enabled. "
                : $"No machine gets the secrets of this project: it gives them only to {Sdk.SecretDelivery.Describe(kinds)}, and no credential kind of such machines is enabled. ")
            + "To open them, an Administrator "
            + (toEnable.Count < 1 ? string.Empty : $"enables a kind for them that this deployment offers ({EnumNames.Join(toEnable)}) for the project, or ")
            + ChangeSetting;
    }

    private static Sdk.SecretDeliveryOptionAvailability? AvailabilityOf(Sdk.KeyValuePolicy policy, Sdk.SecretDeliveryKinds kind)
    {
        return policy.SecretDeliveryOptions?.FirstOrDefault(option => string.Equals(option.Kind.ToString(), kind.ToString(), StringComparison.Ordinal))?.Availability;
    }
}
