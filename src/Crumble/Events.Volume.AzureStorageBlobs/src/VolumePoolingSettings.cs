namespace _42.Crumble;

/// <summary>How the volumes of volume events are polled. The settings are the same for all volumes.</summary>
public class VolumePoolingSettings
{
    /// <summary>
    /// The time between the begins of two sweeps of a volume. A crumb starts at most this time, <see cref="SettlingTime"/> and
    /// the time of one sweep after its entity was created, or later when a sweep takes longer than the interval: it is finished
    /// before the next one starts. A host of one process takes any interval. Orleans takes none below
    /// <c>ReminderOptions.MinimumReminderPeriod</c>, which is one minute by default.
    /// </summary>
    public TimeSpan PoolingInterval { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How old an entity must be to be found by a sweep. A younger one waits for the next sweep. For a short time after its
    /// creation an entity can be missing in a listing, and this time must be longer: the clocks of a storage differ by up
    /// to a second, and a listing can take some seconds.
    /// </summary>
    public TimeSpan SettlingTime { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Azure allows 5,000 entities in a page at most, and fewer pages are fewer calls.</summary>
    internal int PageSize { get; set; } = 5_000;

    /// <summary>
    /// Whether this silo has the volume events, which only Orleans asks for. Its grain can also be on a silo that only references
    /// them, where these settings are not the ones of the application.
    /// </summary>
    internal bool IsTurnedOn { get; set; }
}
