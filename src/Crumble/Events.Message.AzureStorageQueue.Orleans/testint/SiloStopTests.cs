using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

/// <summary>The only silo of a cluster stops while the crumbs of a message run.</summary>
public class SiloStopTests(AzuriteFixture azurite) : QueueTest, IClassFixture<AzuriteFixture>
{
    [Fact]
    public async Task A_silo_waits_for_its_crumbs_and_keeps_which_ones_are_left()
    {
        var queue = azurite.Queues.GetQueueClient("stopping");
        await queue.SendMessageAsync("text", Cancellation);

        await using (var cluster = await QueueCluster.StartAsync(azurite, silos: 1))
        {
            await WaitForRun(nameof(QueueCrumbs.Interrupted));
            var stop = cluster.StopAllSilosAsync();
            await Task.Delay(TimeSpan.FromMilliseconds(500), Cancellation);
            stop.IsCompleted.ShouldBeFalse();

            // it fails, and nothing but this silo can save that
            QueueCrumbs.InterruptedEnd.SetException(new InvalidOperationException("interrupted"));
            await stop;
        }

        (await CountOf(queue)).ShouldBe(1);

        await using (var cluster = await QueueCluster.StartAsync(azurite, silos: 1))
        {
            await WaitForCount(queue, 0);
            await cluster.StopAllSilosAsync();
        }

        RunsOf(nameof(QueueCrumbs.Uninterrupted)).ShouldBe(["text"]);
        RunsOf(nameof(QueueCrumbs.Interrupted)).ShouldBe(["text", "text"]);
    }
}
