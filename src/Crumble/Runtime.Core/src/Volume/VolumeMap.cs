namespace _42.Crumble;

/// <summary>
/// Which store each volume of the application is in. The calls that register a volume fill it, and the clients and the
/// events of all stores read it.
/// </summary>
public sealed class VolumeMap
{
    private readonly HashSet<VolumeRegistration> _volumes = [];

    /// <summary>
    /// Gets or sets the store of every volume, for an application that names none. It does not go together with a volume
    /// in another store: a misspelled key would become a volume here, and nobody would notice.
    /// </summary>
    public string? StoreOfAll { get; set; }

    /// <summary>Gets the volumes that the application has named.</summary>
    public IReadOnlyCollection<VolumeRegistration> Volumes => _volumes;

    /// <summary>Adds a volume. The same again changes nothing, and a second place for it stops the start of the host.</summary>
    public void Add(VolumeRegistration volume)
    {
        ArgumentException.ThrowIfNullOrEmpty(volume.VolumeKey);
        _volumes.Add(volume);
    }

    /// <returns>Where the volume is, or <see langword="null"/> when the application has registered no store for it.</returns>
    public VolumeRegistration? Find(string volumeKey)
    {
        return _volumes.FirstOrDefault(volume => volume.VolumeKey == volumeKey)
            ?? (StoreOfAll is null ? null : new VolumeRegistration(volumeKey, StoreOfAll));
    }

    /// <summary>The places of each volume that has more than one.</summary>
    internal IEnumerable<IGrouping<string, VolumeRegistration>> GetConflicts()
    {
        return _volumes
            .Concat(StoreOfAll is null ? [] : _volumes.Select(volume => new VolumeRegistration(volume.VolumeKey, StoreOfAll)))
            .Distinct()
            .GroupBy(static volume => volume.VolumeKey)
            .Where(static places => places.Count() > 1);
    }
}
