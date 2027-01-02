using System.Collections.Concurrent;

namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

/// <summary>
/// The crumbs of the tests, for each test a queue of its own. They keep their runs in <see cref="Runs"/>, because each host runs
/// in this process. They are the same on each host.
/// </summary>
public class QueueCrumbs
{
    public static readonly ConcurrentQueue<(string Crumb, string Text)> Runs = new();

    /// <summary>The messages that <see cref="Model"/> got.</summary>
    public static readonly ConcurrentQueue<MessageModel> Models = new();

    /// <summary>Ends the runs of <see cref="Slow"/>.</summary>
    public static readonly TaskCompletionSource SlowEnd = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Ends the first run of <see cref="Interrupted"/>.</summary>
    public static readonly TaskCompletionSource InterruptedEnd = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Crumb]
    [MessageEvent(QueueKey = "texts")]
    public void Text(string text) => Runs.Enqueue((nameof(Text), text));

    [Crumb]
    [MessageEvent]
    public void Model(MessageModel message) => Models.Enqueue(message);

    [Crumb]
    [MessageEvent(QueueKey = "shared")]
    public void Good(string text) => Runs.Enqueue((nameof(Good), text));

    /// <summary>Fails in its first two runs.</summary>
    [Crumb]
    [MessageEvent(QueueKey = "shared")]
    public void Weak(string text)
    {
        Runs.Enqueue((nameof(Weak), text));

        if (RunsOf(nameof(Weak)) <= 2)
        {
            throw new InvalidOperationException("not yet");
        }
    }

    [Crumb]
    [MessageEvent(QueueKey = "failing")]
    public void Bad(string text)
    {
        Runs.Enqueue((nameof(Bad), text));
        throw new InvalidOperationException("never");
    }

    [Crumb]
    [MessageEvent(QueueKey = "slow")]
    public void Quick(string text) => Runs.Enqueue((nameof(Quick), text));

    [Crumb]
    [MessageEvent(QueueKey = "slow")]
    public Task Slow(string text)
    {
        Runs.Enqueue((nameof(Slow), text));
        return SlowEnd.Task;
    }

    [Crumb]
    [MessageEvent(QueueKey = "stopping")]
    public void Uninterrupted(string text) => Runs.Enqueue((nameof(Uninterrupted), text));

    /// <summary>Its first run ends as the test says, and the others succeed.</summary>
    [Crumb]
    [MessageEvent(QueueKey = "stopping")]
    public Task Interrupted(string text)
    {
        Runs.Enqueue((nameof(Interrupted), text));
        return RunsOf(nameof(Interrupted)) == 1 ? InterruptedEnd.Task : Task.CompletedTask;
    }

    [Crumb]
    [MessageEvent(QueueKey = "late")]
    public void Late(string text) => Runs.Enqueue((nameof(Late), text));

    private static int RunsOf(string crumb) => Runs.Count(run => run.Crumb == crumb);
}
