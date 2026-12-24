using System.Collections.Concurrent;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// Crumbs with triggers of each kind. Each keeps what it got in <see cref="Inputs"/>: the silos of the test cluster run
/// in this process.
/// </summary>
public class TriggeredCrumbs
{
    public static readonly ConcurrentQueue<object> Inputs = new();

    [Crumb]
    [TimeAction("*/5 * * * *", TimeZone = "Europe/Stockholm")]
    [TimeAction("0 12 * * 1")]
    public void Timed(DateTime occurrence) => Inputs.Enqueue(occurrence);

    [Crumb]
    [MessageAction(QueueKey = "orders")]
    public void Texted(string text) => Inputs.Enqueue(text);

    [Crumb]
    [MessageAction]
    public void Messaged(MessageModel message) => Inputs.Enqueue(message);

    [Crumb]
    [VolumeAction(VolumeKey = "invoices", PathFilter = "in/*.json")]
    [VolumeAction(VolumeKey = "receipts", PathFilter = "**/*.pdf")]
    public void Filed(string path) => Inputs.Enqueue(path);
}
