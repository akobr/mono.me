namespace _42.Crumble;

/// <summary>The polling of the volumes in one store.</summary>
internal interface IVolumePooling
{
    /// <summary>Gets the name of the store in the <see cref="VolumeMap"/>.</summary>
    string Store { get; }

    /// <summary>Makes sure that the store can have the volume. It runs for all volumes before the first one is polled.</summary>
    /// <exception cref="InvalidOperationException">It cannot. The message names the crumb.</exception>
    void Check(string volumeKey, IEnumerable<VolumeCrumb> crumbs);

    /// <summary>Makes sure that the volume is polled.</summary>
    Task StartAsync(string volumeKey);
}
