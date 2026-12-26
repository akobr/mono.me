using Azure.Storage.Queues;
using Xunit;

namespace _42.Crumble.Actions.Message.AzureStorageQueue.Orleans.IntegrationTests;

public abstract class QueueTest
{
    protected static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    protected static IEnumerable<string> RunsOf(string crumb) =>
        QueueCrumbs.Runs.Where(run => run.Crumb == crumb).Select(static run => run.Text);

    /// <summary>All messages that are not deleted, also those that are hidden.</summary>
    protected static async Task<int> CountOf(QueueClient queue) =>
        (await queue.GetPropertiesAsync(Cancellation)).Value.ApproximateMessagesCount;

    protected static Task WaitForCount(QueueClient queue, int count) => WaitFor(async () => await CountOf(queue) == count);

    protected static Task WaitForRun(string crumb) => WaitFor(() => Task.FromResult(RunsOf(crumb).Any()));

    private static async Task WaitFor(Func<Task<bool>> condition)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        patience.CancelAfter(TimeSpan.FromSeconds(30));

        while (!await condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), patience.Token);
        }
    }
}
