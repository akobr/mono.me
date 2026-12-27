namespace _42.Platform.Storyteller.Deleting;

// The fixed times of a deletion. They are not settings: each is tied to a cache or a limit of the platform.
public static class DeletionTiming
{
    // No purge starts earlier than this after its delete, so the 60-second caches of the target (key/value policy,
    // machine policy, federated issuers, deletion state) have settled on every instance: NextAttemptAt of a new job is
    // max(PurgeAfter, DeletedAt + SettlingTime).
    public static readonly TimeSpan SettlingTime = TimeSpan.FromMinutes(2);

    // How long one run of the worker purges before it saves its checkpoint and leaves the rest to the next minute's
    // run.
    public static readonly TimeSpan Slice = TimeSpan.FromMinutes(4);

    // The lease of a claimed job; it only tells a run that crashed, since a run that ends saves LeaseUntil = now.
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    // The lease of a job whose run was cancelled: the next run takes it over after a minute.
    public static readonly TimeSpan CancelledLease = TimeSpan.FromMinutes(1);

    // A running purge saves its checkpoint after every batch, or at least this often.
    public static readonly TimeSpan CheckpointInterval = TimeSpan.FromSeconds(10);

    // How long a finished job (Purged, Restored) stays as a receipt: its ttl.
    public static readonly TimeSpan ReceiptTimeToLive = TimeSpan.FromDays(14);

    // The ttl of the stub a purge leaves of an access point: longer than the longest per-instance cache keyed by a
    // target's name (the 5 minutes of shared certificates), so no cache of the old target serves a new one.
    public static readonly TimeSpan NameRelease = TimeSpan.FromMinutes(6);

    // How long an instance keeps the deletion state of a target for machines and background writers.
    public static readonly TimeSpan StateCacheDuration = TimeSpan.FromSeconds(60);

    // How long an instance keeps the counts of a preview.
    public static readonly TimeSpan PreviewCacheDuration = TimeSpan.FromMinutes(3);

    // When a protected target's job (the exhibition) is looked at again; it stays Pending meanwhile.
    public static readonly TimeSpan ProtectedRetry = TimeSpan.FromDays(1);

    // The same while the deployment does not know yet what it protects (the exhibition's project comes with the first
    // read of the API's own configuration, soon after each start).
    public static readonly TimeSpan UndecidedProtectionRetry = TimeSpan.FromMinutes(5);

    public static int ReceiptTimeToLiveSeconds => (int)ReceiptTimeToLive.TotalSeconds;

    public static int NameReleaseSeconds => (int)NameRelease.TotalSeconds;

    // When a purge wanted at the given time may start: never before the settling time after the delete. A delete wants
    // PurgeAfter, a purge request ("Delete now") wants now.
    public static DateTimeOffset EarliestAttemptAt(DateTimeOffset deletedAt, DateTimeOffset wanted)
    {
        var settled = deletedAt + SettlingTime;
        return wanted > settled ? wanted : settled;
    }
}
