namespace _42.Platform.Exhibition.Apps.Shared;

// How often the application reads the platform at one speed, for all visitors together. An interval counts from the
// start of a read, and the next read is due once nine tenths of it have passed (ReadPace).
public sealed class RefreshIntervals
{
    // The resolved configuration of one tenant.
    public TimeSpan Configuration { get; set; }

    // The list of the tenants.
    public TimeSpan Tenants { get; set; }
}
