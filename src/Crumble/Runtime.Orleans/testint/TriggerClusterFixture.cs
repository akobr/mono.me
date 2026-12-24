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
    protected override void Configure(TestClusterBuilder builder)
    {
        base.Configure(builder);
        builder.AddSiloBuilderConfigurator<TriggerConfigurator>();
    }

    private static QueueServiceClient CreateEmptyQueues()
    {
        var queue = new Mock<QueueClient>();
        queue
            .Setup(static it => it.ReceiveMessagesAsync(It.IsAny<int?>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(static () => Response.FromValue(Array.Empty<QueueMessage>(), Mock.Of<Response>()));

        return Mock.Of<QueueServiceClient>(client => client.GetQueueClient(It.IsAny<string>()) == queue.Object);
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

                // an empty queue is asked again after twice this time, which must not happen during a test
                .Configure<MessagePoolingSettings>(static settings => settings.PoolingMinInterval = TimeSpan.FromMinutes(5))

                // the message grains look for this input, while a declared trigger has a MessageModel (424-195)
                .Configure<ActionRegistryOptions>(static options => options
                    .RegisterAction(CreateReceiver(new MessageActionAttribute { QueueKey = "orders" }))
                    .RegisterAction(CreateReceiver(new MessageActionAttribute()))));
        }

        private static ActionModel<MessageActionAttribute, QueueMessage> CreateReceiver(MessageActionAttribute action)
        {
            return new()
            {
                CrumbKey = CrumbKeys.TriggeredCrumbs.Texted,
                Action = action,
                Executor = static (_, _) => Task.CompletedTask,
            };
        }
    }
}
