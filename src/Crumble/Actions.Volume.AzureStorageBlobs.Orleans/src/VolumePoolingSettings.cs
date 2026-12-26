namespace _42.Crumble;

/// <summary>How the volumes of volume actions are polled. The settings are the same for all volumes.</summary>
public class VolumePoolingSettings
{
    /// <summary>
    /// The time between two sweeps of a volume, and so how late a crumb can start for a new entity. A sweep that takes
    /// longer is finished before the next one starts. Orleans takes no interval below
    /// <c>ReminderOptions.MinimumReminderPeriod</c>, which is one minute by default.
    /// </summary>
    public TimeSpan PoolingInterval { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How old an entity must be to be found by a sweep. A younger one waits for the next sweep. It must be longer than an
    /// entity with a time of creation can be missing in a listing: the clocks of a storage differ by up to a second, and
    /// a listing can take some seconds.
    /// </summary>
    public TimeSpan SettlingTime { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Azure allows 5,000 entities in a page at most, and fewer pages are fewer calls.</summary>
    internal int PageSize { get; set; } = 5_000;
}
