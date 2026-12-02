using _42.Platform.Exhibition.Director.Catalog;
using _42.Platform.Exhibition.Director.Endpoints;
using _42.Platform.Exhibition.Director.Staging;
using _42.Platform.Exhibition.Director.Visitors;
using _42.Platform.Exhibition.Director.Writing;
using _42.Platform.Exhibition.Shared;
using _42.Platform.Storyteller.Sdk;
using _42.Platform.Storyteller.Sdk.Credentials;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Director.Hosting;

// The Director on top of what every service of the exhibition has (AddExhibitionService): the catalog, the stage, the
// machine that writes it and the visitors who start runs.
public static class DirectorHostExtensions
{
    // The app of GET /.
    public const string ServiceName = "director";

    public static WebApplicationBuilder AddDirector(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var services = builder.Services;
        var configuration = builder.Configuration;

        services.AddOptions<DirectorStageOptions>().Bind(configuration.GetSection(DirectorStageOptions.SectionName)).ValidateOnStart();
        services.AddOptions<DirectorVisitorOptions>().Bind(configuration.GetSection(DirectorVisitorOptions.SectionName)).ValidateOnStart();
        services.AddOptions<DirectorLimitOptions>().Bind(configuration.GetSection(DirectorLimitOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<DirectorStageOptions>, DirectorStageOptionsValidator>();
        services.AddSingleton<IValidateOptions<DirectorVisitorOptions>, DirectorVisitorOptionsValidator>();
        services.AddSingleton<IValidateOptions<DirectorLimitOptions>, DirectorLimitOptionsValidator>();

        // What the host waits for the Director to put a run back when the service stops.
        services.Configure<HostOptions>(options => options.ShutdownTimeout = StageTiming.StopGrace);

        services.TryAddSingleton(TimeProvider.System);

        // The catalog is read and checked when the stage is made, at the start of the host: a catalog that breaks a
        // rule stops the service with the file and the rule.
        services.TryAddSingleton<IScenarioSource, EmbeddedScenarioSource>();
        services.AddSingleton(provider => ScenarioCatalog.Load(provider.GetRequiredService<IScenarioSource>().Read()));
        services.AddSingleton<StagePlan>();

        AddStageMachine(services, configuration);

        services.AddSingleton<IStageWriter, StorytellerStageWriter>();
        services.TryAddSingleton<IRunIds, RandomRunIds>();
        services.AddSingleton<StageDirector>();
        services.AddHostedService(provider => provider.GetRequiredService<StageDirector>());

        // The keys of the visitors' tokens. One short try: a start waits behind this read, and the retries of the
        // service defaults would hold a visitor's click for many seconds. The next start reads the keys again.
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is experimental; it drops the defaults' handler that retries.
        services.AddHttpClient(VisitorAuthenticator.KeysHttpClientName)
            .RemoveAllResilienceHandlers()
            .ConfigureHttpClient(http => http.Timeout = VisitorAuthenticator.KeysTimeout);
#pragma warning restore EXTEXP0001
        services.AddSingleton<VisitorIdentity>();
        services.AddSingleton<VisitorAuthenticator>();

        return builder;
    }

    public static WebApplication MapDirector(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // GET /: { "app": "director", "version" }, without a look at the platform. The SPA wakes the Director with it.
        app.MapExhibitionRoot();
        app.MapDirectorEndpoints();

        // Made at the start and not at the first run, so the log of the start says how visitors are known when it is
        // not by their token: the open mode, or a developer's service that has no settings to check one.
        app.Lifetime.ApplicationStarted.Register(() => app.Services.GetRequiredService<VisitorAuthenticator>());

        return app;
    }

    // The machine of the STORYTELLER_* variables, read from the configuration of the host, which holds the
    // environment. The SDK's clients send its credential and are recorded; they do not carry the resilience handler
    // of the service defaults, whose attempt timeout would drop the answer of a write that the API still completes.
    // The retries are the stage's own, and HttpClient's own timeout is off: the writer ends an attempt by the clock of
    // the service.
    private static void AddStageMachine(IServiceCollection services, IConfiguration configuration)
    {
        var stage = configuration.GetSection(DirectorStageOptions.SectionName).Get<DirectorStageOptions>() ?? new DirectorStageOptions();
        var machine = StageMachine.Read(name => configuration[name], stage);

        // By a factory, so the container disposes the credential with the host.
        services.AddSingleton(_ => machine);

        services.AddStorytellerSdk(
            () => new SdkConfiguration { BaseUrl = machine.BaseUrl, ClientCertificate = machine.Credential?.ClientCertificate },
            client =>
            {
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is experimental; it drops the defaults' handler that retries and times out.
                client.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
                client.ConfigureHttpClient(http => http.Timeout = Timeout.InfiniteTimeSpan);

                // Outside the credential's handler: an answer that the credential sent again after a 401 is recorded once.
                client.AddHttpMessageHandler(() => new WriteRecordingHandler(machine.BasePath));

                if (machine.Credential is not null)
                {
                    client.AddStorytellerCredential(machine.Credential);
                }
            });
    }
}
