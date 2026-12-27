using _42.Platform.Storyteller.Api.Clients;
using _42.Platform.Storyteller.Api.Exhibitions;
using _42.Platform.Storyteller.Api.Features;
using _42.Platform.Storyteller.Sdk.Configuring;
using _42.Platform.Storyteller.Sdk.Credentials;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Api.OwnConfiguration;

// The API's own configuration: the API reads its settings from the platform, from itself, through the .NET provider, as
// any application does (docs/Platform/Storyteller/own-configuration.md). STORYTELLER_ENDPOINT, STORYTELLER_KEY and the
// credential variables name the configuration and the machine; the Aspire host passes them with the Storyteller
// integration, and in production the app settings of main.bicep name the API's Federated machine on its managed identity.
public static class OwnConfigurationEntryPoint
{
    // Turns the API's own configuration on: true or false, unset is false. A developer's STORYTELLER_* variables for sform
    // never turn it on.
    public const string EnabledVariable = "OwnConfiguration__Enabled";

    // The sections of the API's settings that its own configuration may set; every other member of the document is left
    // out. A section is added only when its consumers follow a change (IOptionsMonitor, ValidateOnStart) and when every key
    // in it is safe for any writer of the configuration's chain to set. Never: Auth, MachineAuth, Kestrel, AllowedHosts,
    // Sentry, AzureKeyVaults, KeyValues, ConditionalReads, Deletion (the restore window) or the retentions of the audit
    // trails.
    //
    // Exhibition needs its pins outside Development (SectionsFor): a writer of the chain could otherwise name any project
    // whose only Owner they know, and every user may join it as a Reader.
    //
    // Clients holds public settings of sform and the admin UI: a writer of the chain could send their anonymous telemetry
    // to a project of their own, and nothing more.
    //
    // Availability only turns machine credential kinds and secret levels off, never on, and never the kinds that the API
    // needs to read this document again (PlatformAvailability). A writer of the chain could stop the machines and the
    // secrets of those kinds and levels until the document is right again; nothing is lost by it.
    public static readonly IReadOnlyList<string> Sections = [ExhibitionOptions.SectionName, ClientsOptions.SectionName, AvailabilitySection.SectionName];

    // The app settings that pin the exhibition outside Development, by the names of the environment. They sit above the
    // platform's source, so with both set a writer of the chain can choose only the project: one of the operator's
    // organization that the operator's account owns (ExhibitionHttp checks the owner at every offer and join).
    public static readonly IReadOnlyList<string> ExhibitionPins =
    [
        $"{ExhibitionOptions.SectionName}__{nameof(ExhibitionOptions.Organization)}",
        $"{ExhibitionOptions.SectionName}__{nameof(ExhibitionOptions.Owner)}",
    ];

    // The API keeps no disk cache, which would be applied at every start, and Optional means nothing to a deferred source.
    private static readonly HashSet<string> HiddenVariables = new(StringComparer.Ordinal)
    {
        "STORYTELLER_CACHE_DIR",
        "STORYTELLER_OPTIONAL",
    };

    // A build that checks users (Release) reads as a machine; a Debug build (DEV_AUTH) serves the read without one, as the
    // actor System.
    internal static bool RequiresCredential =>
#if DEV_AUTH
        false;
#else
        true;
#endif

    // Adds the source when OwnConfiguration__Enabled is true, below the environment variables (the app settings), which
    // keep winning. The source starts deferred: the API never waits for its own answer, and no answer of the platform
    // stops it; AddStorytellerConfiguration() starts its first read when the host has started. Turned on without a key,
    // without an endpoint, or, in a build that checks users (Release), without a credential, it stops the start, as wrong
    // app settings do. getVariable: the environment when null.
    public static IConfigurationBuilder AddOwnConfiguration(this IConfigurationBuilder builder, IHostEnvironment environment, Func<string, string?>? getVariable = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(environment);
        var variables = getVariable ?? Environment.GetEnvironmentVariable;

        if (Plan(environment, variables) is not { } plan)
        {
            return builder;
        }

        var visible = Visible(variables);

        if (RequiresCredential)
        {
            RequireCredential(visible);
        }

        return builder.AddStoryteller(options =>
        {
            options.Startup = StorytellerStartup.Deferred;
            options.Sections = plan.Sections;
            options.Mode = StorytellerReadMode.Resolved;
            options.GetEnvironmentVariable = visible;
        });
    }

