using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Output.Exceptions;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;

namespace _42.Platform.Cli.Commands.KeyValues;

[Subcommand(
    typeof(KeyValuePolicySetCommand),
    typeof(KeyValueByokSetupCommand),
    typeof(KeyValueByokVerifyCommand),
    typeof(KeyValueRotateCommand))]

[Command(CommandNames.POLICY, Description = "Show the key/value policy of the project: allowed levels, which machines get secrets, the keys, the customer key and the recipients.")]
public class KeyValuePolicyCommand : KeyValueCommandBase
{
    public KeyValuePolicyCommand(IExtendedConsole console, ICommandContext context, IKeyValuesApiClient keyValues)
        : base(console, context, keyValues)
    {
    }

    protected override async Task<int> ExecuteKeyValuesAsync()
    {
        var policy = await KeyValues.GetKeyValuePolicyAsync(Context.OrganizationName, Context.ProjectName);
        Console.WriteJson(policy);
        return ExitCodes.SUCCESS;
    }
}

[Command(CommandNames.SET, Description = "Change the policy (for administrators).", ExtendedHelpText = HelpDetail)]
public class KeyValuePolicySetCommand : KeyValueCommandBase
{
    // After the options of 'sform story kv policy set --help', as it is: the empty first line separates it from them,
    // and no line is longer than 79 characters.
    internal const string HelpDetail = """

        Only the members given change; the others keep their value. --allow lists
        every allowed level and replaces the stored list: public is always allowed,
        and a level still in use has to stay listed.

        --secrets-for says which machines get secrets, on top of the Secrets.Read or
        Secrets.Write scope they need: certificate, federated or both, or any for
        every machine with the scope. It replaces the stored choice. Certificate and
        federated machines can be chosen while the project enables a credential kind
        for them (sform account machine machine-auth). People are never affected.
        --require-mtls is the older option for scripts; give only one of the two.

        A user needs the Administrator role on the project. A machine cannot change
        the policy, whatever its scopes.
        """;

    public KeyValuePolicySetCommand(IExtendedConsole console, ICommandContext context, IKeyValuesApiClient keyValues)
        : base(console, context, keyValues)
    {
    }

    [Option("--allow", CommandOptionType.MultipleValue, Description = "The allowed levels (repeatable): public, standard, hsm, byok, hyok; they replace the stored ones. Public is always allowed.")]
    public string[]? Allow { get; set; }

    [Option("--default", CommandOptionType.SingleValue, Description = "The default secret level clients offer.")]
    public string? Default { get; set; }

    [Option("--secrets-for", CommandOptionType.MultipleValue, Description = "The only machines that get secrets: certificate, federated, or any for every machine whose scopes allow it. Repeat the option or separate the values by commas; they replace the stored choice.")]
    public string[]? SecretsFor { get; set; }

    [Option("--require-mtls", CommandOptionType.SingleValue, Description = "For older scripts, use --secrets-for: true keeps the machines chosen there or chooses certificate, false gives secrets to every machine whose scopes allow it.")]
    public string? RequireMtls { get; set; }

    [Option("--byok-key", CommandOptionType.SingleValue, Description = "The versionless URI of the customer's key (https://<vault>.vault.azure.net/keys/<name>); an empty value removes the settings.")]
    public string? ByokKey { get; set; }

    [Option("--byok-tenant", CommandOptionType.SingleValue, Description = "The Entra tenant id of the customer's vault.")]
    public string? ByokTenant { get; set; }

    [Option("--hsm-rotation-days", CommandOptionType.SingleValue, Description = "How often the platform rotates the HSM key.")]
    public int? HsmRotationDays { get; set; }

    [Option("--expected-version", CommandOptionType.SingleValue, Description = "Change only when the policy is at this version.")]
    public long? ExpectedVersion { get; set; }

