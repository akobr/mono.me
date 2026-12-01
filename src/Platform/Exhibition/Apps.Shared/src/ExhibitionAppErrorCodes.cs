namespace _42.Platform.Exhibition.Apps.Shared;

// The codes of the problems that only the applications answer. InvalidInput, PlatformUnavailable and RateLimited are
// those of every service (ExhibitionErrorCodes).
public static class ExhibitionAppErrorCodes
{
    // 404: no tenant of the application has the key.
    public const string TenantNotFound = "TenantNotFound";

    // 409: the AppUsage is disabled, scheduled or expired, and the application does not work for it.
    public const string TenantInactive = "TenantInactive";
}
