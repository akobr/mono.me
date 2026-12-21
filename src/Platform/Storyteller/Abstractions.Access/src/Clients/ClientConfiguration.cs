namespace _42.Platform.Storyteller.Clients;

// The settings of one client. Null: the platform says nothing, and the client uses its own value. Empty: turned off.
public sealed record ClientConfiguration
{
    // The Sentry DSN the client reports its errors to, with its public key only.
    public string? SentryDsn { get; init; }

    // The PostHog project token (phc_…), a write-only key meant for client applications.
    public string? PostHogProjectToken { get; init; }

    // An absolute https URL, e.g. https://eu.i.posthog.com.
    public string? PostHogHost { get; init; }
}
