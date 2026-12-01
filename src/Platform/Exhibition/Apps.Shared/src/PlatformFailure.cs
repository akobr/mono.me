using _42.Platform.Storyteller.Sdk.Configuring;

namespace _42.Platform.Exhibition.Apps.Shared;

// What a caller learns of a read of the platform that failed: one of four codes with its fixed text. The platform's
// status decides the code. Its body, its message and the text of the exception go to the log only.
public sealed record PlatformFailure(string Code, string Message)
{
    public const string UnavailableCode = "PlatformUnavailable";
    public const string RefusedCode = "PlatformRefused";
    public const string NotFoundCode = "PlatformNotFound";
    public const string UnresolvedCode = "ConfigurationUnresolved";

    // No answer, a timeout, an open circuit, or an answer that says to try again later.
    public static PlatformFailure Unavailable { get; } = new(UnavailableCode, "The platform did not answer. The application keeps asking.");

    // The settings of the platform are incomplete. The log of the start says which one is missing.
    public static PlatformFailure NotSetUp { get; } = new(UnavailableCode, "This application is not connected to the platform yet.");

    // 401 or 403: no credential, a wrong one, or a machine that may not read here.
    public static PlatformFailure Refused { get; } = new(RefusedCode, "The platform did not let the application read. Its machine is missing or may not read here.");

    public static PlatformFailure NotFound { get; } = new(NotFoundCode, "The platform does not have what the application asked for.");

    // 422: a binding of the document does not evaluate.
    public static PlatformFailure Unresolved { get; } = new(UnresolvedCode, "The platform could not resolve this configuration. One of its bindings does not evaluate.");

    public static PlatformFailure Of(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            PlatformUnavailableException known => known.Failure,
            StorytellerConfigurationException { StatusCode: 401 or 403 } => Refused,
            StorytellerConfigurationException { StatusCode: 404 } => NotFound,
            StorytellerConfigurationException { StatusCode: 422 } => Unresolved,
            _ => Unavailable,
        };
    }
}
