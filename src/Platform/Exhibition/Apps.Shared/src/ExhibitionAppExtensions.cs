using _42.Platform.Exhibition.Shared;
using _42.Platform.Storyteller.Sdk.Configuring;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Apps.Shared;

// What an application of the exhibition has besides its own settings, state and actions: the platform, the watch of
// the stage, the directory of its tenants, the snapshots of their configurations, the sessions of the visitors and
// the endpoints. On top of what every service has (AddExhibitionService, UseExhibitionService).
public static class ExhibitionAppExtensions
{
    private const string EndpointsKey = "42.Platform.Exhibition.Apps.Shared.Endpoints";

    public static WebApplicationBuilder AddExhibitionApp<TSettings, TState>(this WebApplicationBuilder builder, ExhibitionApp<TSettings, TState> app)
        where TSettings : class
        where TState : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(app);

        if (!CommonSettings.IsColor(app.DefaultBrandColor))
        {
            throw new ArgumentException($"The default brand color of the application '{app.Name}' must be #RRGGBB.", nameof(app));
        }

        var info = new ExhibitionAppInfo(app.Name, app.Solution, app.ExtraKeys, SettingsJson.ToChoices(app.Name, app.Choices));
        var services = builder.Services;

        builder.AddExhibitionService(options => options.ServiceName = info.Name);

        services.AddOptions<ExhibitionRefreshOptions>().Bind(builder.Configuration.GetSection(ExhibitionRefreshOptions.SectionName)).ValidateOnStart();
        services.AddOptions<ExhibitionDirectorOptions>().Bind(builder.Configuration.GetSection(ExhibitionDirectorOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<ExhibitionRefreshOptions>, ExhibitionRefreshOptionsValidator>();
        services.AddSingleton<IValidateOptions<ExhibitionDirectorOptions>, ExhibitionDirectorOptionsValidator>();

        // The question to the Director is one try within two seconds: the next one comes five seconds later anyway.
        // So the client has neither the retries of the service defaults nor their lines in the log.
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is experimental
        services
            .AddHttpClient(StageWatch.ClientName, client =>
            {
                client.Timeout = StageWatch.AskTimeout;
                client.MaxResponseContentBufferSize = StageWatch.MaxAnswerBytes;
            })
            .RemoveAllLoggers()
            .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

        services.AddSingleton(info);
        services.AddSingleton(provider => StagePlatform.Create(
            info,
            provider.GetRequiredService<IConfiguration>(),
            provider.GetServices<IConfigureOptions<StorytellerConfigurationOptions>>(),
            provider.GetRequiredService<ILoggerFactory>()));
        services.AddSingleton<StageWatch>();
        services.AddSingleton<TenantDirectory>();
        services.AddSingleton<ConfigurationSnapshots>();
        services.AddSingleton<SessionStore<TState>>();
        services.AddSingleton<IAppEndpoints>(provider => ActivatorUtilities.CreateInstance<AppEndpoints<TSettings, TState>>(provider, app));

        return builder;
    }

    // Everything of UseExhibitionService, then the endpoints of the application. The platform's settings are read
    // here: wrong ones stop the service with a message that names the setting, and missing ones are said once.
    public static WebApplication UseExhibitionApp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseExhibitionService();

        // A second call would map every route twice.
        if (!((IApplicationBuilder)app).Properties.TryAdd(EndpointsKey, true))
        {
            return app;
        }

        var info = app.Services.GetRequiredService<ExhibitionAppInfo>();
        var platform = app.Services.GetRequiredService<StagePlatform>();
        var logger = app.Services.GetRequiredService<ILogger<StagePlatform>>();

        if (platform.Missing is { } missing)
        {
            logger.LogWarning(
                "{Variable} is not set, so the application '{App}' runs without the platform: GET / answers, and every read of a tenant answers 503 PlatformUnavailable.",
                missing,
                info.Name);
        }
        else
        {
            logger.LogInformation(
                "The application '{App}' reads the tenants of {Solution} in {Organization}/{Project}/{View}.",
                info.Name,
                info.SolutionKey,
                platform.Scope!.Organization,
                platform.Scope.Project,
                platform.Scope.View);
        }

        app.Services.GetRequiredService<IAppEndpoints>().Map(app);
        return app;
    }
}
