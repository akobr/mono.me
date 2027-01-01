namespace _42.Platform.Storyteller.Clients;

// The answer of the internal endpoint: what each client takes from the platform. Anybody can read it, so a setting is
// added only when it may be public.
public sealed record ClientsConfiguration
{
    public ClientConfiguration? Sform { get; init; }

    public AdminUiClientConfiguration? AdminUi { get; init; }
}
