namespace _42.Crumble.Playground.Examples;

public class ActionBasedCrumbs(IVolumeClient volume)
{
    [TimeEvent("*/5 * * * *", TimeZone = "UTC")] // Every 5 minutes
    [Crumb]
    public void Timed(DateTime triggerUtcTime)
    {
        Console.WriteLine($"Timed based crumb executed at {DateTime.UtcNow} and triggered at {triggerUtcTime} (UTC).");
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

    /// <summary>The client works in the volume of the trigger, so the path is enough to open the file.</summary>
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
}
