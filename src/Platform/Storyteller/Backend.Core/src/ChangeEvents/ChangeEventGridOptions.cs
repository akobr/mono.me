namespace _42.Platform.Storyteller.ChangeEvents;

// Section "ChangeEvents:EventGrid": a custom topic with the CloudEvents 1.0 input schema, which receives the events of
// every organization. Without a key the managed identity sends them (EventGrid Data Sender on the topic).
public class ChangeEventGridOptions
{
    public string? Endpoint { get; set; }

    public string? Key { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Endpoint);
}
