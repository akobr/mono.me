using _42.Crumble.Runtime.Orleans.IntegrationTests;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Storage;
using Orleans.TestingHost;
using Shouldly;
using Xunit;

namespace _42.Crumble.Journal.AzureStorageTables.IntegrationTests;

/// <summary>The journal of a silo whose crumbs a message starts, and a run that is started again from it.</summary>
public class ClusterTests(AzuriteFixture azurite) : IClassFixture<AzuriteFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_message_and_the_crumbs_it_started_can_be_examined_and_started_again()
    {
        var queue = azurite.Queues.GetQueueClient("orders");
        await queue.CreateAsync(cancellationToken: Cancellation);
        await using var cluster = await StartClusterAsync();
        var reader = new ServiceCollection()
            .AddSingleton(azurite.Tables)
            .AddSingleton(azurite.Blobs)
            .AddTableJournalReader()
            .BuildServiceProvider()
            .GetRequiredService<TablesJournalReader>();

        // the message starts one crumb, which calls the other
        var message = (await queue.SendMessageAsync("A-1", Cancellation)).Value;
        var receive = await WaitForAsync(reader, CrumbKeys.OrderCrumbs.Receive, _ => true);
        var pack = await WaitForAsync(reader, CrumbKeys.OrderCrumbs.Pack, _ => true);

        foreach (var run in new[] { receive, pack })
        {
            run.EventType.ShouldBe(EventKeys.Message);
            run.EventId.ShouldBe($"orders/{message.MessageId}");
            run.ContextKey.ShouldBe("default");
            run.VolumeKey.ShouldBeNull();
        }

        (await reader.ReadInputAsync<string>(receive, Cancellation)).ShouldBe("A-1");
        receive.Output.ShouldBe(CrumbPayload.None);
        (await reader.ReadOutputAsync<string>(pack, Cancellation)).ShouldBe("A-1 with 2 items");

        // a run of a tenant, in a volume
        var crumbs = new ServiceCollection().AddCrumble().AddCrumbs().BuildServiceProvider().GetRequiredService<ICrumbToGrainProvider>();
        OrleansCrumbExecutionContext.FromRequestContext().Properties[VolumeKeys.PropertyName] = "archive";
        var tenant = new OrleansFlowClient(cluster.Client, crumbs, CrumbExecutionContextProvider.FromContextKey("tenant-a"));
        await tenant.ExecuteCrumbAsync(CrumbKeys.OrderCrumbs.Pack, new Order("B-2", [3]));
        OrleansCrumbExecutionContext.FromRequestContext().Properties.Remove(VolumeKeys.PropertyName);
        var first = await WaitForAsync(reader, CrumbKeys.OrderCrumbs.Pack, static run => run.ContextKey == "tenant-a");

        // the example of the documentation
        var input = await reader.ReadInputAsync<Order>(first, Cancellation);

        if (first.VolumeKey is not null)
        {
            OrleansCrumbExecutionContext.FromRequestContext().Properties[VolumeKeys.PropertyName] = first.VolumeKey;
        }

        var flow = new OrleansFlowClient(cluster.Client, crumbs, CrumbExecutionContextProvider.FromContextKey(first.ContextKey));
        var id = Guid.Parse(await flow.StartCrumbAsync(first.CrumbKey, input));

        var second = await WaitForAsync(reader, first.CrumbKey, run => run.CrumbId == id);
        second.CrumbId.ShouldNotBe(first.CrumbId);
        second.VolumeKey.ShouldBe("archive");
        second.ContextKey.ShouldBe("tenant-a");
        second.Input.ShouldBe(first.Input);
        second.Output.ShouldBe(first.Output);
        OrderCrumbs.Packed.ShouldBe([("A-1", "default", "default"), ("B-2", "tenant-a", "archive"), ("B-2", "tenant-a", "archive")]);
    }

    private static async Task<CrumbRecordEntity> WaitForAsync(TablesJournalReader reader, string crumbKey, Func<CrumbRecordEntity, bool> isMeant)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        patience.CancelAfter(TimeSpan.FromSeconds(30));

        while (true)
        {
            // the test can run around midnight
            foreach (var day in new[] { DateTime.UtcNow, DateTime.UtcNow.AddHours(-1) }.Select(DateOnly.FromDateTime).Distinct())
            {
                var run = await reader
                    .GetRunsAsync(day, crumbKey, patience.Token)
                    .FirstOrDefaultAsync(run => run.State == CrumbState.Completed && isMeant(run), patience.Token);

                if (run is not null)
                {
                    return run;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), patience.Token);
        }
    }

    private async Task<InProcessTestCluster> StartClusterAsync()
    {
        var builder = new InProcessTestClusterBuilder(initialSilosCount: 1);
        builder.Options.ConfigureFileLogging = false;
        builder.ConfigureSilo((_, silo) => silo.Services
            .AddSingleton(azurite.Queues)
            .AddSingleton(azurite.Tables)
            .AddSingleton(azurite.Blobs)
            .AddSingleton<IGrainStorage, StateStore>()
            .AddCrumble()
            .AddCrumbs()
            .AddTableJournal(static settings => settings.IsFullStoreEnabled = true)
            .AddMessageEvents(static settings => settings.PoolingMaxInterval = TimeSpan.FromMilliseconds(500)));
        var cluster = builder.Build();
        await cluster.DeployAsync();
        return cluster;
    }
}
