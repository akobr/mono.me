namespace _42.Platform.Storyteller.Api.Clients;

// What the platform's own clients take from this deployment (section Clients), answered by the internal endpoint
// GET internal/v1/clients/configuration. Every value is public. A missing setting leaves the client its own value, an
// empty one turns the feature off; an empty switch counts as missing.
public class ClientsOptions
{
    public const string SectionName = "Clients";

    public ClientOptions? Sform { get; set; }

    public AdminUiClientOptions? AdminUi { get; set; }
}
