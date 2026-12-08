namespace _42.Platform.Storyteller.ChangeEvents;

// No deliveries: the events stay in the log for the watch.
public sealed class NoChangeEventSignals : IChangeEventSignals
{
    public static readonly NoChangeEventSignals Instance = new();

    public Task SignalAsync(ChangeEventAppendedGroup group, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}
