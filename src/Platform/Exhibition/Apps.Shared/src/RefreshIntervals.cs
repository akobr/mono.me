namespace _42.Platform.Exhibition.Apps.Shared;

// How often the application reads the platform at one speed, for all visitors together.
public sealed class RefreshIntervals
{
    // The resolved configuration of one tenant.
    public TimeSpan Configuration { get; set; }

    // The list of the tenants.
    public TimeSpan Tenants { get; set; }
}