    protected override async Task<int> ExecuteKeyValuesAsync()
    {
        var secretsFor = ParseSecretsFor(SecretsFor);

        if (secretsFor is not null && RequireMtls is not null)
        {
            Console.WriteImportant("Give --secrets-for or the older --require-mtls, not both.");
            throw new WrongInputException();
        }

        var update = new KeyValuePolicyUpdate
        {
            AllowedProtections = Allow is { Length: > 0 } ? ToAllowedProtections(Allow) : null,
            DefaultSecretProtection = Default is null ? null : KeyValueLevels.To<KeyValuePolicyUpdateDefaultSecretProtection>(KeyValueLevels.Parse(Console, Default)),
            SecretDeliveryKinds = secretsFor?.Select(kind => Enum.Parse<SecretDeliveryKinds2>(kind.ToString())).ToList(),

            // Both members for --secrets-for: an older API knows only this one, and then closes the secrets rather than
            // leaving them open.
            RequireMtlsForSecretDelivery = secretsFor is null ? ParseBool(RequireMtls) : secretsFor.Count > 0,
            HsmRotationInterval = HsmRotationDays is null ? null : TimeSpan.FromDays(HsmRotationDays.Value).ToString("c"),
            Byok = ByokKey is null && ByokTenant is null ? null : new ByokSettingsUpdate { KeyUri = ByokKey, TenantId = ByokTenant },
            ExpectedVersion = ExpectedVersion,
        };

        if (update.AllowedProtections is null && update.DefaultSecretProtection is null && update.RequireMtlsForSecretDelivery is null
            && update.HsmRotationInterval is null && update.Byok is null)
        {
            Console.WriteImportant("Nothing to change; give at least one of --allow, --default, --secrets-for, --require-mtls, --byok-key, --byok-tenant or --hsm-rotation-days.");
            throw new WrongInputException();
        }

        var policy = await KeyValues.SetKeyValuePolicyAsync(Context.OrganizationName, Context.ProjectName, update);

        // Before the machines are compared: what an older API answers then is its default, not a choice.
        if (update.RequireMtlsForSecretDelivery is not null && SecretDelivery.IsNotStored(policy))
        {
            Console.WriteImportant($"Which machines get secrets was not saved: the API is older than this setting and did not store the choice for {Context.OrganizationName}.{Context.ProjectName}.");
            Console.WriteLine("Set it again after the API is upgraded, because a project without a stored policy then gives its secrets to every machine whose scopes allow it.");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        var applied = SecretDelivery.Of(policy);
        var isApplied = secretsFor is null || applied.ToHashSet().SetEquals(secretsFor);

        Console.WriteImportant($"The policy of {Context.OrganizationName}.{Context.ProjectName} is at version {policy.Version}.");

        if (update.RequireMtlsForSecretDelivery is not null && isApplied)
        {
            Console.WriteLine($"It gives secrets {(applied.Count < 1 ? "to" : "only to")} {SecretDelivery.Describe(applied)}.");
        }

        Console.WriteJson(policy);
        Console.WriteClosedSecrets(policy, policy.UnavailableChoices());

        if (isApplied)
        {
            return ExitCodes.SUCCESS;
        }

        Console.WriteImportant($"--secrets-for was not applied: the API is older than this option. The policy now gives secrets {(applied.Count < 1 ? "to" : "only to")} {SecretDelivery.Describe(applied)}.");
        Console.WriteLine("An older API knows only the values certificate and any.");
        return ExitCodes.ERROR_WRONG_INPUT;
    }

    // The machines --secrets-for names, in enum order; empty for any, null without the option.
    private IReadOnlyList<SecretDeliveryKinds>? ParseSecretsFor(string[]? values)
    {
        if (values is not { Length: > 0 })
        {
            return null;
        }

        var names = values
            .SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries))
            .Select(name => name.ToLowerInvariant())
            .Distinct()
            .ToList();
        var kinds = new SortedSet<SecretDeliveryKinds>();

        foreach (var name in names)
        {
            switch (name)
            {
                case "certificate":
                    kinds.Add(SecretDeliveryKinds.Certificate);
                    break;

                case "federated":
                    kinds.Add(SecretDeliveryKinds.Federated);
                    break;

                case "any" when names.Count == 1:
                    break;

                case "any":
                    Console.WriteImportant("any stands alone in --secrets-for: it gives secrets to every machine whose scopes allow it.");
                    throw new WrongInputException();

                default:
                    Console.WriteImportant($"'{name}' is not a value of --secrets-for. Use certificate, federated or any.");
                    throw new WrongInputException();
            }
        }

        return [.. kinds];
    }

    // The given list replaces the stored one, and the API refuses a list without public ("Public pairs can not be
    // disabled."), so public is always sent, first, as the help says.
    private List<AllowedProtections2> ToAllowedProtections(string[] levels)
    {
        return levels
            .Select(text => KeyValueLevels.To<AllowedProtections2>(KeyValueLevels.Parse(Console, text)))
            .Prepend(AllowedProtections2.Public)
            .Distinct()
            .ToList();
    }

    private bool? ParseBool(string? text)
    {
        if (text is null)
        {
            return null;
        }

        if (bool.TryParse(text, out var value))
        {
            return value;
        }

        Console.WriteImportant($"'{text}' is not true or false.");
        throw new WrongInputException();
    }
}

[Command(CommandNames.BYOK_SETUP, Description = "How to bring your own key (for administrators).", ExtendedHelpText = HelpDetail)]
public class KeyValueByokSetupCommand : KeyValueCommandBase
{
    // After the options of 'sform story kv policy byok-setup --help', as it is: the empty first line separates it from
    // them, and no line is longer than 79 characters.
    internal const string HelpDetail = """

        What the customer needs to bring their own key (byok): the application to
        consent to, the role to grant its service principal on the key, and the
        commands that set and verify the key.

        A user needs the Administrator role on the project. A machine cannot read the
        setup, whatever its scopes.
        """;

