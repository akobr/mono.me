using System.Collections.Concurrent;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Orleans.Hosting;
using Orleans.Storage;
using Orleans.TestingHost;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// A cluster whose silos have what the trigger grains need: a default grain storage, reminders, and clients of Azure
/// Storage. The clients are mocks whose queues and volumes are empty, so that these tests need no Docker.
/// </summary>
public sealed class TriggerClusterFixture : CrumbClusterFixture
{
    /// <summary>The name of the queue of each poll. The silos run in this process.</summary>
    public static readonly ConcurrentQueue<string> Polls = new();

    protected override void Configure(TestClusterBuilder builder)
    {
        base.Configure(builder);
        builder.AddSiloBuilderConfigurator<TriggerConfigurator>();
    }

    private static QueueServiceClient CreateEmptyQueues()
    {
        var service = new Mock<QueueServiceClient>();
        service
            .Setup(static client => client.GetQueueClient(It.IsAny<string>()))
            .Returns(static (string name) =>
            {
                var queue = new Mock<QueueClient>();
                queue
                    .Setup(static it => it.ReceiveMessagesAsync(It.IsAny<int?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
                    .Callback(() => Polls.Enqueue(name))
                    .ReturnsAsync(static () => Response.FromValue(Array.Empty<QueueMessage>(), Mock.Of<Response>()));
                return queue.Object;
            });

        return service.Object;
    }

    private static BlobServiceClient CreateEmptyVolumes()
    {
        var volume = new Mock<BlobContainerClient>();
        volume
            .Setup(static it => it.GetBlobsAsync(It.IsAny<GetBlobsOptions>(), It.IsAny<CancellationToken>()))
            .Returns(static () => AsyncPageable<BlobItem>.FromPages([]));

        return Mock.Of<BlobServiceClient>(client => client.GetBlobContainerClient(It.IsAny<string>()) == volume.Object);
    }

    private sealed class TriggerConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder)
        {
            siloBuilder.UseInMemoryReminderService();
            siloBuilder.ConfigureServices(static services => services
                .AddSingleton<IGrainStorage, StateStore>()
                .AddSingleton(CreateEmptyQueues())
                .AddSingleton(CreateEmptyVolumes())

                // an empty queue is asked again after this time, which must not happen during a test
                .AddMessageActions(static settings => settings.PoolingMinInterval = settings.PoolingMaxInterval = TimeSpan.FromHours(1)));
        }
    }
}
