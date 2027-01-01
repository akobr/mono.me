namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

public class PausedCrumbs
{
    [Crumb]
    [MessageEvent(QueueKey = "paused")]
    public void Paused(string text) => QueueCrumbs.Runs.Enqueue((nameof(Paused), text));
}
