using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace _42.Platform.Storyteller.ChangeEvents;

public static class ChangeEventsEntryPoint
{
    // The options, the mapper, the processor of the records and the reads of the watch. The records are written by the
    // store (Backend.CosmosDb registers its recorder, which is off until ChangeEvents:Enabled is set, and the event log
    // the processor appends to); the parking of failing groups comes from Backend.AzureStorage
    // (AddAzureStorageChangeEvents). The signals of the deliveries are none until a deployment registers its own
    // IChangeEventSignals. DbCreator calls none of this, so its seeds write no records.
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
                options => options.EventGrid is null
                           || !options.EventGrid.IsConfigured
                           || (Uri.TryCreate(options.EventGrid.Endpoint, UriKind.Absolute, out var endpoint)
                               && (endpoint.Scheme == Uri.UriSchemeHttps || endpoint.Scheme == Uri.UriSchemeHttp)),
                $"{section}:{nameof(ChangeEventsOptions.EventGrid)}:{nameof(ChangeEventGridOptions.Endpoint)} must be an absolute URL of a topic.")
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
        return services;
    }
}
