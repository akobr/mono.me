namespace _42.Crumble.SourceGenerator.Shared.UnitTests;

/// <summary>Crumbs with events of each kind. Each waits at the checkpoint and reports its context then.</summary>
public class EventCrumbs(ICrumbExecutionContextProvider contextProvider, Checkpoint checkpoint)
{
    [Crumb]
    [TimeEvent("0 6 * * 1", TimeZone = "Europe/Prague")]
    public Task Timed(DateTime due) => PassAndReport(due);

    [Crumb]
    [MessageEvent]
    public Task Messaged(MessageModel message) => PassAndReport(message);

    [Crumb]
    [MessageEvent(QueueKey = "texts")]
    public Task Texted(string text) => PassAndReport(text);

    [Crumb]
    [MessageEvent(QueueKey = "broken")]
    public Task Broken(string text) => Task.FromException(new InvalidOperationException(text));

    [Crumb]
    [MessageEvent(QueueKey = "twice")]
    [MessageEvent(QueueKey = "twice")]
    public Task NamedTwice(string text) => PassAndReport(text);

    [Crumb]
    [VolumeEvent(VolumeKey = "invoices", PathFilter = "in/*.json")]
    public Task Filed(string path) => PassAndReport(path);

    [Crumb]
    [VolumeEvent]
    public Task FiledByDefault(string path) => PassAndReport(path);

    private async Task PassAndReport(object input)
    {
        await checkpoint.Pass(input);
        checkpoint.Report(ContextReport.Of(contextProvider));
    }
}
