using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Output;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Platform.Cli.Commands.MachineAccess;

// Without options it shows the policy. With them it sets the whole policy: the enabled kinds,
// the default kind (the first enabled kind unless --default-kind says otherwise) and the default
// certificate lifetime (the deployment default when not given).
[Command(CommandNames.MACHINE_AUTH, Description = "Show or set the authentication policy (for contributors).", ExtendedHelpText = HelpDetail)]
public class MachineAuthSetCommand : BaseContextCommand
{
    // After the options of 'sform account machine machine-auth --help', as it is: the empty first line separates it
    // from them, and no line is longer than 79 characters.
    internal const string HelpDetail = """

        Without options the machine authentication policy of the project is shown.
        With -k it is set as a whole: the enabled credential kinds (-k), the default
        kind (-d, else the first kind given) and the default certificate lifetime (-l,
        else the deployment's default). A kind that the deployment turned off stays in
        the policy, whether -k names it or not.

        A user needs the Contributor role on the project to show the policy, and the
        Administrator role to set it. A machine cannot show or set it, whatever its
        scopes.
        """;

    private readonly IAccessApiClient _accessApi;
    private readonly IKeyValuesApiClient _keyValues;

    public MachineAuthSetCommand(
        IExtendedConsole console,
        ICommandContext context,
        IAccessApiClient accessApi,
        IKeyValuesApiClient keyValues)
        : base(console, context)
    {
        _accessApi = accessApi;
        _keyValues = keyValues;
    }

    [Option("-k|--credential-kind", CommandOptionType.MultipleValue, Description = "An enabled credential kind (for administrators). One of " + CredentialKinds.Names + "; repeat the option or separate the kinds by commas. The kinds given replace the enabled ones.")]
    public string[]? CredentialKind { get; set; }

    [Option("-d|--default-kind", CommandOptionType.SingleValue, Description = "The kind a new machine gets when it names none. One of the enabled kinds; the first one by default.")]
    public string? DefaultKind { get; set; }

    [Option("-l|--lifetime-days", CommandOptionType.SingleValue, Description = "Default certificate lifetime in days for new machines of this project.")]
    public int? CertificateLifetimeDays { get; set; }

    protected override async Task<int> ExecuteAsync()
    {
        var accessPointKey = $"{Context.OrganizationName}.{Context.ProjectName}";
        var values = (CredentialKind ?? [])
            .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToList();

        if (values.Count < 1 && DefaultKind is null && CertificateLifetimeDays is null)
        {
            await WritePolicyAsync(accessPointKey, await _accessApi.GetMachineAuthenticationAsync(accessPointKey));
            return ExitCodes.SUCCESS;
        }

        var kinds = new List<MachineCredentialKind>();

        foreach (var value in values)
        {
            if (!CredentialKinds.TryParse<MachineCredentialKind>(value, out var kind))
            {
                Console.WriteImportant($"Unknown credential kind '{value}'. Use {CredentialKinds.Names}.");
                return ExitCodes.ERROR_INPUT_PARSING;
            }

            if (!kinds.Contains(kind))
            {
                kinds.Add(kind);
            }
        }

        if (kinds.Count < 1)
        {
            Console.WriteImportant($"At least one --credential-kind is required: {CredentialKinds.Names}.");
            return ExitCodes.ERROR_INPUT_PARSING;
        }

        var defaultKind = kinds[0];

        if (DefaultKind is not null
            && (!CredentialKinds.TryParse(DefaultKind, out defaultKind) || !kinds.Contains(defaultKind)))
        {
            Console.WriteImportant($"The --default-kind has to be one of the enabled kinds: {string.Join(", ", kinds)}.");
            return ExitCodes.ERROR_INPUT_PARSING;
        }

        var policy = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = kinds,
            CredentialKind = CredentialKinds.Convert<MachineAuthenticationPolicyCredentialKind>(defaultKind),
            CertificateLifetimeDays = CertificateLifetimeDays,
        };

        var result = await _accessApi.SetMachineAuthenticationAsync(accessPointKey, policy);
        await WritePolicyAsync(accessPointKey, result);

        // The change stands, whatever comes of the read of the policy.
        if (await _keyValues.TryGetPolicyAsync(Context.OrganizationName, Context.ProjectName) is { } keyValuePolicy)
        {
            var enabledKinds = (result.EnabledCredentialKinds ?? []).Select(kind => kind.ToString());
            Console.WriteClosedSecrets(keyValuePolicy, SecretDelivery.WithoutCredentialKind(SecretDelivery.Of(keyValuePolicy), enabledKinds));
        }

        return ExitCodes.SUCCESS;
    }

    private async Task WritePolicyAsync(string accessPointKey, MachineAuthenticationPolicy policy)
    {
        var enabledKinds = policy.EnabledCredentialKinds ?? [];

        // No kind and no default when the deployment turned every kind of the project off.
        Console.WriteImportant($"Machine authentication policy of {accessPointKey}:");
        Console.WriteLine($"  Enabled kinds:        {(enabledKinds.Count < 1 ? "none" : string.Join(", ", enabledKinds))}");
        Console.WriteLine($"  Default kind:         {policy.CredentialKind?.ToString() ?? "none"}");

        if (policy.CertificateLifetimeDays.HasValue)
        {
            Console.WriteLine($"  Certificate lifetime: {policy.CertificateLifetimeDays} days");
        }

        if (policy.TurnedOffCredentialKinds is { Count: > 0 } turnedOffKinds)
        {
            Console.WriteLine($"  Turned off:           {string.Join(", ", turnedOffKinds)} (not offered by this deployment now, kept by the project)");
        }

        // A plan decides only about federated machines and certificates, so most projects need no second read.
        if (!enabledKinds.Any(kind => kind is not (MachineCredentialKind.ApiKey or MachineCredentialKind.ClientCredentials)))
        {
            return;
        }

        var features = await _accessApi.TryGetFeaturesAsync(accessPointKey);

        foreach (var kind in features.DescribeKindsNotInPlan(enabledKinds.Select(kind => kind.ToString()), DateTimeOffset.UtcNow))
        {
            Console.WriteLine($"  Not in the plan:      {kind}");
        }
    }
}
