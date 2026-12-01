namespace _42.Platform.Exhibition.Apps.Shared;

// How the application read a tenant's configuration: the version of the tenant's own document, the tag that marks
// what was read, and when. Stale with an error is the last good snapshot after a read that failed; an error without
// a version is a tenant that was never read. A tenant is stale too while another document that the application reads
// for it (the JobInstance of cad) fails: the error is that failure, and a part of the settings is old or missing.
internal sealed record ReadView(long? Version, string? Etag, DateTimeOffset? ReadAt, bool Stale, PlatformFailure? Error)
{
    public static ReadView Of(ConfigurationRead read)
    {
        return new ReadView(read.Snapshot?.Version, read.Snapshot?.Etag, read.Snapshot?.ReadAt, read.IsStale, read.Failure);
    }
}
