namespace _42.Crumble;

/// <inheritdoc cref="IMessageProgressGrain"/>
/// <remarks>
/// A grain for each message, and not one record for the queue: when a crumb fails for hours, all messages of that time
/// are half done. The calls of one message are a visibility timeout apart, so the grain leaves the memory after each.
/// </remarks>
internal sealed class MessageProgressGrain(
    [PersistentState("progress")] IPersistentState<MessageProgress> progress)
    : Grain, IMessageProgressGrain
{
    public Task<string[]?> GetCrumbsLeft()
    {
        DeactivateOnIdle();
        return Task.FromResult(progress.State.CrumbsLeft);
    }

    public Task SaveCrumbsLeft(string[] crumbKeys)
    {
        DeactivateOnIdle();
        progress.State.CrumbsLeft = crumbKeys;
        return progress.WriteStateAsync();
    }

    public Task Clear()
    {
        DeactivateOnIdle();
        return progress.ClearStateAsync();
    }
}
