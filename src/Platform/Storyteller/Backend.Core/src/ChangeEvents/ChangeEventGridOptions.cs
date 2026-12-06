namespace _42.Platform.Storyteller.ChangeEvents;

// Section "ChangeEvents:EventGrid": a custom topic with the CloudEvents 1.0 input schema, which receives the events of
// every organization. Without a key the managed identity sends them (EventGrid Data Sender on the topic).
public class ChangeEventGridOptions
{
    public string? Endpoint { get; set; }

    public string? Key { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Endpoint);

    // An absolute https URL; http only for a loopback host (a local emulator), as the key (aeg-sas-key) is sent in clear
    // over http, which the client does not refuse as it refuses a bearer token.
    public static bool IsValidEndpoint(string? endpoint)
    {
        return Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));
    }
}
