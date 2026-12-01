namespace _42.Platform.Exhibition.Shared;

// Section Exhibition:RateLimit: what one client address may send in a minute. The limit protects the service's own
// CPU; what bounds the load on the platform is the read intervals of the applications.
public sealed class ExhibitionRateLimitOptions
{
    public const string SectionName = "Exhibition:RateLimit";

    // GET and HEAD.
    public int ReadsPerMinute { get; set; } = 600;

    // Everything else.
    public int ActionsPerMinute { get; set; } = 30;
}
