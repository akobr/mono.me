using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Transferring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace _42.Platform.Storyteller;

public static class AzureStorageEntryPoint
{
    // The default connection of the Functions runtime, which the queue trigger of the jobs listens on.
    public const string DefaultConnectionName = "AzureWebJobsStorage";

    // Archives in the blob container and jobs in the queue "configuration-transfers" of one storage account.
    public static IServiceCollection AddAzureStorageViewTransfers(
        this IServiceCollection services,
        IConfiguration configuration,
        string connectionName = DefaultConnectionName)
    {
        services.AddSingleton(_ => AzureStorageConnection.FromConfiguration(configuration, connectionName));
        services.AddSingleton<IViewArchiveStorage>(provider => new AzureBlobViewArchiveStorage(
            provider.GetRequiredService<AzureStorageConnection>().GetBlobContainer(ViewTransferNames.Container)));
        services.AddSingleton<IViewTransferQueue>(provider => new AzureQueueViewTransferQueue(
            provider.GetRequiredService<AzureStorageConnection>().GetQueue(ViewTransferNames.Queue)));
        return services;
    }

    // The parking of change records whose group kept failing: their references in the queue "change-records-parked" of
    // the storage account, where the replay function of the API reads them. The connection is read here, so a parking on
    // another account than the transfers' does not change theirs.
    public static IServiceCollection AddAzureStorageChangeEvents(
        this IServiceCollection services,
        IConfiguration configuration,
        string connectionName = DefaultConnectionName)
    {
        services.TryAddSingleton<IChangeRecordParking>(_ => new AzureQueueChangeRecordParking(
            AzureStorageConnection.FromConfiguration(configuration, connectionName).GetQueue(ChangeEventNames.ParkedQueue)));
        return services;
    }

    // The queue of the deliveries to webhooks and Event Grid, "change-event-deliveries" of the storage account, where the
    // delivery function of the API reads the signals, the retries and the next pages.
    public static IServiceCollection AddAzureStorageChangeEventDeliveries(
        this IServiceCollection services,
        IConfiguration configuration,
        string connectionName = DefaultConnectionName)
    {
        services.TryAddSingleton<IChangeEventDeliveryQueue>(_ => new AzureQueueChangeEventDeliveryQueue(
            AzureStorageConnection.FromConfiguration(configuration, connectionName).GetQueue(ChangeEventNames.DeliveryQueue)));
        return services;
    }
}
