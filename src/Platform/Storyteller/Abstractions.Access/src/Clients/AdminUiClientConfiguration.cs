namespace _42.Platform.Storyteller.Clients;

// The settings of the admin UI: those of every client and its own.
public sealed record AdminUiClientConfiguration : ClientConfiguration
{
    // Whether the admin UI shows what this deployment doesn't offer, disabled and with the reason. Null: it does (424-607).
    public bool? ShowNotOffered { get; init; }
}
