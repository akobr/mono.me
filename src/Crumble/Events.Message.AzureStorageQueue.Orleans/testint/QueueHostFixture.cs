using Orleans.TestingHost;

namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

/// <summary>Two silos that share the messages of the queues.</summary>
public sealed class QueueHostFixture : AzuriteFixture
{
    private TestCluster? _cluster;

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        _cluster = await QueueCluster.StartAsync(this, silos: 2);
    }

    public override async ValueTask DisposeAsync()
    {
        if (_cluster is not null)
        {
            await _cluster.StopAllSilosAsync();
            await _cluster.DisposeAsync();
        }

        await base.DisposeAsync();
    }
}