    public KeyValueByokSetupCommand(IExtendedConsole console, ICommandContext context, IKeyValuesApiClient keyValues)
        : base(console, context, keyValues)
    {
    }

    protected override async Task<int> ExecuteKeyValuesAsync()
    {
        var setup = await KeyValues.GetByokSetupAsync(Context.OrganizationName, Context.ProjectName);

        Console.WriteHeader("Bring your own key");
        Console.WriteLine("1. An administrator of your tenant consents to the platform's application: ", setup.ConsentUrl.ThemedHighlight(Console.Theme));
        Console.WriteLine("2. Grant its service principal the role ", setup.RequiredRole.ThemedHighlight(Console.Theme), " on your key, and let the platform reach the vault (a private endpoint, or a firewall rule).");
        Console.WriteLine("3. Set the key here: ", $"sform story kv policy set --byok-key https://<vault>.vault.azure.net/keys/<name> --byok-tenant <tenant id>".ThemedHighlight(Console.Theme));
        Console.WriteLine("4. Verify it: ", "sform story kv policy byok-verify".ThemedHighlight(Console.Theme), ", then allow the level with ", "--allow byok".ThemedHighlight(Console.Theme));
        Console.WriteLine();
        Console.WriteLine("Application id: ".ThemedLowlight(Console.Theme), setup.ClientId);
        return ExitCodes.SUCCESS;
    }
}

[Command(CommandNames.BYOK_VERIFY, Description = "Verify the customer key (for administrators).", ExtendedHelpText = HelpDetail)]
public class KeyValueByokVerifyCommand : KeyValueCommandBase
{
    // After the options of 'sform story kv policy byok-verify --help', as it is: the empty first line separates it from
    // them, and no line is longer than 79 characters.
    internal const string HelpDetail = """

        The customer key set in the policy is checked: enabled, RSA 2048+, wrap and
        unwrap allowed, and a round trip works. The result shows its health, its
        version and the time of the check.

        A user needs the Administrator role on the project. A machine cannot verify the
        key, whatever its scopes.
        """;

    public KeyValueByokVerifyCommand(IExtendedConsole console, ICommandContext context, IKeyValuesApiClient keyValues)
        : base(console, context, keyValues)
    {
    }

    protected override async Task<int> ExecuteKeyValuesAsync()
    {
        var policy = await KeyValues.VerifyByokAsync(Context.OrganizationName, Context.ProjectName);
        var byok = policy.Byok;

        Console.WriteImportant(byok is null
            ? "No customer key is set."
            : $"The customer key {byok.KeyUri} is {byok.Health} (version {byok.CurrentKeyVersion}, verified {KeyValueTimes.Format(byok.VerifiedAt)}).");
        return ExitCodes.SUCCESS;
    }
}

[Command(CommandNames.ROTATE, Description = "Rotate a key-encryption key (for administrators).", ExtendedHelpText = HelpDetail)]
public class KeyValueRotateCommand : KeyValueCommandBase
{
    // After the options of 'sform story kv policy rotate --help', as it is: the empty first line separates it from
    // them, and no line is longer than 79 characters.
    internal const string HelpDetail = """

        The project's standard or hsm key-encryption key (--protection) is rotated now,
        and the re-wrap of the stored values starts; 'sform story kv policy' shows its
        progress. The customer rotates a byok key in their own vault.

        A user needs the Administrator role on the project. A machine cannot rotate a
        key, whatever its scopes.
        """;

    public KeyValueRotateCommand(IExtendedConsole console, ICommandContext context, IKeyValuesApiClient keyValues)
        : base(console, context, keyValues)
    {
    }

    [Option("--protection", CommandOptionType.SingleValue, Description = "standard or hsm (the customer rotates a byok key in their own vault).")]
    public string? Protection { get; set; }

    protected override async Task<int> ExecuteKeyValuesAsync()
    {
        var level = KeyValueLevels.Parse(Console, Protection);

        if (level is not (KeyValueProtection.Standard or KeyValueProtection.Hsm))
        {
            Console.WriteImportant("Only standard and hsm keys are rotated by the platform.");
            throw new WrongInputException();
        }

        var policy = await KeyValues.RotateKeyValueKeyAsync(
            Context.OrganizationName,
            Context.ProjectName,
            new KeyValueRotateRequest { Protection = KeyValueLevels.To<KeyValueRotateRequestProtection>(level) });

        var key = level == KeyValueProtection.Hsm ? policy.Hsm?.Key : policy.Standard;
        Console.WriteImportant($"The {level} key is at version {key?.CurrentKeyVersion ?? "?"}; the re-wrap of the stored values has started.");

        if (policy.Rewrap is not null)
        {
            Console.WriteLine($"Re-wrap: {policy.Rewrap.Processed} processed, {policy.Rewrap.Remaining} remaining; follow it with 'sform story kv policy'.".ThemedLowlight(Console.Theme));
        }

        return ExitCodes.SUCCESS;
    }
}
