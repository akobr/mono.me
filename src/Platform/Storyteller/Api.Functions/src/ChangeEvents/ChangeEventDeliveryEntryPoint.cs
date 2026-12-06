using _42.Platform.Storyteller.ChangeEvents;
using Microsoft.ApplicationInsights.DependencyCollector;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.ChangeEvents;

public static class ChangeEventDeliveryEntryPoint
{
    // The name of the managed identity's client id in the app settings, which DefaultAzureCredential reads too.
    public const string ManagedIdentityClientIdSetting = "AZURE_CLIENT_ID";

    // The channels of the deliveries (spec 424-49, sections 8.5 and 9): the HTTP client of the webhooks and its sender, the
    // telemetry initializer that keeps only the host of their URLs, the Event Grid sink when ChangeEvents:EventGrid:Endpoint
    // is set, and the signals and deliverer of Backend.Core. The queue comes from AddAzureStorageChangeEventDeliveries.
    public static IServiceCollection AddChangeEventDeliveryChannels(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);

        // No logger of the client factory: its messages hold the request's URL, which may be the webhook's credential.
        services.AddHttpClient(ChangeEventWebhookClient.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(provider =>
                ChangeEventWebhookClient.CreateHandler(provider.GetRequiredService<IOptions<ChangeEventsOptions>>().Value.Webhooks ?? new ChangeEventWebhookOptions()))
            .RemoveAllLoggers();
        services.TryAddSingleton<IWebhookSender, HttpWebhookSender>();
        services.AddSingleton<ITelemetryInitializer, ChangeEventWebhookTelemetryInitializer>();

        // Application Insights adds Request-Context (the application id of the platform's telemetry) and Request-Id to the
        // requests it tracks, which would show a webhook's receiver the platform's own telemetry. Off for every client of
        // the app: none of them calls another application of this Application Insights resource, so nothing is lost.
        services.ConfigureTelemetryModule<DependencyTrackingTelemetryModule>((module, _) => module.SetComponentCorrelationHttpHeaders = false);

        var eventGrid = configuration.GetSection($"{ChangeEventsOptions.SectionName}:{nameof(ChangeEventsOptions.EventGrid)}").Get<ChangeEventGridOptions>();

        if (eventGrid?.IsConfigured == true)
        {
            services.TryAddSingleton<IChangeEventGridSink>(provider => new EventGridChangeEventSink(
                EventGridChangeEventSink.CreateClient(eventGrid, configuration[ManagedIdentityClientIdSetting]),
                provider.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions,
                provider.GetRequiredService<ILogger<EventGridChangeEventSink>>()));
        }

        return services.AddChangeEventDeliveries();
    }
}
