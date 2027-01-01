namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

public class PiledCrumbs
{
    /// <summary>Takes so long that the last ones of a full batch do not get their turn within the visibility timeout.</summary>
    [Crumb(IsSingleAndSynchronized = true)]
    [MessageEvent(QueueKey = "pile")]
    public async Task Piled(string text)
    {
        QueueCrumbs.Runs.Enqueue((nameof(Piled), text));
        await Task.Delay(TimeSpan.FromMilliseconds(200));
    }
}
