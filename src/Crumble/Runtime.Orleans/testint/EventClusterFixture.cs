using System.Collections.Concurrent;
using _42.Crumble.Testing;
using Azure;
using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Orleans.Hosting;
using Orleans.Storage;
using Orleans.TestingHost;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// A cluster whose silos have what the grains of the events need: a default grain storage, reminders, and clients of Azure
/// Storage. The clients are mocks, whose queues are empty and whose volume is in memory, so that these tests need no Docker.
/// </summary>
public sealed class EventClusterFixture : CrumbClusterFixture
{
    /// <summary>The name of the queue of each poll. The silos run in this process.</summary>
    public static readonly ConcurrentQueue<string> Polls = new();

    /// <summary>The volumes of the events, which have the same entities.</summary>
    internal static TestVolume Volume { get; } = CreateVolume();

    protected override void Configure(TestClusterBuilder builder)
    {
        base.Configure(builder);
        builder.AddSiloBuilderConfigurator<EventConfigurator>();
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

    private static TestVolume CreateVolume()
    {
        var volume = new TestVolume("invoices", "receipts");
        volume.Clock.SetUtcNow(DateTimeOffset.UtcNow);
        return volume;
    }

    private sealed class EventConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder)
        {
            siloBuilder.UseInMemoryReminderService();
            siloBuilder.ConfigureServices(static services => services
                .AddSingleton<IGrainStorage, StateStore>()
                .AddSingleton(CreateEmptyQueues())
                .AddSingleton(Volume.Client)

                // an empty queue is asked again after this time, which must not happen during a test
                .AddMessageEvents(static settings => settings.PoolingMinInterval = settings.PoolingMaxInterval = TimeSpan.FromHours(1))
                .AddBlobVolumes()
                .AddBlobVolumeEvents(static settings => settings.PageSize = 2));
        }
    }
}
