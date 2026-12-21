using _42.Platform.Storyteller.Clients;

namespace _42.Platform.Cli.PlatformConfiguration;

// What sform uses when neither its local configuration nor the platform sets a value. Built in, below the platform, and
// not in app.config.json, whose values win over the platform. Public keys of the kind meant for client applications.
public static class ClientConfigurationDefaults
{
    public static ClientConfiguration Values { get; } = new()
    {
        SentryDsn = "https://41e953f0a51b83e8ff7eecb59727adac@o4512431543549952.ingest.de.sentry.io/4512431614656592",
        PostHogProjectToken = "phc_uGDiouxjcaRUArCSCi3knvAbub5eoCorCg8c9Wam7yke",
        PostHogHost = "https://eu.i.posthog.com",
    };
}
