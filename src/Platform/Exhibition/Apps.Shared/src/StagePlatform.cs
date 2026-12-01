using _42.Platform.Storyteller;
using _42.Platform.Storyteller.Sdk.Configuring;
using _42.Platform.Storyteller.Sdk.Credentials;
using _42.Platform.Storyteller.Sdk.Hosting;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Apps.Shared;

// The platform as the application reads it: the catalog and the documents of the Hosting library, in the organization,
// project and view of STORYTELLER_KEY. Without the endpoint or the key the application has no platform: it starts,
// says so once in its log, and answers every read with 503. A key of another Solution, a key that is no full key, an
// endpoint that is no address and a half-set credential stop the service at its start.
//
// The library reads its options when it is registered. It is registered here, in a container of its own that is built
// at the start of the service, so that the options can come from the service's container: its configuration, and
// whatever a host adds with services.Configure<StorytellerConfigurationOptions>(…), as a test does to reach a fake API.
internal sealed class StagePlatform : IDisposable
{
    private readonly ServiceProvider? _services;

    private StagePlatform(StageScope? scope, string? missing, ServiceProvider? services)
    {
        Scope = scope;
        Missing = missing;
        _services = services;
        Catalog = services?.GetRequiredService<IStorytellerCatalog>();
        Documents = services?.GetRequiredService<IStorytellerDocuments>();
    }

    // Null without a key.
    public StageScope? Scope { get; }

    // The setting that is not set, STORYTELLER_ENDPOINT or STORYTELLER_KEY; null when the platform is set up.
    public string? Missing { get; }

    public IStorytellerCatalog? Catalog { get; }

    public IStorytellerDocuments? Documents { get; }

    public static StagePlatform Create(
        ExhibitionAppInfo app,
        IConfiguration configuration,
        IEnumerable<IConfigureOptions<StorytellerConfigurationOptions>> setups,
        ILoggerFactory loggerFactory)
    {
        var probe = new StorytellerConfigurationOptions();
        Configure(probe);

        var scope = string.IsNullOrWhiteSpace(probe.Key) ? null : ReadScope(app, probe.Key);

        if (string.IsNullOrWhiteSpace(probe.Endpoint))
        {
            return new StagePlatform(scope, StorytellerVariables.ENDPOINT, null);
        }

        if (scope is null)
        {
            return new StagePlatform(null, StorytellerVariables.KEY, null);
        }

        var services = new ServiceCollection();

        try
        {
            // Reads the credential from the STORYTELLER_* variables of the process. With none of them the requests are
            // anonymous, the platform answers 401, and the application runs without it.
            services.AddStoryteller(Configure);
        }
        catch (StorytellerConfigurationException exception)
        {
            // The library's messages name a variable or a property, never a value.
            throw new InvalidOperationException($"The application '{app.Name}' cannot start with these settings of the platform. {exception.Message}", exception);
        }

        return new StagePlatform(scope, null, services.BuildServiceProvider());

        // The environment is in the configuration of the service, so the two variables are read from there, and a
        // setting in code comes last and wins.
        void Configure(StorytellerConfigurationOptions options)
        {
            options.Endpoint = FirstSet(configuration[StorytellerVariables.ENDPOINT], configuration[StorytellerVariables.API_URL]);
            options.Key = FirstSet(configuration[StorytellerVariables.KEY]);
            options.LoggerFactory = loggerFactory;

            foreach (var setup in setups)
            {
                setup.Configure(options);
            }
        }
    }

    public void Dispose()
    {
        _services?.Dispose();
    }

    private static StageScope ReadScope(ExhibitionAppInfo app, string key)
    {
        var expected = $"@{{organization}}.{{project}}.{{view}}.{app.SolutionKey}";

        if (!FullKey.TryParse(key.Trim(), out var fullKey))
        {
            throw new InvalidOperationException($"{StorytellerVariables.KEY} must be a full key, {expected}.");
        }

        // One application serves one Solution: a reader of another one would list nothing, or the wrong tenants.
        if (fullKey.Annotation.Type != AnnotationType.Responsibility || !string.Equals(fullKey.Annotation.Name, app.Solution, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{StorytellerVariables.KEY} names '{fullKey.Annotation}', and this is the application '{app.Name}' of the Solution '{app.SolutionKey}'. Set it to {expected}.");
        }

        return new StageScope(fullKey.OrganizationName, fullKey.ProjectName, fullKey.ViewName);
    }

    private static string? FirstSet(params string?[] values)
    {
        return values.Select(value => value?.Trim()).FirstOrDefault(value => !string.IsNullOrEmpty(value));
    }
}
