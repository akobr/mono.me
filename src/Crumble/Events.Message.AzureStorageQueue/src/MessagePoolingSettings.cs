namespace _42.Crumble;

/// <summary>
/// How a process that runs crumbs, such as a silo of Orleans, polls the queues of message events. The settings are the same
/// for all queues.
/// </summary>
public class MessagePoolingSettings
{
    /// <summary>
    /// The longest pause between two polls of a queue in one process. The pause doubles with each poll that finds nothing, up
    /// to this. It begins when all crumbs of the last poll have ended, so a message can wait longer while one of them runs.
    /// </summary>
    public TimeSpan PoolingMaxInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>The pause after a poll that found messages. There is none after a full batch.</summary>
    public TimeSpan PoolingMinInterval { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// How many messages of a queue run at the same time in one process, at most 32. By default one for each processor,
    /// because Orleans gives a crumb no more activations on a silo. There more messages would wait for them, and a crumb that
    /// waits longer than the response timeout of Orleans counts as failed.
    /// </summary>
    public int BatchSize { get; set; } = Math.Min(Environment.ProcessorCount, 32);

    /// <summary>
    /// How long a message stays hidden after it was received, and so the time until a message whose crumb failed comes again.
    /// It must be longer than the crumbs run, or the message is received again in the meantime. An application of one process
    /// does not wait longer than this for a crumb. The run counts as failed then: a crumb that has begun goes on, and one that
    /// still waits for its turn does not begin. On Orleans this does not give the crumbs more time: that is
    /// <c>SiloMessagingOptions.ResponseTimeout</c>, 30 seconds by default.
    /// </summary>
    public TimeSpan VisibilityTimeout { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>After how many deliveries a message whose crumbs did not all succeed goes to the poison queue.</summary>
    public int MaxDequeueCount { get; set; } = 5;
}
