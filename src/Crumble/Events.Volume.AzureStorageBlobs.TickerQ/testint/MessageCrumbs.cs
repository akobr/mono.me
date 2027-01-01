namespace _42.Crumble.Events.Volume.AzureStorageBlobs.TickerQ.IntegrationTests;

public class MessageCrumbs(VolumeLog log)
{
    /// <summary>Runs until the test ends it, also during the stop of the application.</summary>
    [Crumb]
    [MessageEvent(QueueKey = "held")]
    public Task Hold(string text)
    {
        log.MessageArrived.SetResult();
        return log.MessageEnd.Task;
    }
}
