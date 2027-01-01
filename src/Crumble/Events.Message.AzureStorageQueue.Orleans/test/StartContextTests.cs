using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Message.AzureStorageQueue.Orleans.UnitTests;

public class StartContextTests
{
    /// <summary>
    /// A crumb that is called later knows of the message only by this id. The messages of a poll run at the same time, and
    /// none may get the id of another.
    /// </summary>
    [Fact]
    public async Task A_crumb_runs_with_the_message_that_started_it()
    {
        var events = new List<string>();
        var running = 0;
        var allRun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var polling = new Polling().With("one", RunAsync).With("two", RunAsync);
        string[] ids = [polling.Queue.Put("a"), polling.Queue.Put("b")];

        await polling.Poll();

        events.ShouldBe([.. ids.SelectMany(static id => new[] { $"{id}: message orders/{id}", $"{id}: message orders/{id}" })], ignoreOrder: true);
        RunningCrumbContext.Current.ShouldBeNull();

        async Task RunAsync(MessageModel message)
        {
            if (Interlocked.Increment(ref running) == 4)
            {
                allRun.SetResult();
            }

            // then all of them have entered their contexts
            await allRun.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            var properties = RunningCrumbContext.Current.ShouldNotBeNull().Properties;

            lock (events)
            {
                events.Add($"{message.MessageId}: {properties[EventKeys.TypePropertyName]} {properties[EventKeys.IdPropertyName]}");
            }
        }
    }
}
