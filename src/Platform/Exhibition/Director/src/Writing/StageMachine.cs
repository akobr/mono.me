using _42.Platform.Exhibition.Director.Hosting;
using _42.Platform.Storyteller.Sdk.Credentials;

namespace _42.Platform.Exhibition.Director.Writing;

// The machine the Director writes as: the endpoint of the platform and the credential of the STORYTELLER_* variables,
// bound to the project of the stage. Without the endpoint or without a credential the Director still starts and
// serves its catalog; it then answers every run with PlatformUnavailable. A credential that is set by half stops the
// service, as it stops every client of the platform.
internal sealed class StageMachine : IDisposable
{
    // Where the clients point while there is no endpoint. No request is sent then; the name resolves nowhere.
    private const string NoEndpoint = "https://storyteller.invalid/";

    private StageMachine(Uri? endpoint, StorytellerCredential? credential)
    {
        Endpoint = endpoint;
        Credential = credential;
    }

    // The base of the API, /api included; null when STORYTELLER_ENDPOINT is not set.
    public Uri? Endpoint { get; }

    // Null when no credential variable is set, or when there is no endpoint to bind it to.
    public StorytellerCredential? Credential { get; }

    public bool IsReady => Endpoint is not null && Credential is not null;

    public string BaseUrl => Endpoint?.AbsoluteUri ?? NoEndpoint;

    // The path of the endpoint without a slash at its end, as /api: what a recorded path leaves out.
    public string BasePath => Endpoint?.AbsolutePath.TrimEnd('/') ?? string.Empty;

    // getVariable is the configuration of the host, which holds the environment. Throws
    // StorytellerAuthenticationException (Configuration) for an endpoint that breaks the URL rule or variables that do
    // not describe one credential; its message names the variables, never a value.
    public static StageMachine Read(Func<string, string?> getVariable, DirectorStageOptions stage)
    {
        ArgumentNullException.ThrowIfNull(getVariable);
        ArgumentNullException.ThrowIfNull(stage);

        var value = new StorytellerVariableReader(getVariable).ReadWithFallback(StorytellerVariables.ENDPOINT, StorytellerVariables.API_URL, out var source);
        var endpoint = value is null ? null : StorytellerUrlRule.RequireEndpoint(value, source);
        var credential = StorytellerCredential.FromEnvironment(getVariable);

        if (endpoint is null || credential is null)
        {
            credential?.Dispose();
            return new StageMachine(endpoint, null);
        }

        // Bound once: a federated copy holds its token and the connections of its token requests.
        var bound = credential.Bind(new StorytellerCredentialBinding(endpoint)
        {
            Organization = stage.Organization,
            Project = stage.Project,
        });

        return new StageMachine(endpoint, bound);
    }

    public void Dispose()
    {
        Credential?.Dispose();
    }
}
