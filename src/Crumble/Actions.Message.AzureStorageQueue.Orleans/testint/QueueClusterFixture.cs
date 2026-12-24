using Orleans.TestingHost;

namespace _42.Crumble.Actions.Message.AzureStorageQueue.Orleans.IntegrationTests;

/// <summary>Two silos that share the messages of the queues.</summary>
public sealed class QueueClusterFixture : AzuriteFixture
{
    private TestCluster? _cluster;

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        _cluster = await StartClusterAsync(silos: 2);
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
