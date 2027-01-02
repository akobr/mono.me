namespace _42.Crumble;

/// <summary>
/// How the volumes in one store are polled. Each store has settings of its own, which the call that turns on its events
/// takes. To set them for all stores, use <c>ConfigureAll</c> and not <c>Configure</c>.
/// </summary>
/// <remarks>
/// To take them from a configuration, bind the options with the name of the store, which is <c>BlobStorage.StoreName</c> or
/// <c>FileStorage.StoreName</c>: <c>services.Configure&lt;VolumePoolingSettings&gt;(FileStorage.StoreName, section)</c>. A
/// running silo then sees a configuration that changes, which it does not with <c>ConfigureAll</c>.
/// </remarks>
public class VolumePoolingSettings
{
    /// <summary>
    /// The time between two sweeps of a volume. A crumb starts at most this time, <see cref="SettlingTime"/> and the time of
    /// one sweep after its entity was created, or later when a sweep takes longer than the interval: it is finished before
    /// the next one starts. Orleans takes no interval below <c>ReminderOptions.MinimumReminderPeriod</c>, which is one
    /// minute by default.
    /// </summary>
    public TimeSpan PoolingInterval { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How old an entity must be to be found by a sweep. A younger one waits for the next sweep. For a short time after its
    /// creation a blob can be missing in a listing, and this time must be longer: the clocks of a storage differ by up
    /// to a second, and a listing can take some seconds. For a file it is how long its writer may pause.
    /// </summary>
    public TimeSpan SettlingTime { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Azure allows 5,000 blobs in a page at most, and fewer pages are fewer calls.</summary>
    internal int PageSize { get; set; } = 5_000;

    /// <summary>
    /// Whether this silo has the events of the store. The grain can also be on a silo that only references them, where these
    /// settings are not the ones of the application.
    /// </summary>
    internal bool IsTurnedOn { get; set; }
}