    // What the start logs about the own configuration once the host has started: the key, the sections and the kind of the
    // credential, why the exhibition is left out, and a warning for any credential but a Federated one outside Development. Nothing
    // while the own configuration is off. getVariable: the environment when null.
    public static IServiceCollection AddOwnConfigurationLog(this IServiceCollection services, IHostEnvironment environment, Func<string, string?>? getVariable = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);

        if (Plan(environment, getVariable ?? Environment.GetEnvironmentVariable) is { } plan)
        {
            services.AddHostedService(provider => new OwnConfigurationStartupLog(plan, provider.GetRequiredService<ILogger<OwnConfigurationStartupLog>>()));
        }

        return services;
    }

    // The sections the source takes: all in Development, and elsewhere the exhibition only with both of its pins set.
    public static IReadOnlyList<string> SectionsFor(IHostEnvironment environment, Func<string, string?> getVariable)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(getVariable);

        return environment.IsDevelopment() || IsExhibitionPinned(getVariable)
            ? Sections
            : [ClientsOptions.SectionName, AvailabilitySection.SectionName];
    }

    // Both pins are set, as Exhibition__Organization or Exhibition:Organization (the environment variables provider takes
    // both). A pin written in another case is not seen, which only leaves the exhibition out of the platform's reach.
    public static bool IsExhibitionPinned(Func<string, string?> getVariable)
    {
        ArgumentNullException.ThrowIfNull(getVariable);

        return ExhibitionPins.All(pin =>
            !string.IsNullOrWhiteSpace(getVariable(pin))
            || !string.IsNullOrWhiteSpace(getVariable(pin.Replace("__", ":", StringComparison.Ordinal))));
    }

    public static bool IsEnabled(Func<string, string?> getVariable)
    {
        ArgumentNullException.ThrowIfNull(getVariable);
        var text = getVariable(EnabledVariable);

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return bool.TryParse(text.Trim(), out var isEnabled)
            ? isEnabled
            : throw new InvalidOperationException($"{EnabledVariable} must be true or false.");
    }

    // What the own configuration takes, and as whom; null while it is off.
    internal static OwnConfigurationPlan? Plan(IHostEnvironment environment, Func<string, string?> getVariable)
    {
        if (!IsEnabled(getVariable))
        {
            return null;
        }

        var visible = Visible(getVariable);
        var sections = SectionsFor(environment, getVariable);

        return new OwnConfigurationPlan(
            visible("STORYTELLER_KEY"),
            sections,
            !sections.Contains(ExhibitionOptions.SectionName, StringComparer.Ordinal),
            ReadCredentialKind(visible),
            environment.IsDevelopment());
    }

    // The variables the source reads: every one but the hidden ones.
    internal static Func<string, string?> Visible(Func<string, string?> getVariable)
    {
        return name => HiddenVariables.Contains(name) ? null : getVariable(name);
    }

    // Without a credential a Release API would read anonymously and get 401 at every poll. Variables that describe a
    // credential badly fail in AddStoryteller, with the SDK's message.
    internal static void RequireCredential(Func<string, string?> getVariable)
    {
        try
        {
            if (StorytellerCredentialVariables.Read(getVariable) is not null)
            {
                return;
            }
        }
        catch (StorytellerAuthenticationException)
        {
            return;
        }

        throw new InvalidOperationException(
            $"{EnabledVariable} is true, but no credential variable is set: give the API a machine of the project of STORYTELLER_KEY with Configuration.Read (in a deployment its Federated machine: STORYTELLER_CLIENT_ID and STORYTELLER_MANAGED_IDENTITY_RESOURCE; locally STORYTELLER_API_KEY), or turn its own configuration off.");
    }

    // Null without a credential, and for variables that describe none well (AddStoryteller reports those).
    private static StorytellerCredentialKind? ReadCredentialKind(Func<string, string?> getVariable)
    {
        try
        {
            return StorytellerCredentialVariables.Read(getVariable)?.Kind;
        }
        catch (StorytellerAuthenticationException)
        {
            return null;
        }
    }
}
