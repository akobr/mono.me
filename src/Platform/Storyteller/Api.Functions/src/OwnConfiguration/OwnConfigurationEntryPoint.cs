using _42.Platform.Storyteller.Api.Exhibitions;
using _42.Platform.Storyteller.Sdk.Configuring;
using _42.Platform.Storyteller.Sdk.Credentials;
using Microsoft.Extensions.Configuration;

namespace _42.Platform.Storyteller.Api.OwnConfiguration;

// The API's own configuration: the API reads its settings from the platform, from itself, through the .NET provider, as
// any application does (docs/Platform/Storyteller/own-configuration.md). STORYTELLER_ENDPOINT, STORYTELLER_KEY and the
// credential variables name the configuration and the machine; the Aspire host passes them with the Storyteller
// integration.
public static class OwnConfigurationEntryPoint
{
    // Turns the API's own configuration on: true or false, unset is false. A developer's STORYTELLER_* variables for sform
    // never turn it on.
    public const string EnabledVariable = "OwnConfiguration__Enabled";

    // The sections of the API's settings that its own configuration may set; every other member of the document is left
    // out. A section is added only when its consumers follow a change (IOptionsMonitor, ValidateOnStart) and when every key
    // in it is safe for any writer of the configuration's chain to set. Never: Auth, MachineAuth, Kestrel, AllowedHosts,
    // Sentry, AzureKeyVaults, KeyValues, ConditionalReads or the retentions of the audit trails.
    public static readonly IReadOnlyList<string> Sections = [ExhibitionOptions.SectionName];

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
    // without an endpoint, or, in a build that checks users (Release), without a credential, it stops the start, as
    // wrong app settings do. getVariable: the environment when null.
    public static IConfigurationBuilder AddOwnConfiguration(this IConfigurationBuilder builder, Func<string, string?>? getVariable = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var variables = getVariable ?? Environment.GetEnvironmentVariable;

        if (!IsEnabled(variables))
        {
            return builder;
        }

        if (RequiresCredential)
        {
            RequireCredential(variables);
        }

        return builder.AddStoryteller(options =>
        {
            options.Startup = StorytellerStartup.Deferred;
            options.Sections = Sections;
            options.Mode = StorytellerReadMode.Resolved;
            options.GetEnvironmentVariable = name => HiddenVariables.Contains(name) ? null : variables(name);
        });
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
            $"{EnabledVariable} is true, but no credential variable is set: give the API a machine of the project of STORYTELLER_KEY with Configuration.Read (STORYTELLER_API_KEY), or turn its own configuration off.");
    }
}
