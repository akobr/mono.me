namespace _42.Crumble.Playground.Examples;

public class EventBasedCrumbs(IVolumeClient volume)
{
    [TimeEvent("*/5 * * * *", TimeZone = "UTC")] // Every 5 minutes
    [Crumb]
    public void Timed(DateTime eventUtcTime)
    {
        Console.WriteLine($"Timed based crumb executed at {DateTime.UtcNow} for the event at {eventUtcTime} (UTC).");
    }

    [MessageEvent]
    [Crumb]
    public void Messaged(string message)
    {
        Console.WriteLine("Message received.");
        Console.WriteLine(message);
    }

    [MessageEvent]
    [Crumb]
    public void MessagedWithModel(MessageModel message)
    {
        Console.WriteLine($"Message wrapped in model received: {message.MessageId}");
        Console.WriteLine(message.MessageText);
    }

    [MessageEvent(QueueKey = "failing-messages")]
    [Crumb]
    public void MessagedOnce(string message)
    {
        Console.WriteLine($"Message received, and never again after this success: {message}");
    }

    /// <summary>Runs again until the message goes to the queue <c>failing-messages-poison</c>.</summary>
    [MessageEvent(QueueKey = "failing-messages")]
    [Crumb]
    public void MessagedInVain(string message)
    {
        Console.WriteLine($"Message received, and it will come again: {message}");
        throw new InvalidOperationException("This crumb always fails.");
    }

    /// <summary>The client works in the volume of the event, so the path is enough to open the file.</summary>
    [VolumeEvent]
    [Crumb]
    public async Task Filed(string filePath)
    {
        await using var content = await volume.GetContent(filePath);

        if (content is null)
        {
            Console.WriteLine($"File received, and it is gone already: {filePath}");
            return;
        }

        using var reader = new StreamReader(content);
        Console.WriteLine($"File received: {filePath}");
        Console.WriteLine(await reader.ReadToEndAsync());
    }

    /// <summary>
    /// The volume <c>drop</c> is a folder, which makes no difference for the crumb. What it writes goes into the same volume,
    /// and the filter leaves it out.
    /// </summary>
    [VolumeEvent(VolumeKey = "drop", PathFilter = "in/**/*.txt")]
    [Crumb]
    public async Task Dropped(string filePath)
    {
        await using var content = await volume.GetContent(filePath);

        if (content is null)
        {
            Console.WriteLine($"File dropped, and it is gone already: {filePath}");
            return;
        }

        using var reader = new StreamReader(content);
        var text = await reader.ReadToEndAsync();
        var summaryPath = $"out/{filePath["in/".Length..]}.json";
        await volume.WriteModel(summaryPath, new DroppedFile(filePath, text.Length, text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length));
        Console.WriteLine($"File dropped: {filePath}, and what is in it is in {summaryPath}");
    }

    public sealed record DroppedFile(string Path, int Characters, int Words);
}
