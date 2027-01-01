namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

public class AnsweredCrumbs
{
    [Crumb]
    [MessageEvent(QueueKey = "answered")]
    public void Answered(string text) => QueueCrumbs.Runs.Enqueue((nameof(Answered), text));
}
