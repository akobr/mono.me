using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Storyteller.Sdk;

namespace _42.Platform.Cli.Output;

// "Only these machines get secrets" of a project in the words of sform: what a refused machine can do, and the warnings
// about machines that get no secrets. The API decides; this only explains.
internal static class SecretDeliveryConsoleExtensions
{
    internal const string SettingCommand = "sform story kv policy set --secrets-for";

    // After a 403 whose message names the machines the project accepts.
    internal const string RefusedHint = $"Call as a machine the project accepts, or sign in as a user with the ContributorWithSecrets role. An Administrator changes which machines get secrets with '{SettingCommand}'.";

    // How long the read behind a warning may hold back a command whose change is already done.
    private static readonly TimeSpan PolicyReadTimeout = TimeSpan.FromSeconds(5);

    // The codes of a 403 that refuses a machine because of the setting.
    public static bool IsMachineRefusal(string? errorCode)
    {
        return errorCode is "MtlsRequired" or "FederationRequired";
    }

    // The policy for a warning after a change that is already done; null when it can't be read, whatever goes wrong, because
    // the change stands and its result matters more than the warning.
    public static async Task<KeyValuePolicy?> TryGetPolicyAsync(this IKeyValuesApiClient @this, string organization, string project)
    {
        using var timeout = new CancellationTokenSource(PolicyReadTimeout);

        try
        {
            return await @this.GetKeyValuePolicyAsync(organization, project, timeout.Token);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // A new machine with a Secrets scope whose credential kind the setting leaves out: that it gets no secrets, why, and
    // what to do. Nothing when the machine gets them, or without a policy.
    public static void WriteMachineWithoutSecrets(this IExtendedConsole @this, KeyValuePolicy? policy, MachineAccessCredentialKind credentialKind)
    {
        if (policy is null)
        {
            return;
        }

        var kinds = SecretDelivery.Of(policy);

        if (SecretDelivery.Accepts(kinds, credentialKind.ToString()))
        {
            return;
        }

        // Only machines that can be created now: a deployment may not offer certificates.
        var alternatives = kinds.Where(kind => AvailabilityOf(policy, kind) == SecretDeliveryOptionAvailability.Available).Select(OneOf).ToList();
        var setting = $"'{SettingCommand} {ValueThatAccepts(policy, credentialKind)}'";

        @this.WriteImportant($"The machine will not get secrets: this project gives them only to {SecretDelivery.Describe(kinds)}, and this one has the credential kind {credentialKind}.");
        @this.WriteLine(alternatives.Count < 1
            ? $"An Administrator can change that with {setting}."
            : $"Create {string.Join(" or ", alternatives)} instead, or an Administrator can change that with {setting}.");
    }

    // Chosen machines that the project has no credential kind for: the secrets stay closed for them, never open for others.
    // Nothing when each chosen kind has one.
    public static void WriteClosedSecrets(this IExtendedConsole @this, KeyValuePolicy policy, IReadOnlyCollection<SecretDeliveryKinds> closed)
    {
        if (closed.Count < 1)
        {
            return;
        }

        var kinds = SecretDelivery.Of(policy);

        // What the deployment does not offer can't be enabled, and an older API does not say what it offers.
        var toEnable = closed
            .Where(kind => AvailabilityOf(policy, kind) is not (null or SecretDeliveryOptionAvailability.NotOffered))
            .SelectMany(SecretDelivery.CredentialKindsOf)
            .ToList();

        @this.WriteImportant(closed.Count < kinds.Count
            ? $"The secrets stay closed for {SecretDelivery.Describe(closed)}: no credential kind of such machines is enabled."
            : $"No machine gets the secrets of this project: it gives them only to {SecretDelivery.Describe(kinds)}, and no credential kind of such machines is enabled.");
        @this.WriteLine(toEnable.Count < 1
            ? $"To open them, an Administrator changes which machines get secrets with '{SettingCommand}'."
            : $"To open them, an Administrator adds a kind for them that this deployment offers ({string.Join(" or ", toEnable)}) to the kinds of 'sform account machine machine-auth -k', or changes which machines get secrets with '{SettingCommand}'.");
    }

    // The chosen machines that the API says have no enabled credential kind; none from an older API, which does not say it.
    public static IReadOnlyList<SecretDeliveryKinds> UnavailableChoices(this KeyValuePolicy @this)
    {
        return [.. SecretDelivery.Of(@this).Where(kind => AvailabilityOf(@this, kind) is not (null or SecretDeliveryOptionAvailability.Available))];
    }

    private static SecretDeliveryOptionAvailability? AvailabilityOf(KeyValuePolicy policy, SecretDeliveryKinds kind)
    {
        return policy.SecretDeliveryOptions?.FirstOrDefault(option => string.Equals(option.Kind.ToString(), kind.ToString(), StringComparison.Ordinal))?.Availability;
    }

    // The narrowest value of --secrets-for that lets the machine in and keeps the others. An older API knows only
    // certificate and any.
    private static string ValueThatAccepts(KeyValuePolicy policy, MachineAccessCredentialKind credentialKind)
    {
        return policy.SecretDeliveryKinds is not null && credentialKind is not (MachineAccessCredentialKind.ApiKey or MachineAccessCredentialKind.ClientCredentials)
            ? "certificate,federated"
            : "any";
    }

    private static string OneOf(SecretDeliveryKinds kind)
    {
        return kind == SecretDeliveryKinds.Federated ? "a federated machine" : "a machine with a certificate";
    }
}
