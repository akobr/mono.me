namespace _42.Platform.Storyteller.Api.Clients;

// The settings of each client; ClientsOptionsValidator takes only the public kind of each.
public class ClientOptions
{
    public string? SentryDsn { get; set; }

    public string? PostHogProjectToken { get; set; }

    public string? PostHogHost { get; set; }
}
