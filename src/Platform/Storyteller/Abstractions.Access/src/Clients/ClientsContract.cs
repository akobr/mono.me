namespace _42.Platform.Storyteller.Clients;

// How the platform's own clients (sform, the admin UI) ask the API for their configuration. The endpoint is internal: it
// is no part of the public API, its OpenAPI document or an SDK (docs/Platform/Storyteller/own-configuration.md#the-clients).
// The admin UI has the same constants in app/boot/client-configuration.ts, and one of its unit tests compares them.
public static class ClientsContract
{
    // Relative to the base URL of the API (general.baseUrl, /api included).
    public const string ConfigurationRoute = "internal/v1/clients/configuration";

    // Not Authorization, which belongs to users and machines.
    public const string KeyHeader = "X-2S-Client-Key";

    // Not a secret: it is in a public repository, in the tool and in the bundle of the admin UI. It keeps casual callers
    // out and protects no value, so the API answers only what anybody may read. A changed key turns the platform's values
    // off for every released client, which then uses its own.
    public const string Key = "2s-client-e424f6210d0ab1435c3a1d64116a8af8";
}
