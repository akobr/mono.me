using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace _42.Platform.Storyteller.ChangeEvents;

public static class ChangeEventsEntryPoint
{
    // The options, the mapper, the processor of the records and the reads of the watch. The records are written by the
    // store (Backend.CosmosDb registers its recorder, which is off until ChangeEvents:Enabled is set, and the event log
    // the processor appends to); the parking of failing groups comes from Backend.AzureStorage
    // (AddAzureStorageChangeEvents). The signals of the deliveries are none until the host calls AddChangeEventDeliveries.
    // DbCreator calls none of this, so its seeds write no records. The webhooks' endpoints and the
    // cursors of the deliveries are stored by Backend.CosmosDb too.
    public static IServiceCollection AddChangeEvents(this IServiceCollection services, IConfiguration configuration)
    {
        const string section = ChangeEventsOptions.SectionName;
        const string webhooks = $"{section}:{nameof(ChangeEventsOptions.Webhooks)}";

        services.AddOptions<ChangeEventsOptions>()
            .Bind(configuration.GetSection(section))
            .Validate(
                options => options.RecordRetentionHours is >= ChangeEventsOptions.MinRecordRetentionHours and <= ChangeEventsOptions.MaxRecordRetentionHours,
                $"{section}:{nameof(ChangeEventsOptions.RecordRetentionHours)} must be between {ChangeEventsOptions.MinRecordRetentionHours} and {ChangeEventsOptions.MaxRecordRetentionHours}.")
            .Validate(
                options => options.EventRetentionHours is >= ChangeEventsOptions.MinEventRetentionHours and <= ChangeEventsOptions.MaxEventRetentionHours,
                $"{section}:{nameof(ChangeEventsOptions.EventRetentionHours)} must be between {ChangeEventsOptions.MinEventRetentionHours} and {ChangeEventsOptions.MaxEventRetentionHours}.")
            .Validate(
                options => options.MaxWatchWaitSeconds is >= 1 and <= ChangeEventsOptions.MaxAllowedWatchWaitSeconds,
                $"{section}:{nameof(ChangeEventsOptions.MaxWatchWaitSeconds)} must be between 1 and {ChangeEventsOptions.MaxAllowedWatchWaitSeconds}.")
            .Validate(
                options => options.DefaultWatchWaitSeconds >= 0 && options.DefaultWatchWaitSeconds <= options.MaxWatchWaitSeconds,
                $"{section}:{nameof(ChangeEventsOptions.DefaultWatchWaitSeconds)} must be between 0 and {nameof(ChangeEventsOptions.MaxWatchWaitSeconds)}.")
            .Validate(
                options => options.WatchPollIntervalMilliseconds is >= ChangeEventsOptions.MinWatchPollIntervalMilliseconds and <= ChangeEventsOptions.MaxWatchPollIntervalMilliseconds,
                $"{section}:{nameof(ChangeEventsOptions.WatchPollIntervalMilliseconds)} must be between {ChangeEventsOptions.MinWatchPollIntervalMilliseconds} and {ChangeEventsOptions.MaxWatchPollIntervalMilliseconds}.")
            .Validate(
                options => options.MaxEventsPerPage is >= 1 and <= ChangeEventsOptions.MaxAllowedEventsPerPage,
                $"{section}:{nameof(ChangeEventsOptions.MaxEventsPerPage)} must be between 1 and {ChangeEventsOptions.MaxAllowedEventsPerPage}.")
            .Validate(
                options => options.MaxConcurrentWatchesPerProject is >= 1 and <= ChangeEventsOptions.MaxAllowedConcurrentWatchesPerProject,
                $"{section}:{nameof(ChangeEventsOptions.MaxConcurrentWatchesPerProject)} must be between 1 and {ChangeEventsOptions.MaxAllowedConcurrentWatchesPerProject}.")
            .Validate(
                options => options.Webhooks is { } hooks
                           && hooks.MaxPerProject is >= 1 and <= ChangeEventWebhookOptions.MaxAllowedPerProject
                           && hooks.TimeoutSeconds is >= ChangeEventWebhookOptions.MinTimeoutSeconds and <= ChangeEventWebhookOptions.MaxTimeoutSeconds
                           && hooks.MaxAttempts is >= 1 and <= ChangeEventWebhookOptions.MaxAllowedAttempts
                           && hooks.DisableAfterFailedDeliveries is >= 1 and <= ChangeEventWebhookOptions.MaxAllowedDisableAfterFailedDeliveries
                           && hooks.SecretGraceHours is >= 0 and <= ChangeEventWebhookOptions.MaxSecretGraceHours
                           && hooks.MaxEventsPerDelivery is >= 1 and <= ChangeEventWebhookOptions.MaxAllowedEventsPerDelivery,
                $"{webhooks}: {nameof(ChangeEventWebhookOptions.MaxPerProject)} must be between 1 and {ChangeEventWebhookOptions.MaxAllowedPerProject}, "
                + $"{nameof(ChangeEventWebhookOptions.TimeoutSeconds)} between {ChangeEventWebhookOptions.MinTimeoutSeconds} and {ChangeEventWebhookOptions.MaxTimeoutSeconds}, "
                + $"{nameof(ChangeEventWebhookOptions.MaxAttempts)} between 1 and {ChangeEventWebhookOptions.MaxAllowedAttempts}, "
                + $"{nameof(ChangeEventWebhookOptions.DisableAfterFailedDeliveries)} between 1 and {ChangeEventWebhookOptions.MaxAllowedDisableAfterFailedDeliveries}, "
                + $"{nameof(ChangeEventWebhookOptions.SecretGraceHours)} between 0 and {ChangeEventWebhookOptions.MaxSecretGraceHours}, "
                + $"and {nameof(ChangeEventWebhookOptions.MaxEventsPerDelivery)} between 1 and {ChangeEventWebhookOptions.MaxAllowedEventsPerDelivery}.")
            .Validate(
                options => options.EventGrid is null || !options.EventGrid.IsConfigured || ChangeEventGridOptions.IsValidEndpoint(options.EventGrid.Endpoint),
                $"{section}:{nameof(ChangeEventsOptions.EventGrid)}:{nameof(ChangeEventGridOptions.Endpoint)} must be the absolute https URL of a topic (http only for a local emulator on a loopback address): the topic's key and every organization's events go with each page.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ChangeEventMapper>();
        services.TryAddSingleton<IChangeEventSignals>(NoChangeEventSignals.Instance);
        services.TryAddSingleton<ChangeRecordProcessor>();

        // The replay of parked groups reads the records back through the store's IChangeRecordReader.
        services.TryAddSingleton<ChangeRecordReplayer>();

        // The reads of the watch over the same log; the host waits between them. Its resume tokens are sealed with a key
        // every instance shares: the store's (Backend.CosmosDb), or one in memory for a host of one instance.
        services.TryAddSingleton<ChangeEventWatcher>();
        services.TryAddSingleton<IChangeEventTokenKeyStore, InMemoryChangeEventTokenKeyStore>();
        services.TryAddSingleton<ChangeEventResumeTokenProtector>();

        // The webhooks of the projects: their rules and their protected secrets and URLs, over the store's endpoints
        // (IWebhookEndpointStore), the key/value protector and policies (Backend.CosmosDb).
        services.TryAddSingleton<WebhookService>();
        return services;
    }

    // The deliveries to webhooks and Event Grid (spec 424-49, sections 8.4 and 9): the signals after each append take the
    // place of the no-op ones, and the deliverer runs the messages of the delivery queue. The host registers the queue
    // (IChangeEventDeliveryQueue, Backend.AzureStorage), the HTTP sender of the webhooks (IWebhookSender) and, with a
    // topic, the Event Grid sink (IChangeEventGridSink); the stores come from Backend.CosmosDb. Without this call the
    // events stay in the logs for the watch only. Call it after or before AddChangeEvents.
    public static IServiceCollection AddChangeEventDeliveries(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.RemoveAll<IChangeEventSignals>();
        services.AddSingleton<IChangeEventSignals, ChangeEventDeliverySignals>();
        services.TryAddSingleton<ChangeEventDeliverer>();
        return services;
    }
}
