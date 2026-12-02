namespace _42.Platform.Exhibition.Shared;

// The codes of the problems that every service has in common. The applications and the Director add their own.
public static class ExhibitionErrorCodes
{
    public const string RateLimited = "RateLimited";

    public const string InternalError = "InternalError";

    public const string InvalidInput = "InvalidInput";

    public const string NotFound = "NotFound";

    public const string MethodNotAllowed = "MethodNotAllowed";

    // The platform did not answer, or the service has no credential for it. The pipeline never answers it by itself:
    // it is here so that the applications and the Director spell it the same.
    public const string PlatformUnavailable = "PlatformUnavailable";
}
